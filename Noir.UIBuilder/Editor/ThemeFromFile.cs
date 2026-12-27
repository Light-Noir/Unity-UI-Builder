using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using Noir.ColorPalette;
using UnityEditor;
using UnityEngine;

namespace Noir.UIBuilder
{
    /// <summary>Creates a theme from a file's "theme" block, or adds its new roles. Never changes existing ones.</summary>
    internal static class ThemeFromFile
    {
        public static ThemeAsset Apply(JObject block, ThemeAsset theme, string jsonPath)
        {
            // Check every color first, so a typo doesn't leave half a theme behind.
            var colors = new List<(string role, string name, Color color)>();
            foreach (JProperty p in (block["colors"] as JObject ?? new JObject()).Properties())
            {
                if (!ColorUtility.TryParseHtmlString((string)p.Value["hex"], out Color color))
                    throw new InvalidOperationException($"Theme color \"{p.Name}\" needs a \"hex\" like #1A2B3C.");
                colors.Add((p.Name, (string)p.Value["name"] ?? p.Name, color));
            }

            if (theme == null)
            {
                string name = string.Join("", ((string)block["name"] ?? "NewUI").Split(Path.GetInvalidFileNameChars()));
                string stem = Path.GetDirectoryName(jsonPath) + "/" + name;
                if (File.Exists(stem + "Theme.asset") || File.Exists(stem + "Palette.asset"))
                    throw new InvalidOperationException($"{name} already exists. Select its theme instead.");

                var created = ScriptableObject.CreateInstance<PaletteAsset>();
                theme = ScriptableObject.CreateInstance<ThemeAsset>();
                theme.palette = created;
                theme.colors.Clear();
                theme.textStyles.Clear();
                AssetDatabase.CreateAsset(created, stem + "Palette.asset");
                AssetDatabase.CreateAsset(theme, stem + "Theme.asset");
            }

            PaletteAsset palette = theme.palette;
            if (palette == null) throw new InvalidOperationException("The selected theme has no palette.");

            foreach (var (role, name, color) in colors)
            {
                if (theme.TryGetColor(role, out _)) continue; // yours stays

                PaletteColor entry = palette.colors.Find(c => c.colorName == name && c.color == color);
                if (entry == null) palette.colors.Add(entry = new PaletteColor { id = Guid.NewGuid().ToString("N"), colorName = name, color = color });
                palette.EnsureIds();

                ColorRole link = theme.colors.Find(c => c.role == role);
                if (link == null) theme.colors.Add(link = new ColorRole(role));
                link.colorId = entry.id;
            }

            foreach (JProperty p in (block["textStyles"] as JObject ?? new JObject()).Properties())
                if (!theme.textStyles.Exists(s => s.name == p.Name))
                    theme.textStyles.Add(new TextStyle { name = p.Name, size = (float)p.Value });

            EditorUtility.SetDirty(palette);
            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            return theme;
        }
    }
}
