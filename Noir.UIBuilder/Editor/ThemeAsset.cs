using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Noir.ColorPalette;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Noir.UIBuilder
{
    [CreateAssetMenu(fileName = "NewUITheme", menuName = "Noir/UI Theme")]
    public class ThemeAsset : ScriptableObject
    {
        public PaletteAsset palette;
        public TMP_FontAsset font;

        public List<ColorRole> colors = new List<ColorRole>
        {
            new ColorRole("background"), new ColorRole("button.primary"),
            new ColorRole("text.title"), new ColorRole("text.button")
        };

        public List<TextStyle> textStyles = new List<TextStyle>
        {
            new TextStyle { name = "title", size = 96 },
            new TextStyle { name = "button", size = 44 }
        };

        public bool TryGetColor(string role, out Color color)
        {
            color = Color.white;
            ColorRole entry = colors.Find(c => c.role == role);
            if (entry == null || palette == null || string.IsNullOrEmpty(entry.colorId))
                return false;

            PaletteColor found = palette.colors.Find(c => c.id == entry.colorId);
            if (found == null)
                return false;

            color = found.color;
            return true;
        }
    }

    [Serializable]
    public class ColorRole
    {
        public string role;
        public string colorId;

        public ColorRole(string role) => this.role = role;
    }

    [Serializable]
    public class TextStyle
    {
        public string name;
        public TMP_FontAsset font; // empty = the theme font
        public float size = 36;
    }

    [CustomPropertyDrawer(typeof(ColorRole))]
    internal sealed class ColorRoleDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
        {
            SerializedProperty role = property.FindPropertyRelative("role");
            SerializedProperty colorId = property.FindPropertyRelative("colorId");
            PaletteAsset palette = ((ThemeAsset)property.serializedObject.targetObject).palette;

            float half = rect.width * 0.5f;
            role.stringValue = EditorGUI.TextField(
                new Rect(rect.x, rect.y, half - 4, rect.height), role.stringValue);
            var right = new Rect(rect.x + half, rect.y, half, rect.height);

            if (palette == null)
            {
                EditorGUI.LabelField(right, "Assign a palette");
                return;
            }

            // IDs must be on disk before we store a link to them.
            palette.EnsureIds();
            AssetDatabase.SaveAssetIfDirty(palette);

            var names = new string[palette.colors.Count];
            int current = -1;
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = (i + 1) + ". " + palette.colors[i].colorName;
                if (palette.colors[i].id == colorId.stringValue)
                    current = i;
            }

            EditorGUI.BeginChangeCheck();
            int picked = EditorGUI.Popup(right, current, names);
            if (EditorGUI.EndChangeCheck())
                colorId.stringValue = palette.colors[picked].id;
        }
    }

    [CustomEditor(typeof(ThemeAsset))]
    internal sealed class ThemeAssetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (!GUILayout.Button("Remove unused roles and styles")) return;
            RemoveUnused((ThemeAsset)target);
            GUIUtility.ExitGUI();
        }

        // Used = named by any UI file or built UI in the project.
        private static void RemoveUnused(ThemeAsset theme)
        {
            var colors = new HashSet<string>();
            var styles = new HashSet<string>();

            foreach (string guid in AssetDatabase.FindAssets("t:TextAsset", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".json")) continue;
                try
                {
                    JObject doc = JObject.Parse(File.ReadAllText(path));
                    if (doc["version"] != null && doc["root"] is JObject root) Collect(root, colors, styles);
                }
                catch (Newtonsoft.Json.JsonException) { } // some other kind of JSON
            }

            var elements = Resources.FindObjectsOfTypeAll<NoirUIElement>().ToList(); // open scenes
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (prefab != null) elements.AddRange(prefab.GetComponentsInChildren<NoirUIElement>(true));
            }
            foreach (NoirUIElement e in elements)
                if (!string.IsNullOrEmpty(e.spec)) Collect(JObject.Parse(e.spec), colors, styles);

            var unused = theme.colors.Where(x => !colors.Contains(x.role)).Select(x => "color " + x.role)
                .Concat(theme.textStyles.Where(x => !styles.Contains(x.name)).Select(x => "style " + x.name))
                .ToList();
            if (unused.Count == 0)
            {
                EditorUtility.DisplayDialog("Theme cleanup", "Everything in this theme is used.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog($"Remove {unused.Count} unused entries?",
                    string.Join("\n", unused.Take(30)) + (unused.Count > 30 ? "\n..." : "") +
                    "\n\nNot checked: your own code, and closed scenes with UI that isn't a prefab.",
                    "Remove", "Cancel"))
                return;

            Undo.RecordObject(theme, "Remove unused theme entries");
            theme.colors.RemoveAll(x => !colors.Contains(x.role));
            theme.textStyles.RemoveAll(x => !styles.Contains(x.name));
            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
        }

        private static void Collect(JToken element, HashSet<string> colors, HashSet<string> styles)
        {
            void Add(HashSet<string> set, JToken token)
            {
                if (token != null && token.Type == JTokenType.String) set.Add((string)token);
            }

            Add(colors, element["image"]?["color"]);
            Add(colors, element["text"]?["color"]);
            Add(styles, element["text"]?["style"]);
            foreach (JToken component in element["components"] ?? new JArray())
                if (component["set"] is JObject values)
                    foreach (JProperty p in values.Properties()) Add(colors, p.Value);
            foreach (JToken child in element["children"] ?? new JArray())
                Collect(child, colors, styles);
        }
    }

}
