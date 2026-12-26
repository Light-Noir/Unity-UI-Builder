using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Noir.ColorPalette
{
    [CreateAssetMenu(
        fileName = "NewPalette",
        menuName = "Noir/Color Palette",
        order = 1
    )]
    public class PaletteAsset : ScriptableObject
    {
        public string paletteName = "New Palette";

        public List<PaletteColor> colors =
            new List<PaletteColor>();

        private void OnEnable() => EnsureIds();
        private void OnValidate() => EnsureIds();

        /// <summary>Gives every color a unique, permanent ID.</summary>
        public void EnsureIds()
        {
            var seen = new HashSet<string>();
            bool changed = false;

            foreach (PaletteColor c in colors)
            {
                if (c == null || (!string.IsNullOrEmpty(c.id) && seen.Add(c.id)))
                    continue;

                // The Inspector's "+" leaves a new color fully transparent.
                if (string.IsNullOrEmpty(c.id) && c.color == default(Color))
                    c.color = Color.white;

                c.id = Guid.NewGuid().ToString("N");
                seen.Add(c.id);
                changed = true;
            }

            if (changed)
                EditorUtility.SetDirty(this);
        }
    }
}