using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Noir.UIBuilder
{
    // Fills script fields with elements named as "#id". Runs after everything is built.
    internal sealed partial class Builder
    {
        private readonly Dictionary<string, GameObject> built = new Dictionary<string, GameObject>();
        private readonly List<string> wiring = new List<string>();
        private readonly List<(Component component, string path, JToken value, bool changed, string element)> links =
            new List<(Component, string, JToken, bool, string)>();

        private static bool IsLink(SerializedProperty property, JToken value) =>
            property.propertyType == SerializedPropertyType.ObjectReference
                ? value.Type == JTokenType.String && ((string)value).StartsWith("#")
                : property.isArray && property.propertyType != SerializedPropertyType.String && value is JArray;

        private void Link()
        {
            foreach (var (component, path, value, changed, element) in links)
            {
                current = element;
                var serialized = new SerializedObject(component);
                SerializedProperty property = serialized.FindProperty(path);
                string field = $"{component.GetType().Name}.{path}";
                Type type = FieldType(component.GetType(), path) ?? throw Fail("Can't wire " + field);

                bool list = value is JArray;
                if (list != property.isArray)
                    throw Fail(field + (list ? " is not a list" : " is a list, so write [\"#a\", \"#b\"]"));
                if (list) type = type.IsArray ? type.GetElementType() : type.GetGenericArguments()[0];

                List<string> wanted = list
                    ? value.Select(v => (string)v).ToList()
                    : new List<string> { (string)value };
                var targets = wanted.Select(w => Resolve(w, type, field)).ToList();

                IEnumerable<SerializedProperty> Slots() => list
                    ? Enumerable.Range(0, property.arraySize).Select(i => property.GetArrayElementAtIndex(i))
                    : new[] { property };

                // Write if the file changed it or it's empty. Otherwise your own choice stays.
                if (changed || (targets.Count > 0 && !Slots().Any())
                    || Slots().Any(s => s.objectReferenceValue == null))
                {
                    if (list) property.arraySize = targets.Count;
                    int i = 0;
                    foreach (SerializedProperty slot in Slots()) slot.objectReferenceValue = targets[i++];

                    if (serialized.ApplyModifiedPropertiesWithoutUndo()
                        && !added.Contains(component.name) && !updated.Contains(component.name))
                        updated.Add(component.name);
                }

                bool matches = Slots().Select(s => s.objectReferenceValue).SequenceEqual(targets);
                string names = string.Join(", ", wanted.Select(w => w.StartsWith("#") ? w.Substring(1) : System.IO.Path.GetFileName(w)));
                wiring.Add(matches
                    ? $"{field} ← {names} ({type.Name})"
                    : $"{field}: kept your manual value (the file says {names})");
            }
        }

        private UnityEngine.Object Resolve(string link, Type type, string field)
        {
            if (link == null) throw Fail(field + " has an empty entry");
            if (!link.StartsWith("#")) return LoadAsset(link, type, field);
            string id = link.Substring(1);
            if (!built.TryGetValue(id, out GameObject go)) throw Fail($"{field}: no element has the id \"{id}\"");
            if (type == typeof(GameObject) || type == typeof(UnityEngine.Object)) return go;

            Component found = typeof(Component).IsAssignableFrom(type) || type.IsInterface
                ? go.GetComponent(type)
                : null;
            if (found == null) throw Fail($"{field} needs a {type.Name}, but \"{id}\" has none");
            return found;
        }

        // "path" or "path::subAssetName", as whatever type the field expects.
        private UnityEngine.Object LoadAsset(string path, Type type, string field)
        {
            string[] parts = path.Split(new[] { "::" }, StringSplitOptions.None);
            type = type ?? typeof(UnityEngine.Object);
            UnityEngine.Object asset;
            if (parts.Length == 2)
                asset = AssetDatabase.LoadAllAssetsAtPath(parts[0])
                    .FirstOrDefault(a => a.name == parts[1] && type.IsInstanceOfType(a));
            else if (typeof(Component).IsAssignableFrom(type))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                asset = prefab != null ? prefab.GetComponent(type) : null;
            }
            else asset = AssetDatabase.LoadAssetAtPath(path, type);

            if (asset == null) throw Fail($"{field}: no {type.Name} at \"{path}\"");
            return asset;
        }

        // The declared type of a serialized field, including private ones in base classes.
        internal static Type FieldType(Type type, string path)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public
                                       | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (string part in path.Split('.'))
            {
                FieldInfo field = null;
                for (Type t = type; t != null && field == null; t = t.BaseType)
                    field = t.GetField(part, Flags);
                if (field == null) return null;
                type = field.FieldType;
            }
            return type;
        }
    }

    /// <summary>RTLTMPro support without a hard dependency on the package.</summary>
    internal static class Rtl
    {
        public static Type Type => TypeCache.GetTypesDerivedFrom<TMPro.TextMeshProUGUI>()
            .FirstOrDefault(t => t.FullName == "RTLTMPro.RTLTextMeshPro");

        public static bool Is(Component c) => Type != null && Type.IsInstanceOfType(c);

        // Use RTLTMPro's own property: in some versions it hides TMP's, so TMP_Text would skip shaping.
        public static void SetText(TMPro.TMP_Text label, string value)
        {
            if (!Is(label)) label.text = value;
            else Type.GetProperty("text", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .SetValue(label, value);
        }

        // The letters as typed, not the shaped glyphs.
        public static string GetText(TMPro.TMP_Text label) =>
            Is(label) ? (string)Type.GetProperty("OriginalText").GetValue(label) : label.text;
    }

}
