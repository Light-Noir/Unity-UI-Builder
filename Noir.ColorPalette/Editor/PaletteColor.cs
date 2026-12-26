using System;
using UnityEngine;

namespace Noir.ColorPalette
{
    [Serializable]
    public class PaletteColor
    {
        [HideInInspector]
        public string id;

        public string colorName;

        public Color color;

        [TextArea(2, 4)]
        public string description;

        public PaletteColor()
        {
            color = new Color(1f, 1f, 1f, 1f);
        }
    }
}