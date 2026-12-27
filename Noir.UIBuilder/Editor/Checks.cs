using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>Lays a UI out at several screen sizes and reports likely problems.</summary>
    internal static class Checks
    {
        /// <returns>One line per problem, or an empty string.</returns>
        public static string Run(GameObject ui, CanvasScaler scaler, Vector2 design)
        {
            // name, width, height, then unsafe insets: left, right, top, bottom
            var screens = design.x >= design.y
                ? new[] { ("16:9", 1920, 1080, 0, 0, 0, 0), ("4:3", 2048, 1536, 0, 0, 0, 0),
                          ("21:9", 2560, 1080, 0, 0, 0, 0), ("notched phone", 2532, 1170, 141, 141, 0, 63) }
                : new[] { ("9:16", 1080, 1920, 0, 0, 0, 0), ("3:4", 1536, 2048, 0, 0, 0, 0),
                          ("notched phone", 1170, 2532, 0, 0, 141, 102) };

            var issues = new Dictionary<string, List<string>>();
            foreach (var (screen, width, height, left, right, top, bottom) in screens)
            {
                void Report(string problem)
                {
                    if (!issues.TryGetValue(problem, out var list)) issues[problem] = list = new List<string>();
                    if (!list.Contains(screen)) list.Add(screen);
                }

                var probe = new GameObject("__NoirUIProbe", typeof(Canvas)) { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    probe.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                    var probeRect = (RectTransform)probe.transform;
                    float scale = Scale(scaler, width, height);
                    probeRect.sizeDelta = new Vector2(width, height) / scale;

                    GameObject copy = Object.Instantiate(ui, probe.transform, false);
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)copy.transform);

                    Rect area = probeRect.rect;
                    Rect safe = Rect.MinMaxRect(area.xMin + left / scale, area.yMin + bottom / scale,
                        area.xMax - right / scale, area.yMax - top / scale);

                    void CheckEdges(Component c)
                    {
                        Rect r = Bounds(c);
                        if (!Inside(area, r)) Report($"{Name(c)} goes off screen");
                        else if (!Inside(safe, r)) Report($"{Name(c)} is in the notch or home bar area");
                    }

                    var behind = new List<Image>(); // hierarchy order is draw order
                    foreach (Graphic graphic in copy.GetComponentsInChildren<Graphic>())
                    {
                        if (graphic.color.a < .01f) Report($"{Name(graphic)} is fully transparent");
                        if (graphic is Image image)
                        {
                            if (image.GetComponent<Selectable>() != null && image.sprite == null && image.color.a > .99f
                                && Background(Bounds(image).center, behind, out Color under)
                                && Ratio(image.color, under) < 1.5f)
                                Report($"{Name(image)} barely stands out from its background");
                            behind.Add(image);
                        }
                        if (!(graphic is TMP_Text text)) continue;
                        if (text.font == null)
                        {
                            Report($"{Name(text)} has no font. Import TMP Essential Resources");
                            continue;
                        }

                        Rect box = Bounds(text);
                        Vector2 need = text.textWrappingMode == TextWrappingModes.NoWrap
                            ? text.GetPreferredValues(text.text)
                            : text.GetPreferredValues(text.text, box.width, 0);
                        if (need.x > box.width + 1 || need.y > box.height + 1)
                            Report($"{Name(text)}: the text doesn't fit its box");
                        if (text.GetComponentInParent<Selectable>() == null) CheckEdges(text);
                        CheckContrast(text, box.center, behind, Report);
                    }

                    Selectable[] buttons = copy.GetComponentsInChildren<Selectable>();
                    for (int i = 0; i < buttons.Length; i++)
                    {
                        CheckEdges(buttons[i]);
                        for (int j = i + 1; j < buttons.Length; j++)
                            if (!buttons[j].transform.IsChildOf(buttons[i].transform)
                                && Bounds(buttons[i]).Overlaps(Bounds(buttons[j])))
                                Report($"{Name(buttons[i])} overlaps {Name(buttons[j])}");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(probe);
                }
            }

            return string.Join("\n", issues.Select(i => "• " + i.Key + " (" +
                (i.Value.Count == screens.Length ? "all sizes" : string.Join(", ", i.Value)) + ")"));
        }

        // The WCAG contrast ratio. Skipped when the background is a sprite or the game itself.
        private static void CheckContrast(TMP_Text text, Vector2 point, List<Image> behind,
            System.Action<string> report)
        {
            if (text.color.a < .01f || !Background(point, behind, out Color background)) return;

            float ratio = Ratio(Color.Lerp(background, text.color, text.color.a), background);
            float wanted = text.fontSize >= 48 ? 3f : 4.5f;
            if (ratio < wanted)
                report($"{Name(text)} is hard to read (contrast {ratio:0.0}, aim for {wanted})");
        }

        // The solid color under a point, if it can be known.
        private static bool Background(Vector2 point, List<Image> behind, out Color background)
        {
            background = Color.black;
            bool known = false;
            foreach (Image image in behind)
            {
                Color c = image.color;
                if (c.a < .01f || !Bounds(image).Contains(point)) continue;
                if (image.sprite != null) known = false;
                else if (c.a > .99f) { background = c; known = true; }
                else if (known) background = Color.Lerp(background, c, c.a);
            }
            return known;
        }

        private static float Ratio(Color first, Color second)
        {
            float a = Luminance(first) + .05f, b = Luminance(second) + .05f;
            return Mathf.Max(a, b) / Mathf.Min(a, b);
        }

        private static float Luminance(Color color)
        {
            Color c = color.linear;
            return .2126f * c.r + .7152f * c.g + .0722f * c.b;
        }

        // How the Canvas Scaler would scale a screen of this size.
        private static float Scale(CanvasScaler s, float width, float height)
        {
            if (s.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) return s.scaleFactor;
            float x = width / s.referenceResolution.x, y = height / s.referenceResolution.y;
            if (s.screenMatchMode == CanvasScaler.ScreenMatchMode.Expand) return Mathf.Min(x, y);
            if (s.screenMatchMode == CanvasScaler.ScreenMatchMode.Shrink) return Mathf.Max(x, y);
            return Mathf.Pow(2, Mathf.Lerp(Mathf.Log(x, 2), Mathf.Log(y, 2), s.matchWidthOrHeight));
        }

        private static Rect Bounds(Component c)
        {
            var corners = new Vector3[4];
            ((RectTransform)c.transform).GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        private static bool Inside(Rect outer, Rect inner) =>
            inner.xMin >= outer.xMin - .5f && inner.xMax <= outer.xMax + .5f &&
            inner.yMin >= outer.yMin - .5f && inner.yMax <= outer.yMax + .5f;

        private static string Name(Component c)
        {
            var element = c.GetComponent<NoirUIElement>();
            return element != null ? element.id : c.name;
        }
    }
}
