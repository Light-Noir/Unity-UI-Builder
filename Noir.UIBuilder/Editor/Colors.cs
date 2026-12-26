using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Noir.ColorPalette;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>Pushes theme and palette colors into built prefabs, and finds where they're used.</summary>
    internal static class Colors
    {
        [InitializeOnLoadMethod]
        private static void Register() => PaletteWindow.DescribeUsage = Describe;

        public static string ThemeId(ThemeAsset theme) =>
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(theme));

        /// <summary>Prefabs built with this theme (or before themes were recorded).</summary>
        private static IEnumerable<string> Prefabs(ThemeAsset theme)
        {
            string id = ThemeId(theme);
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var root = prefab != null ? prefab.GetComponent<NoirUIElement>() : null;
                if (root != null && (string.IsNullOrEmpty(root.theme) || root.theme == id))
                    yield return path;
            }
        }

        // Every place in an element where the UI file named a theme color.
        private static IEnumerable<(Component target, string property, string role)> Roles(NoirUIElement e)
        {
            JObject spec = JObject.Parse(e.spec);

            string image = (string)spec["image"]?["color"];
            if (image != null) yield return (e.GetComponent<Image>(), null, image);

            string text = (string)spec["text"]?["color"];
            if (text != null) yield return (e.GetComponent<TMPro.TMP_Text>(), null, text);

            foreach (JToken entry in spec["components"] ?? new JArray())
            {
                Component component = e.GetComponents<Component>()
                    .FirstOrDefault(c => c != null && c.GetType().FullName == (string)entry["type"]);
                if (component == null || !(entry["set"] is JObject set)) continue;

                foreach (JProperty value in set.Properties())
                    if (value.Value.Type == JTokenType.String)
                        yield return (component, value.Name, (string)value.Value);
            }
        }

        /// <returns>How many colors were rewritten.</returns>
        public static int Recolor(GameObject root, ThemeAsset theme, ISet<string> missing) =>
            root.GetComponentsInChildren<NoirUIElement>(true).Sum(e => Recolor(e, theme, missing));

        // Rewrites a color only if the theme's value changed since it was last applied,
        // so colors you edited by hand stay until then.
        public static int Recolor(NoirUIElement e, ThemeAsset theme, ISet<string> missing)
        {
            var applied = new HashSet<string>((e.colors ?? "").Split(';'));
            var now = new List<string>();
            int count = 0;

            foreach (var (target, property, role) in Roles(e))
            {
                if (target == null) continue;

                var serialized = new SerializedObject(target);
                SerializedProperty field = property == null ? null : serialized.FindProperty(property);
                // Other string properties aren't colors.
                if (property != null && field?.propertyType != SerializedPropertyType.Color) continue;

                if (role.StartsWith("#")) continue; // a fixed hex color

                if (!theme.TryGetColor(role, out Color color))
                {
                    missing?.Add(role);
                    continue;
                }

                string entry = $"{role}:{property}={ColorUtility.ToHtmlStringRGBA(color)}";
                now.Add(entry);
                if (applied.Contains(entry)) continue;

                if (property == null)
                {
                    var graphic = (Graphic)target;
                    if (graphic.color == color) continue;
                    graphic.color = color;
                }
                else
                {
                    if (field.colorValue == color) continue;
                    field.colorValue = color;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                count++;
            }
            e.colors = string.Join(";", now);
            return count;
        }

        /// <summary>Runs Recolor on each prefab; saves only when asked.</summary>
        public static List<(string path, int count)> Run(ThemeAsset theme, bool save, ISet<string> missing)
        {
            var result = new List<(string, int)>();
            foreach (string path in Prefabs(theme).ToList())
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int count = Recolor(contents, theme, missing);
                    if (count == 0) continue;
                    result.Add((path, count));
                    if (!save) continue;

                    History.Save(path, "before color change");
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
            return result;
        }

        private static string Describe(PaletteAsset palette, string colorId)
        {
            var lines = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:ThemeAsset"))
            {
                var theme = AssetDatabase.LoadAssetAtPath<ThemeAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (theme == null || theme.palette != palette) continue;

                var roles = theme.colors.Where(c => c.colorId == colorId).Select(c => c.role).ToList();
                if (roles.Count == 0) continue;
                lines.Add($"Theme {theme.name}: {string.Join(", ", roles)}");

                foreach (string path in Prefabs(theme))
                {
                    int uses = AssetDatabase.LoadAssetAtPath<GameObject>(path)
                        .GetComponentsInChildren<NoirUIElement>(true)
                        .Sum(e => Roles(e).Count(r => roles.Contains(r.role)));
                    if (uses > 0) lines.Add($"   {Path.GetFileName(path)}: {uses} place(s)");
                }
            }
            return string.Join("\n", lines);
        }
    }
}
