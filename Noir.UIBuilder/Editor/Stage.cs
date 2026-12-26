using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    /// <summary>A temporary, unsaved canvas drawn over everything in the Game view.</summary>
    internal static class Stage
    {
        private const string Name = "__NoirUIPreview";
        private const string TempPrefab = "Assets/__NoirUIPreview.prefab";

        public static Transform Open(Canvas like, Vector2 size)
        {
            Close();
            var go = new GameObject(Name, typeof(Canvas), typeof(CanvasScaler))
                { hideFlags = HideFlags.HideAndDontSave };
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            var scaler = go.GetComponent<CanvasScaler>();
            CanvasScaler real = like != null ? like.rootCanvas.GetComponent<CanvasScaler>() : null;
            scaler.uiScaleMode = real != null ? real.uiScaleMode : CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = real != null ? real.referenceResolution : size;
            scaler.screenMatchMode = real != null ? real.screenMatchMode : CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = real != null ? real.matchWidthOrHeight : 0.5f;
            scaler.scaleFactor = real != null ? real.scaleFactor : 1;

            // Hides the current UI behind the preview without touching it.
            var backdrop = new GameObject("Backdrop", typeof(Image));
            backdrop.transform.SetParent(go.transform, false);
            var rect = (RectTransform)backdrop.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            backdrop.GetComponent<Image>().color = new Color(.15f, .15f, .15f);
            return go.transform;
        }

        public static void Show(Transform stage)
        {
            foreach (Transform t in stage.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.HideAndDontSave;

            EditorApplication.ExecuteMenuItem("Window/General/Game");
            Refresh();
        }

        public static void ShowVersion(string snapshot, Canvas like, Vector2 size)
        {
            Transform stage = Open(like, size);
            try
            {
                // Unity can only load a prefab from inside Assets, so borrow a temporary copy.
                File.Copy(snapshot, TempPrefab, true);
                AssetDatabase.ImportAsset(TempPrefab);
                UnityEngine.Object.Instantiate(
                    AssetDatabase.LoadAssetAtPath<GameObject>(TempPrefab), stage, false);
            }
            finally
            {
                AssetDatabase.DeleteAsset(TempPrefab);
            }
            Show(stage);
        }

        public static void Close()
        {
            foreach (Canvas c in Resources.FindObjectsOfTypeAll<Canvas>())
                if (c != null && c.name == Name)
                    UnityEngine.Object.DestroyImmediate(c.gameObject);
            Refresh();
        }

        private static void Refresh()
        {
            Canvas.ForceUpdateCanvases();
            EditorApplication.QueuePlayerLoopUpdate();
            InternalEditorUtility.RepaintAllViews();
        }
    }
}
