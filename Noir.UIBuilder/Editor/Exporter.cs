using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>Writes a UI file for an existing UI and marks its elements, without changing its look.</summary>
    internal sealed class Exporter
    {
        private readonly ThemeAsset theme;
        private JObject canvasData;
        private JArray dependencies;
        private readonly Dictionary<GameObject, string> ids = new Dictionary<GameObject, string>();
        private readonly Dictionary<GameObject, JObject> nodes = new Dictionary<GameObject, JObject>();
        private readonly HashSet<string> used = new HashSet<string>();
        private int hexColors, lostSprites;

        private Exporter(ThemeAsset theme) => this.theme = theme;

        public static string Export(GameObject selected, ref ThemeAsset theme, string jsonPath, bool newTheme)
        {
            if (!(selected.transform is RectTransform) || selected.GetComponent<Canvas>() != null
                || selected.GetComponentInParent<Canvas>(true) == null)
                throw new InvalidOperationException("Select a UI object inside a Canvas, not the Canvas itself.");
            if (selected.transform.parent.GetComponentInParent<NoirUIElement>(true) != null)
                throw new InvalidOperationException("This is inside a built UI. Select its root.");

            bool instance = PrefabUtility.IsPartOfPrefabInstance(selected);
            if (instance && PrefabUtility.GetNearestPrefabInstanceRoot(selected) != selected)
                throw new InvalidOperationException("Select the root of the prefab.");
            string prefab = instance
                ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(selected)
                : $"Assets/UI/{selected.name}.prefab";
            bool replace = !instance && File.Exists(prefab);
            if (replace && !EditorUtility.DisplayDialog("Replace the prefab?",
                    prefab + " already exists. Replacing it also changes every scene that uses it. " +
                    "The old version is kept in History.", "Replace", "Cancel"))
                return "Export cancelled.";

            var scaler = selected.GetComponentInParent<Canvas>(true).rootCanvas.GetComponent<CanvasScaler>();
            Vector2 design = scaler != null ? scaler.referenceResolution : new Vector2(1920, 1080);
            Safety.BackupScene(selected.scene);
            if (newTheme) theme = ThemeExport.Create(selected, jsonPath);
            var exporter = new Exporter(theme);
            exporter.canvasData = CanvasSettings.Read(selected.GetComponentInParent<Canvas>(true));

            // Read connections from the scene object, before anything is changed.
            var probe = new Exporter(theme);
            probe.AssignIds(selected.transform);
            exporter.dependencies = Dependencies.Scan(selected, probe.ids);
            string json;

            if (instance)
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(prefab);
                try
                {
                    History.Save(prefab, "before export");
                    json = exporter.Write(contents, prefab, design);
                    PrefabUtility.SaveAsPrefabAsset(contents, prefab);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
            else
            {
                Undo.RegisterFullObjectHierarchyUndo(selected, "Export UI");
                json = exporter.Write(selected, prefab, design);
                // A new UI only gets ID components here; Apply turns it into a prefab later.
                if (replace)
                {
                    History.Save(prefab, "before replace");
                    PrefabUtility.SaveAsPrefabAssetAndConnect(selected, prefab, InteractionMode.UserAction);
                }
            }

            File.WriteAllText(jsonPath, json);
            AssetDatabase.ImportAsset(jsonPath);
            return $"Exported {exporter.ids.Count} elements."
                   + (exporter.dependencies.Count > 0 ? $"\n{exporter.dependencies.Count} connection(s) to other scene objects were recorded." : "")
                   + (exporter.hexColors > 0 ? $"\n{exporter.hexColors} color(s) aren't in the theme and were written as hex." : "")
                   + (exporter.lostSprites > 0 ? $"\n{exporter.lostSprites} built-in sprite(s) stay on the objects but aren't in the file." : "");
        }

        private string Write(GameObject root, string prefab, Vector2 design)
        {
            AssignIds(root.transform);
            var doc = new JObject
            {
                ["version"] = 1,
                ["designSize"] = new JArray(design.x, design.y),
                ["prefab"] = prefab,
                ["canvas"] = canvasData,
                ["dependencies"] = dependencies,
                ["root"] = Node(root)
            };
            string json = doc.ToString();

            foreach (var pair in ids)
            {
                var marker = pair.Key.GetComponent<NoirUIElement>();
                if (marker == null) marker = pair.Key.AddComponent<NoirUIElement>();
                var spec = (JObject)nodes[pair.Key].DeepClone();
                spec.Remove("children");
                marker.id = pair.Value;
                marker.spec = spec.ToString(Newtonsoft.Json.Formatting.None);
                Colors.Recolor(marker, theme, null); // records the current theme colors
            }

            var top = root.GetComponent<NoirUIElement>();
            top.source = json;
            top.theme = Colors.ThemeId(theme);
            return json;
        }

        private static IEnumerable<Transform> Children(Transform t) =>
            t.Cast<Transform>().Where(c => c is RectTransform && c.GetComponent<TMP_SubMeshUI>() == null);

        private void AssignIds(Transform t)
        {
            var marker = t.GetComponent<NoirUIElement>();
            string id = marker != null ? marker.id : null;
            if (string.IsNullOrEmpty(id) || !used.Add(id))
            {
                // "Play Button" -> "playButton", then "playButton2" if taken.
                string[] words = new string(t.name.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
                    .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string joined = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
                string stem = joined.Length == 0 ? "element" : char.ToLowerInvariant(joined[0]) + joined.Substring(1);
                id = stem;
                for (int i = 2; !used.Add(id); i++) id = stem + i;
            }
            ids[t.gameObject] = id;
            foreach (Transform child in Children(t)) AssignIds(child);
        }

        private JObject Node(GameObject go)
        {
            var node = new JObject { ["id"] = ids[go], ["name"] = go.name, ["rect"] = RectOf((RectTransform)go.transform) };
            if (!go.activeSelf) node["active"] = false;

            var image = go.GetComponent<Image>();
            var label = go.GetComponent<TextMeshProUGUI>();
            var button = go.GetComponent<Button>();
            var layout = go.GetComponent<LayoutGroup>();

            if (image != null)
            {
                var data = new JObject();
                if (image.color != Color.white) data["color"] = Role(image.color, button != null ? "button" : "");
                if (image.sprite != null)
                {
                    string path = AssetDatabase.GetAssetPath(image.sprite);
                    if (!path.StartsWith("Assets/") && !path.StartsWith("Packages/")) lostSprites++;
                    else data["sprite"] = AssetDatabase.LoadAssetAtPath<Sprite>(path) == image.sprite
                        ? path : path + "::" + image.sprite.name;
                }
                data["type"] = image.type.ToString();
                data["ppuMultiplier"] = image.pixelsPerUnitMultiplier;
                data["raycast"] = image.raycastTarget;
                node["image"] = data;
            }

            if (label != null)
            {
                var data = new JObject
                {
                    ["value"] = Rtl.GetText(label), ["color"] = Role(label.color, "text"), ["align"] = label.alignment.ToString()
                };
                TextStyle style = theme.textStyles.Find(s => Mathf.Approximately(s.size, label.fontSize)
                    && (s.font != null ? s.font : theme.font) == label.font);
                if (style != null) data["style"] = style.name;
                else
                {
                    data["size"] = label.fontSize;
                    if (label.font != null && label.font != theme.font) data["font"] = AssetDatabase.GetAssetPath(label.font);
                }
                data["raycast"] = label.raycastTarget;
                data["wrap"] = label.textWrappingMode != TextWrappingModes.NoWrap;
                if (Rtl.Is(label)) data["rtl"] = true;
                node["text"] = data;
            }

            if (button != null && image != null) node["button"] = new JObject();

            if (layout != null)
            {
                RectOffset p = layout.padding;
                var data = new JObject
                {
                    ["padding"] = new JArray(p.left, p.right, p.top, p.bottom),
                    ["align"] = layout.childAlignment.ToString()
                };
                if (layout is HorizontalOrVerticalLayoutGroup line)
                {
                    data["type"] = line is VerticalLayoutGroup ? "vertical" : "horizontal";
                    data["spacing"] = line.spacing;
                    data["controlSize"] = new JArray(line.childControlWidth, line.childControlHeight);
                    data["expand"] = new JArray(line.childForceExpandWidth, line.childForceExpandHeight);
                }
                else if (layout is GridLayoutGroup grid)
                {
                    data["type"] = "grid";
                    data["spacing"] = new JArray(grid.spacing.x, grid.spacing.y);
                    data["cellSize"] = new JArray(grid.cellSize.x, grid.cellSize.y);
                    if (grid.constraint != GridLayoutGroup.Constraint.Flexible)
                    {
                        data["constraint"] = grid.constraint == GridLayoutGroup.Constraint.FixedColumnCount
                            ? "columns" : "rows";
                        data["count"] = grid.constraintCount;
                    }
                }
                node["layout"] = data;
            }

            var components = new JArray();
            var seen = new HashSet<Type>();
            foreach (Component c in go.GetComponents<Component>())
            {
                if (c == null || c is RectTransform || c is CanvasRenderer || c is NoirUIElement || c is Image
                    || c is TextMeshProUGUI || c is LayoutGroup
                    || (c is Button && image != null) || !seen.Add(c.GetType()))
                    continue;

                var set = new JObject();
                SerializedProperty property = new SerializedObject(c).GetIterator();
                for (bool enter = true; property.NextVisible(enter); enter = false)
                {
                    JToken value = property.name == "m_Script" ? null : Value(property);
                    if (value != null) set[property.name] = value;
                }
                components.Add(new JObject { ["type"] = c.GetType().FullName, ["set"] = set });
            }
            if (components.Count > 0) node["components"] = components;

            nodes[go] = node;
            var children = new JArray(Children(go.transform).Select(t => Node(t.gameObject)));
            if (children.Count > 0) node["children"] = children;
            return node;
        }

        private static JObject RectOf(RectTransform r)
        {
            JArray Pair(Vector2 v) => new JArray(v.x, v.y);

            if (r.anchorMin == Vector2.zero && r.anchorMax == Vector2.one && r.pivot == new Vector2(.5f, .5f))
                return new JObject
                {
                    ["anchor"] = "stretch",
                    ["margin"] = new JArray(r.offsetMin.x, -r.offsetMax.x, -r.offsetMax.y, r.offsetMin.y)
                };

            string preset = r.anchorMin == r.anchorMax && r.anchorMin == r.pivot
                ? Builder.PresetName(r.pivot) : null;
            var data = new JObject { ["anchor"] = preset ?? "custom" };
            if (preset == null)
            {
                data["min"] = Pair(r.anchorMin);
                data["max"] = Pair(r.anchorMax);
                data["pivot"] = Pair(r.pivot);
            }
            data["pos"] = Pair(r.anchoredPosition);
            data["size"] = Pair(r.sizeDelta);
            return data;
        }

        private JToken Value(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: return p.boolValue;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum: return p.intValue;
                case SerializedPropertyType.Float: return p.floatValue;
                case SerializedPropertyType.String: return p.stringValue;
                case SerializedPropertyType.Color: return Role(p.colorValue, "");
                case SerializedPropertyType.Vector2: return new JArray(p.vector2Value.x, p.vector2Value.y);
                case SerializedPropertyType.ObjectReference:
                    // A null string would still become a JSON null, so return a real null.
                    string link = Reference(p.objectReferenceValue);
                    return link == null ? null : (JToken)link;
            }

            // Lists are written only if every entry is an element of this UI.
            if (!p.isArray || p.arraySize == 0) return null;
            var links = Enumerable.Range(0, p.arraySize).Select(i => p.GetArrayElementAtIndex(i))
                .Select(s => s.propertyType == SerializedPropertyType.ObjectReference
                    ? Reference(s.objectReferenceValue) : null).ToList();
            return links.All(l => l != null) ? new JArray(links) : null;
        }

        // "#id" for elements, a path for assets. Scene objects outside the UI are left alone.
        private string Reference(UnityEngine.Object target)
        {
            if (target == null) return null;
            GameObject go = target is Component c ? c.gameObject : target as GameObject;
            if (go != null && ids.TryGetValue(go, out string id)) return "#" + id;
            string path = AssetDatabase.GetAssetPath(target);
            if (!path.StartsWith("Assets/") && !path.StartsWith("Packages/")) return null; // built-in or scene
            bool main = AssetDatabase.IsMainAsset(target)
                        || (target is Component part && part.gameObject == AssetDatabase.LoadMainAssetAtPath(path));
            return main ? path : path + "::" + target.name;
        }

        private string Role(Color color, string preferred)
        {
            string role = theme.colors.Select(c => c.role)
                .Where(r => theme.TryGetColor(r, out Color value) && value == color)
                .OrderByDescending(r => r.StartsWith(preferred))
                .FirstOrDefault();
            if (role != null) return role;
            hexColors++;
            return "#" + ColorUtility.ToHtmlStringRGBA(color);
        }
    }
}
