using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Noir.ColorPalette;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>Makes a new palette and theme from the colors and fonts a UI uses.</summary>
    internal static class ThemeExport
    {
        public static ThemeAsset Create(GameObject ui, string jsonPath)
        {
            string stem = jsonPath.Substring(0, jsonPath.Length - Path.GetExtension(jsonPath).Length);
            string palettePath = stem + "Palette.asset", themePath = stem + "Theme.asset";
            if (File.Exists(palettePath) || File.Exists(themePath))
                throw new InvalidOperationException("A theme or palette with this name already exists.");

            var palette = ScriptableObject.CreateInstance<PaletteAsset>();
            var theme = ScriptableObject.CreateInstance<ThemeAsset>();
            theme.palette = palette;
            theme.colors.Clear();
            theme.textStyles.Clear();

            TMP_Text[] texts = ui.GetComponentsInChildren<TMP_Text>(true);
            theme.font = texts.GroupBy(t => t.font).OrderByDescending(g => g.Count())
                .Select(g => g.Key).FirstOrDefault();

            var seen = new HashSet<Color32>();
            var counts = new Dictionary<string, int>();
            foreach (Graphic graphic in ui.GetComponentsInChildren<Graphic>(true))
            {
                if (!(graphic is Image || graphic is TMP_Text)) continue;
                if (graphic is Image && graphic.color == Color.white) continue; // the default
                if (!seen.Add(graphic.color)) continue;

                string kind = graphic is TMP_Text ? "text" : graphic.GetComponent<Button>() ? "button" : "image";
                counts.TryGetValue(kind, out int number);
                counts[kind] = ++number;
                var color = new PaletteColor { id = Guid.NewGuid().ToString("N"), colorName = $"{kind}.{number}", color = graphic.color };
                palette.colors.Add(color);
                palette.EnsureIds();
                theme.colors.Add(new ColorRole(color.colorName) { colorId = color.id });
            }

            foreach (TMP_Text text in texts)
            {
                TMP_FontAsset font = text.font == theme.font ? null : text.font;
                if (theme.textStyles.Any(s => s.font == font && Mathf.Approximately(s.size, text.fontSize))) continue;
                string name = "text" + Mathf.RoundToInt(text.fontSize);
                while (theme.textStyles.Any(s => s.name == name)) name += "b";
                theme.textStyles.Add(new TextStyle { name = name, font = font, size = text.fontSize });
            }

            AssetDatabase.CreateAsset(palette, palettePath);
            AssetDatabase.CreateAsset(theme, themePath);
            AssetDatabase.SaveAssets();
            return theme;
        }
    }
}
