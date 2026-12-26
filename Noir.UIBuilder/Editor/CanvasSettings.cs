using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>The "canvas" section of a UI file.</summary>
    internal static class CanvasSettings
    {
        public static JObject Read(Canvas canvas)
        {
            Canvas root = canvas.rootCanvas;
            var data = new JObject
            {
                ["renderMode"] = root.renderMode.ToString(),
                ["sortingOrder"] = root.sortingOrder,
                ["pixelPerfect"] = root.pixelPerfect
            };

            var s = root.GetComponent<CanvasScaler>();
            if (s != null)
            {
                data["uiScaleMode"] = s.uiScaleMode.ToString();
                data["referenceResolution"] = new JArray(s.referenceResolution.x, s.referenceResolution.y);
                data["screenMatchMode"] = s.screenMatchMode.ToString();
                data["matchWidthOrHeight"] = s.matchWidthOrHeight;
                data["scaleFactor"] = s.scaleFactor;
                data["referencePixelsPerUnit"] = s.referencePixelsPerUnit;
            }
            return data;
        }

        public static List<string> Differences(JObject wanted, Canvas canvas)
        {
            var result = new List<string>();
            JObject actual = JObject.Parse(Read(canvas).ToString()); // same number types as a file
            foreach (JProperty p in wanted.Properties())
                if (!JToken.DeepEquals(p.Value, actual[p.Name]))
                    result.Add($"{p.Name}: canvas has {Short(actual[p.Name])}, file has {Short(p.Value)}");
            return result;
        }

        private static string Short(JToken t) => t?.ToString(Newtonsoft.Json.Formatting.None) ?? "nothing";

        public static void ApplyScaler(JObject data, CanvasScaler s)
        {
            if (data["uiScaleMode"] != null) s.uiScaleMode = Parse<CanvasScaler.ScaleMode>(data["uiScaleMode"]);
            if (data["screenMatchMode"] != null)
                s.screenMatchMode = Parse<CanvasScaler.ScreenMatchMode>(data["screenMatchMode"]);
            if (data["referenceResolution"] is JArray r) s.referenceResolution = new Vector2((float)r[0], (float)r[1]);
            s.matchWidthOrHeight = (float?)data["matchWidthOrHeight"] ?? s.matchWidthOrHeight;
            s.scaleFactor = (float?)data["scaleFactor"] ?? s.scaleFactor;
            s.referencePixelsPerUnit = (float?)data["referencePixelsPerUnit"] ?? s.referencePixelsPerUnit;
        }

        public static void Apply(JObject data, Canvas canvas)
        {
            Canvas root = canvas.rootCanvas;
            var scaler = root.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = Undo.AddComponent<CanvasScaler>(root.gameObject);
            Undo.RecordObjects(new UnityEngine.Object[] { root, scaler }, "Canvas settings");

            if (data["renderMode"] != null) root.renderMode = Parse<RenderMode>(data["renderMode"]);
            if (root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera == null)
                root.worldCamera = Camera.main;
            root.sortingOrder = (int?)data["sortingOrder"] ?? root.sortingOrder;
            root.pixelPerfect = (bool?)data["pixelPerfect"] ?? root.pixelPerfect;
            ApplyScaler(data, scaler);
        }

        private static T Parse<T>(JToken token) => (T)Enum.Parse(typeof(T), (string)token);
    }
}
