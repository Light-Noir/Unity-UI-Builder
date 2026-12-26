using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Noir.UIBuilder
{
    internal sealed partial class Builder
    {
        /// <summary>Applies the file to a throwaway copy on the preview canvas.</summary>
        public static void Preview(JObject doc, ThemeAsset theme, Canvas canvas, bool overwrite,
            Transform stage, out string report)
        {
            var b = new Builder(theme, stage.gameObject.layer, overwrite);
            JObject node = b.ReadRoot(doc);
            NoirUIElement found = Find(doc, canvas);
            string path = TargetPath(doc, canvas);
            GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (original == null && found != null) original = found.gameObject;

            if (original != null)
            {
                GameObject copy = UnityEngine.Object.Instantiate(original, stage, false);
                copy.name = original.name;
                var marker = copy.GetComponent<NoirUIElement>();
                if (marker == null || marker.id != (string)node["id"])
                    throw b.Fail(path + " was not built from this file");
                b.Index(marker);
            }

            RectTransform root = b.Apply(node, stage);
            b.RemoveStale(root.gameObject);
            b.Link();
            report = b.Report();
        }
    }
}
