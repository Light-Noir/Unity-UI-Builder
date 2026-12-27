using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Noir.UIBuilder
{
    /// <summary>Connections between a UI and objects elsewhere in the scene.</summary>
    internal static class Dependencies
    {
        public static JArray Scan(GameObject ui, Dictionary<GameObject, string> ids)
        {
            var result = new JArray();
            var all = ui.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Component>(true));
            foreach (Component owner in all)
            {
                if (owner == null || owner is Transform || owner is NoirUIElement) continue;
                bool inside = owner.transform.IsChildOf(ui.transform);

                SerializedProperty p = new SerializedObject(owner).GetIterator();
                bool enter = true;
                while (p.Next(enter))
                {
                    enter = p.propertyType != SerializedPropertyType.String; // don't walk characters
                    if (p.propertyType != SerializedPropertyType.ObjectReference || p.name == "m_GameObject") continue;
                    UnityEngine.Object value = p.objectReferenceValue;
                    GameObject target = value is Component c ? c.gameObject : value as GameObject;
                    if (target == null || AssetDatabase.Contains(value)) continue;
                    if (target.transform.IsChildOf(ui.transform) == inside) continue; // same side

                    JObject from = End(owner.gameObject, owner.GetType(), ids);
                    JObject to = End(target, value.GetType(), ids);
                    if (from != null && to != null)
                        result.Add(new JObject { ["from"] = from, ["field"] = p.propertyPath, ["to"] = to });
                }
            }
            return result;
        }

        private static JObject End(GameObject go, Type type, Dictionary<GameObject, string> ids)
        {
            var end = new JObject { ["type"] = type.FullName };
            if (ids.TryGetValue(go, out string id)) end["id"] = id;
            else
            {
                string path = go.name;
                for (Transform t = go.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                end["object"] = path;
            }
            return end;
        }

        /// <summary>
        /// Without a built UI, only checks that the outside objects exist.
        /// With one, also fills connections that are empty.
        /// </summary>
        public static List<string> Check(JObject doc, GameObject ui)
        {
            var notes = new List<string>();
            var all = (doc["dependencies"] as JArray ?? new JArray()).Concat(SceneLinks(doc["root"]));
            foreach (JToken dependency in all.ToList())
            {
                JToken from = dependency["from"], to = dependency["to"];
                string field = (string)dependency["field"];
                string label = $"{Describe(from)}.{field} → {Describe(to)}";

                UnityEngine.Object owner = Find(from, ui, out string fromProblem);
                UnityEngine.Object target = Find(to, ui, out string toProblem);
                string problem = fromProblem ?? toProblem;
                if (problem != null)
                {
                    notes.Add($"Not linked: {label} ({problem})");
                    continue;
                }
                if (ui == null || owner == null || target == null) continue;

                var serialized = new SerializedObject(owner);
                SerializedProperty property = serialized.FindProperty(field) ?? Grow(serialized, field);
                if (property == null) notes.Add($"Set by hand: {label}");
                else if (property.objectReferenceValue == null)
                {
                    property.objectReferenceValue = target;
                    serialized.ApplyModifiedProperties(); // recorded for Undo and as a prefab override
                    notes.Add($"Linked: {label}");
                }
                else if (property.objectReferenceValue != target) notes.Add($"Kept your value: {label}");
            }
            return notes;
        }

        // Makes room in a list. Button events also need a method, so those are left to you.
        private static SerializedProperty Grow(SerializedObject serialized, string field)
        {
            int at = field.LastIndexOf(".Array.data[", StringComparison.Ordinal);
            if (at < 0 || !field.EndsWith("]")) return null;
            SerializedProperty list = serialized.FindProperty(field.Substring(0, at));
            if (list == null) return null;
            string index = field.Substring(at + 12, field.Length - at - 13);
            list.arraySize = Mathf.Max(list.arraySize, int.Parse(index) + 1);
            return serialized.FindProperty(field);
        }

        private static string Describe(JToken end) =>
            $"{(string)end["id"] ?? (string)end["object"]} ({((string)end["type"]).Split('.').Last()})";

        private static bool IsA(Type type, string name)
        {
            for (; type != null; type = type.BaseType)
                if (type.FullName == name) return true;
            return false;
        }

        // Turns "@Path/To/Object" values in "set" into connections.
        private static IEnumerable<JObject> SceneLinks(JToken element)
        {
            if (element == null) yield break;
            foreach (JToken component in element["components"] ?? new JArray())
            foreach (JProperty p in (component["set"] as JObject ?? new JObject()).Properties())
            {
                bool list = p.Value is JArray;
                JToken[] values = list ? p.Value.ToArray() : new[] { p.Value };
                for (int i = 0; i < values.Length; i++)
                {
                    string value = values[i].Type == JTokenType.String ? (string)values[i] : "";
                    if (!value.StartsWith("@")) continue;

                    Type owner = TypeCache.GetTypesDerivedFrom<Component>()
                        .FirstOrDefault(t => t.FullName == (string)component["type"]);
                    Type field = owner == null ? null : Builder.FieldType(owner, p.Name);
                    if (field != null && list)
                        field = field.IsArray ? field.GetElementType() : field.GetGenericArguments().FirstOrDefault();
                    if (field == null || !typeof(UnityEngine.Object).IsAssignableFrom(field)) continue;

                    yield return new JObject
                    {
                        ["from"] = new JObject { ["id"] = element["id"], ["type"] = component["type"] },
                        ["field"] = list ? $"{p.Name}.Array.data[{i}]" : p.Name,
                        ["to"] = new JObject { ["object"] = value.Substring(1), ["type"] = field.FullName }
                    };
                }
            }
            foreach (JToken child in element["children"] ?? new JArray())
            foreach (JObject link in SceneLinks(child))
                yield return link;
        }

        // Exact path and type only. It never guesses between look-alikes.
        private static UnityEngine.Object Find(JToken end, GameObject ui, out string problem)
        {
            problem = null;
            GameObject go;
            string id = (string)end["id"];
            if (id != null)
            {
                if (ui == null) return null; // not built yet
                go = ui.GetComponentsInChildren<NoirUIElement>(true).FirstOrDefault(e => e.id == id)?.gameObject;
                if (go == null) { problem = $"no element \"{id}\""; return null; }
            }
            else
            {
                string[] parts = ((string)end["object"]).Split('/');
                var matches = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                    .Select(g => g.transform).Where(t => t.name == parts[0]);
                foreach (string part in parts.Skip(1))
                    matches = matches.SelectMany(t => t.Cast<Transform>()).Where(t => t.name == part);
                var found = matches.ToList();
                if (found.Count != 1)
                {
                    problem = found.Count == 0
                        ? $"\"{end["object"]}\" isn't in this scene"
                        : $"several objects are called \"{end["object"]}\"";
                    return null;
                }
                go = found[0].gameObject;
            }

            string typeName = (string)end["type"];
            if (typeName == typeof(GameObject).FullName || typeName == typeof(UnityEngine.Object).FullName) return go;
            Component component = go.GetComponents<Component>()
                .FirstOrDefault(c => c != null && IsA(c.GetType(), typeName));
            if (component == null) problem = $"{go.name} has no {typeName}";
            return component;
        }
    }
}
