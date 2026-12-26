using System;
using System.Collections.Generic;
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
}
