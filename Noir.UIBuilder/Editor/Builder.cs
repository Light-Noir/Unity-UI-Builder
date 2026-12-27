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
    internal sealed partial class Builder
    {
        private static readonly Dictionary<string, Vector2> Anchors = new Dictionary<string, Vector2>
        {
            { "topLeft", new Vector2(0, 1) }, { "top", new Vector2(.5f, 1) }, { "topRight", new Vector2(1, 1) },
            { "left", new Vector2(0, .5f) }, { "center", new Vector2(.5f, .5f) }, { "right", new Vector2(1, .5f) },
            { "bottomLeft", new Vector2(0, 0) }, { "bottom", new Vector2(.5f, 0) }, { "bottomRight", new Vector2(1, 0) }
        };

        private readonly ThemeAsset theme;
        private readonly int layer;
        private readonly bool overwrite;
        private bool undo;
        private string current = "root";
        private readonly HashSet<string> ids = new HashSet<string>();
        private readonly Dictionary<string, NoirUIElement> existing = new Dictionary<string, NoirUIElement>();
        private readonly List<string> added = new List<string>(), updated = new List<string>(),
            removed = new List<string>(),
            moved = new List<string>(), kept = new List<string>();

        private Builder(ThemeAsset theme, int layer, bool overwrite)
        {
            this.theme = theme;
            this.layer = layer;
            this.overwrite = overwrite;
        }

        private JObject ReadRoot(JObject doc)
        {
            CheckKeys(doc, "version", "designSize", "prefab", "canvas", "dependencies", "theme", "root");
            if ((int?)doc["version"] != 1) throw Fail("\"version\" must be 1");
            string prefab = (string)doc["prefab"];
            if (prefab != null && (!prefab.StartsWith("Assets/") || !prefab.EndsWith(".prefab")))
                throw Fail("\"prefab\" must look like Assets/.../Name.prefab");
            return Section(doc, "root") ?? throw Fail("Missing \"root\"");
        }

        private static NoirUIElement Find(JObject doc, Canvas canvas)
        {
            if (canvas == null) return null;
            string id = (string)doc["root"]?["id"];
            return canvas.GetComponentsInChildren<NoirUIElement>(true).FirstOrDefault(
                e => e.id == id && e.transform.parent.GetComponentInParent<NoirUIElement>(true) == null);
        }

        /// <summary>The prefab this file builds into.</summary>
        public static string TargetPath(JObject doc, Canvas canvas)
        {
            NoirUIElement found = Find(doc, canvas);
            if (found != null && PrefabUtility.IsPartOfPrefabInstance(found))
                return PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(found.gameObject);

            JToken node = doc["root"];
            return (string)doc["prefab"] ?? $"Assets/UI/{(string)node?["name"] ?? (string)node?["id"]}.prefab";
        }

        /// <summary>Creates the UI, or updates it if it was built before.</summary>
        public static GameObject Sync(JObject doc, string source, ThemeAsset theme, Canvas canvas,
            bool overwrite, out string report)
        {
            var b = new Builder(theme, canvas.gameObject.layer, overwrite);
            JObject node = b.ReadRoot(doc);
            NoirUIElement found = Find(doc, canvas);
            string path = TargetPath(doc, canvas);
            GameObject root;
            string note = "";
            int sibling = -1;

            // A scene copy that lost its prefab link: keep it aside and place a linked one.
            if (found != null && !PrefabUtility.IsPartOfPrefabInstance(found) && File.Exists(path))
            {
                GameObject old = found.gameObject;
                sibling = old.transform.GetSiblingIndex();
                foreach (NoirUIElement e in old.GetComponentsInChildren<NoirUIElement>(true))
                    Undo.DestroyObjectImmediate(e);
                Undo.RecordObject(old, "Keep backup");
                old.name += " (unlinked backup)";
                old.SetActive(false);
                note = $"\nThe scene object wasn't linked to the prefab. It's kept, disabled, as \"{old.name}\". " +
                       "Move over any OnClick events or hand edits, then delete it.";
                found = null;
            }

            if (found != null)
            {
                root = found.gameObject;
                if (!PrefabUtility.IsPartOfPrefabInstance(root))
                {
                    // Not a prefab yet: back up the scene, then turn it into one.
                    Safety.BackupScene(root.scene);
                    SavePrefab(root, path);
                }
                else if (PrefabUtility.GetNearestPrefabInstanceRoot(root) != root)
                    throw b.Fail("This UI sits inside another prefab, which is not supported yet");

                b.UpdatePrefab(path, node, source);
            }
            else if (File.Exists(path))
            {
                b.UpdatePrefab(path, node, source);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                root = (GameObject)PrefabUtility.InstantiatePrefab(asset, canvas.transform);
                Undo.RegisterCreatedObjectUndo(root, "Build UI");
                if (sibling >= 0) root.transform.SetSiblingIndex(sibling);
            }
            else
            {
                b.undo = true;
                root = b.Apply(node, canvas.transform).gameObject;
                b.Link();
                root.GetComponent<NoirUIElement>().source = source;
                root.GetComponent<NoirUIElement>().theme = Colors.ThemeId(theme);
                SavePrefab(root, path);
            }

            report = b.Report() + note;
            return root;
        }

        private static void SavePrefab(GameObject root, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AssetDatabase.Refresh();
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, path, InteractionMode.UserAction);
        }

        private void UpdatePrefab(string path, JObject node, string source)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var marker = contents.GetComponent<NoirUIElement>();
                if (marker == null || marker.id != (string)node["id"])
                    throw Fail(path + " was not built from this file");

                Index(marker);
                Apply(node, null);
                RemoveStale(contents);
                Link();

                string themeId = Colors.ThemeId(theme);
                if (added.Count + updated.Count + removed.Count + moved.Count == 0 && marker.theme == themeId) return;

                History.Save(path, "before update");
                marker.source = source;
                marker.theme = themeId;
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private void Index(NoirUIElement root)
        {
            foreach (NoirUIElement e in root.GetComponentsInChildren<NoirUIElement>(true))
                if (!existing.ContainsKey(e.id)) existing.Add(e.id, e);
        }

        // parent is null only for the root of a loaded prefab.
        private RectTransform Apply(JObject node, Transform parent)
        {
            CheckKeys(node, "id", "name", "active", "rect", "image", "text", "button", "layout", "components", "children");
            string id = (string)node["id"];
            if (string.IsNullOrEmpty(id)) throw Fail("A child of this element has no \"id\"");
            current = id;
            if (!ids.Add(id)) throw Fail("This \"id\" is used twice");

            string name = (string)node["name"] ?? id;
            bool fresh = !existing.TryGetValue(id, out NoirUIElement marker);
            RectTransform rect;
            if (fresh)
            {
                var go = new GameObject(name, typeof(RectTransform)) { layer = layer };
                go.transform.SetParent(parent, false);
                if (undo) Undo.RegisterCreatedObjectUndo(go, "Build UI");
                rect = (RectTransform)go.transform;
                marker = go.AddComponent<NoirUIElement>();
                marker.id = id;
            }
            else
            {
                rect = (RectTransform)marker.transform;
                if (parent != null && rect.parent != parent)
                {
                    moved.Add(name);
                    rect.SetParent(parent, false); // updates happen inside the prefab
                }
            }

            var spec = (JObject)node.DeepClone();
            spec.Remove("children");
            JObject old = fresh ? new JObject() : JObject.Parse(marker.spec);
            if (fresh) added.Add(name);
            else if (overwrite || !JToken.DeepEquals(old, spec)) updated.Add(name);

            built[id] = rect.gameObject;
            ApplyElement(rect, node, old, fresh);
            marker.spec = spec.ToString(Newtonsoft.Json.Formatting.None);
            // Theme colors follow the same rule as the file: rewritten only if they changed.
            if (Colors.Recolor(marker, theme, null) > 0 && !updated.Contains(name)) updated.Add(name);

            Transform previous = null;
            foreach (JToken child in node["children"] ?? new JArray())
            {
                RectTransform made = Apply((JObject)child, rect);
                // Only move objects that are out of order, so your own objects stay put.
                if (previous != null && made.GetSiblingIndex() < previous.GetSiblingIndex())
                {
                    made.SetSiblingIndex(previous.GetSiblingIndex());
                    moved.Add(made.name);
                }
                previous = made;
            }
            return rect;
        }

        // Writes a value only if the file changed it (or the object is new).
        private bool Changed(JObject old, JObject data, string key, bool fresh) =>
            fresh || overwrite || !JToken.DeepEquals(old?[key], data?[key]);

        private void ApplyElement(RectTransform rect, JObject node, JObject old, bool fresh)
        {
            GameObject go = rect.gameObject;
            JObject image = Section(node, "image"), text = Section(node, "text"), layout = Section(node, "layout");
            bool button = Section(node, "button") != null;
            if (image != null && text != null) throw Fail("Put \"text\" in a child, not beside \"image\"");
            if (button && image == null) throw Fail("A button needs an \"image\"");

            if (Changed(old, node, "name", fresh)) go.name = (string)node["name"] ?? (string)node["id"];
            if (Changed(old, node, "active", fresh)) go.SetActive((bool?)node["active"] ?? true);
            if (Changed(old, node, "rect", fresh)) ApplyRect(rect, Section(node, "rect"));

            // Remove what the file no longer asks for.
            var oldLayout = old["layout"] as JObject;
            var oldComponents = (old["components"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            var components = (node["components"] as JArray ?? new JArray()).OfType<JObject>().ToList();

            if (!button && old["button"] != null) Remove(go.GetComponent<Button>());
            if (oldLayout != null && (string)oldLayout["type"] != (string)layout?["type"])
            {
                Remove(go.GetComponent<LayoutGroup>());
                oldLayout = null;
            }
            foreach (JObject entry in oldComponents)
                if (components.All(c => (string)c["type"] != (string)entry["type"]))
                    Remove(go.GetComponent(FindType((string)entry["type"])));
            if (image == null && old["image"] != null) Remove(go.GetComponent<Image>());
            if (text == null && old["text"] != null) Remove(go.GetComponent<TextMeshProUGUI>());

            if (image != null) ApplyImage(go, image, old["image"] as JObject);
            if (text != null) ApplyText(go, text, old["text"] as JObject);
            if (button && go.GetComponent<Button>() == null)
                Add<Button>(go).targetGraphic = go.GetComponent<Image>();
            if (layout != null) ApplyLayout(go, layout, oldLayout);

            foreach (JObject entry in components)
                ApplyComponent(go, entry,
                    oldComponents.FirstOrDefault(c => (string)c["type"] == (string)entry["type"]));
        }

        private T Add<T>(GameObject go) where T : Component =>
            undo ? Undo.AddComponent<T>(go) : go.AddComponent<T>();

        private T GetOrAdd<T>(GameObject go, out bool fresh) where T : Component
        {
            var component = go.GetComponent<T>();
            fresh = component == null;
            return fresh ? Add<T>(go) : component;
        }

        private void Remove(UnityEngine.Object target)
        {
            if (target == null) return;
            if (undo) Undo.DestroyObjectImmediate(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }

        // Deletes elements that left the file, unless they hold objects of yours.
        private void RemoveStale(GameObject root)
        {
            foreach (NoirUIElement e in root.GetComponentsInChildren<NoirUIElement>(true).Reverse())
            {
                if (ids.Contains(e.id)) continue;
                bool yours = e.GetComponentsInChildren<Transform>(true).Any(t =>
                    t.GetComponent<NoirUIElement>() == null && t.GetComponent<TMP_SubMeshUI>() == null);
                if (yours)
                {
                    kept.Add(e.name);
                    continue;
                }
                removed.Add(e.name);
                Remove(e.gameObject);
            }
        }

        private string Report()
        {
            string Line(string title, List<string> names) =>
                names.Count == 0 ? "" : $"\n{title} ({names.Count}): {string.Join(", ", names)}";

            string text = Line("Added", added) + Line("Updated", updated) + Line("Removed", removed) + Line("Moved", moved)
                          + Line("Kept because they contain your objects", kept);
            return (text.Length == 0 ? "\nNo changes." : text)
                   + (wiring.Count == 0 ? "" : "\nWiring:\n  " + string.Join("\n  ", wiring));
        }

        private void ApplyRect(RectTransform rect, JObject data)
        {
            CheckKeys(data, "anchor", "pos", "size", "margin", "min", "max", "pivot");
            string anchor = (string)data?["anchor"] ?? "stretch";

            if (anchor == "stretch")
            {
                Stretch(rect, Numbers(data?["margin"], 4));
                return;
            }

            if (anchor == "custom")
            {
                rect.anchorMin = Pair(data["min"]);
                rect.anchorMax = Pair(data["max"]);
                rect.pivot = Pair(data["pivot"]);
                rect.anchoredPosition = Pair(data["pos"]);
                rect.sizeDelta = Pair(data["size"]);
                return;
            }

            if (!Anchors.TryGetValue(anchor, out Vector2 point)) throw Fail($"Unknown anchor \"{anchor}\"");
            rect.anchorMin = rect.anchorMax = rect.pivot = point;
            float[] pos = Numbers(data["pos"], 2);
            float[] size = data["size"] != null ? Numbers(data["size"], 2) : new[] { 100f, 100f };
            rect.anchoredPosition = new Vector2(pos[0], pos[1]);
            rect.sizeDelta = new Vector2(size[0], size[1]);
        }

        public static string PresetName(Vector2 point) =>
            Anchors.FirstOrDefault(a => a.Value == point).Key;

        private Vector2 Pair(JToken token)
        {
            float[] n = Numbers(token, 2);
            return new Vector2(n[0], n[1]);
        }

        // margin = left, right, top, bottom
        private static void Stretch(RectTransform rect, float[] m)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(m[0], m[3]);
            rect.offsetMax = new Vector2(-m[1], -m[2]);
        }

        private void ApplyImage(GameObject go, JObject data, JObject old)
        {
            CheckKeys(data, "color", "sprite", "type", "ppuMultiplier", "raycast");
            var image = GetOrAdd<Image>(go, out bool fresh);
            if (Changed(old, data, "color", fresh)) image.color = ThemeColor((string)data["color"]);
            bool sprite = Changed(old, data, "sprite", fresh);
            if (sprite)
            {
                string path = (string)data["sprite"];
                image.sprite = path == null ? null : (Sprite)LoadAsset(path, typeof(Sprite), "sprite");
            }
            if (sprite || (Has(old, data, "type") && Changed(old, data, "type", fresh)))
            {
                string type = (string)data["type"];
                bool border = image.sprite != null && image.sprite.border != Vector4.zero;
                if (type == null) image.type = border ? Image.Type.Sliced : Image.Type.Simple;
                else if (Enum.TryParse(type, true, out Image.Type parsed)) image.type = parsed;
                else throw Fail($"Unknown image type \"{type}\"");
            }
            if (Has(old, data, "ppuMultiplier") && Changed(old, data, "ppuMultiplier", fresh))
                image.pixelsPerUnitMultiplier = (float?)data["ppuMultiplier"] ?? 1;
            if (Has(old, data, "raycast") && Changed(old, data, "raycast", fresh))
                image.raycastTarget = (bool?)data["raycast"] ?? true;
        }

        private static bool Has(JObject old, JObject data, string key) => data[key] != null || old?[key] != null;

        private void ApplyText(GameObject go, JObject data, JObject old)
        {
            CheckKeys(data, "value", "color", "style", "size", "font", "align", "raycast", "rtl", "wrap");
            bool rtl = (bool?)data["rtl"] ?? false;
            var label = go.GetComponent<TextMeshProUGUI>();
            // Only swap the component when the file itself changes "rtl".
            if (label != null && Has(old, data, "rtl") && Changed(old, data, "rtl", false) && Rtl.Is(label) != rtl)
            {
                Remove(label);
                label = null;
            }
            bool fresh = label == null;
            if (fresh)
            {
                if (!rtl) label = Add<TextMeshProUGUI>(go);
                else if (Rtl.Type == null) throw Fail("\"rtl\" needs the RTLTMPro package");
                else label = (TextMeshProUGUI)(undo ? Undo.AddComponent(go, Rtl.Type) : go.AddComponent(Rtl.Type));
                label.raycastTarget = false;
            }
            if (Changed(old, data, "value", fresh) || Changed(old, data, "rtl", fresh))
                Rtl.SetText(label, (string)data["value"] ?? "");
            if (Has(old, data, "wrap") && Changed(old, data, "wrap", fresh))
                label.textWrappingMode = (bool?)data["wrap"] ?? true ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            if (Changed(old, data, "color", fresh)) label.color = ThemeColor((string)data["color"]);

            if (Changed(old, data, "style", fresh) || Changed(old, data, "size", fresh)
                || Changed(old, data, "font", fresh))
            {
                string styleName = (string)data["style"];
                TextStyle style = null;
                if (styleName != null)
                    style = theme.textStyles.Find(s => s.name == styleName)
                            ?? throw Fail($"Theme has no text style \"{styleName}\"");

                TMP_FontAsset font = style != null && style.font != null ? style.font : theme.font;
                string fontPath = (string)data["font"];
                if (fontPath != null)
                    font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath) ?? throw Fail("No font at " + fontPath);
                if (font != null) label.font = font;
                label.fontSize = (float?)data["size"] ?? style?.size ?? 36;
            }

            if (Has(old, data, "raycast") && Changed(old, data, "raycast", fresh))
                label.raycastTarget = (bool?)data["raycast"] ?? false;

            if (Changed(old, data, "align", fresh))
            {
                string align = (string)data["align"] ?? "Center";
                if (!Enum.TryParse(align, true, out TextAlignmentOptions option)) throw Fail($"Unknown align \"{align}\"");
                label.alignment = option;
            }
        }

        private void ApplyLayout(GameObject go, JObject data, JObject old)
        {
            CheckKeys(data, "type", "spacing", "padding", "align", "controlSize", "expand",
                "cellSize", "constraint", "count");
            string type = (string)data["type"];
            bool fresh;
            LayoutGroup group;
            if (type == "grid")
            {
                var grid = GetOrAdd<GridLayoutGroup>(go, out fresh);
                if (Changed(old, data, "cellSize", fresh))
                    grid.cellSize = data["cellSize"] != null ? Pair(data["cellSize"]) : new Vector2(100, 100);
                if (Changed(old, data, "spacing", fresh))
                    grid.spacing = data["spacing"] is JArray ? Pair(data["spacing"])
                        : Vector2.one * ((float?)data["spacing"] ?? 0);
                if (Changed(old, data, "constraint", fresh) || Changed(old, data, "count", fresh))
                {
                    string c = (string)data["constraint"];
                    grid.constraint = c == "columns" ? GridLayoutGroup.Constraint.FixedColumnCount
                        : c == "rows" ? GridLayoutGroup.Constraint.FixedRowCount
                        : GridLayoutGroup.Constraint.Flexible;
                    grid.constraintCount = (int?)data["count"] ?? 1;
                }
                group = grid;
            }
            else
            {
                if (type != "vertical" && type != "horizontal")
                    throw Fail("Layout type must be vertical, horizontal or grid");
                HorizontalOrVerticalLayoutGroup line = type == "vertical"
                    ? GetOrAdd<VerticalLayoutGroup>(go, out fresh)
                    : (HorizontalOrVerticalLayoutGroup)GetOrAdd<HorizontalLayoutGroup>(go, out fresh);
                if (Changed(old, data, "spacing", fresh)) line.spacing = (float?)data["spacing"] ?? 0;
                if (Changed(old, data, "controlSize", fresh))
                    (line.childControlWidth, line.childControlHeight) = Flags(data["controlSize"]);
                if (Changed(old, data, "expand", fresh))
                    (line.childForceExpandWidth, line.childForceExpandHeight) = Flags(data["expand"]);
                group = line;
            }

            if (Changed(old, data, "align", fresh))
            {
                string align = (string)data["align"] ?? "MiddleCenter";
                if (!Enum.TryParse(align, true, out TextAnchor anchor)) throw Fail($"Unknown align \"{align}\"");
                group.childAlignment = anchor;
            }
            if (Changed(old, data, "padding", fresh))
            {
                float[] p = Numbers(data["padding"], 4);
                group.padding = new RectOffset((int)p[0], (int)p[1], (int)p[2], (int)p[3]);
            }
        }

        private (bool, bool) Flags(JToken token)
        {
            if (token == null) return (false, false);
            bool[] f = token.ToObject<bool[]>();
            if (f.Length != 2) throw Fail("Expected [width, height] as true or false");
            return (f[0], f[1]);
        }

        private Type FindType(string name) =>
            TypeCache.GetTypesDerivedFrom<Component>().FirstOrDefault(t => t.FullName == name)
            ?? throw Fail($"Unknown component \"{name}\"");

        // Any other component, with values set by serialized property name.
        private void ApplyComponent(GameObject go, JObject data, JObject old)
        {
            CheckKeys(data, "type", "set");
            Type type = FindType((string)data["type"]);
            Component component = go.GetComponent(type);
            bool fresh = component == null;
            if (fresh) component = undo ? Undo.AddComponent(go, type) : go.AddComponent(type);
            if (component == null) throw Fail("Could not add " + type.Name);

            var serialized = new SerializedObject(component);
            var oldSet = old?["set"] as JObject;
            JObject set = Section(data, "set") ?? new JObject();
            foreach (JProperty value in set.Properties())
            {
                SerializedProperty target = serialized.FindProperty(value.Name)
                                            ?? serialized.FindProperty($"<{value.Name}>k__BackingField")
                                            ?? throw Fail($"{type.Name} has no property \"{value.Name}\"");
                // "@path" points at a scene object. It's linked on the scene copy after Apply.
                bool sceneLink = (value.Value is JArray items ? items.ToArray() : new[] { value.Value })
                    .Any(v => v.Type == JTokenType.String && ((string)v).StartsWith("@"));
                if (sceneLink && target.propertyType != SerializedPropertyType.String) continue;
                bool changed = Changed(oldSet, set, value.Name, fresh);
                if (IsLink(target, value.Value))
                {
                    links.Add((component, target.propertyPath, value.Value, changed, current));
                    continue;
                }
                if (!changed) continue;
                SetValue(target, value.Value);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private void SetValue(SerializedProperty target, JToken value)
        {
            switch (target.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum: target.intValue = (int)value; break;
                case SerializedPropertyType.Boolean: target.boolValue = (bool)value; break;
                case SerializedPropertyType.Float: target.floatValue = (float)value; break;
                case SerializedPropertyType.String: target.stringValue = (string)value; break;
                case SerializedPropertyType.Color: target.colorValue = ThemeColor((string)value); break;
                case SerializedPropertyType.Vector2:
                    float[] v = Numbers(value, 2);
                    target.vector2Value = new Vector2(v[0], v[1]);
                    break;
                case SerializedPropertyType.ObjectReference:
                    Type field = FieldType(target.serializedObject.targetObject.GetType(), target.propertyPath);
                    target.objectReferenceValue = value.Type == JTokenType.Null ? null
                        : LoadAsset((string)value, field, target.propertyPath);
                    break;
                default: throw Fail($"Property type {target.propertyType} is not supported yet");
            }
        }

        private Color ThemeColor(string role)
        {
            if (role == null) return Color.white;
            if (role.StartsWith("#"))
                return ColorUtility.TryParseHtmlString(role, out Color hex) ? hex : throw Fail($"Bad color \"{role}\"");
            if (!theme.TryGetColor(role, out Color color)) throw Fail($"Theme has no color for \"{role}\"");
            return color;
        }

        private JObject Section(JObject node, string key)
        {
            JToken token = node[key];
            if (token == null) return null;
            return token as JObject ?? throw Fail($"\"{key}\" must be an object");
        }

        private float[] Numbers(JToken token, int count)
        {
            if (token == null) return new float[count];
            float[] values = token.ToObject<float[]>();
            if (values.Length != count) throw Fail($"Expected {count} numbers, got {values.Length}");
            return values;
        }

        private void CheckKeys(JObject data, params string[] allowed)
        {
            if (data == null) return;
            foreach (JProperty p in data.Properties())
                if (!allowed.Contains(p.Name)) throw Fail($"Unknown key \"{p.Name}\"");
        }

        private Exception Fail(string message) =>
            new InvalidOperationException($"{message} (at \"{current}\").");
    }
}
