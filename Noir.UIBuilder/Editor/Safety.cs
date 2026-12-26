using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Noir.UIBuilder
{
    internal static class Safety
    {
        /// <summary>Saves a full copy of the scene before the tool changes existing UI.</summary>
        public static void BackupScene(Scene scene)
        {
            Directory.CreateDirectory("Assets/NoirUIBackups");
            AssetDatabase.Refresh();
            string name = string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name;
            string path = $"Assets/NoirUIBackups/{name} {DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.unity";
            if (!EditorSceneManager.SaveScene(scene, path, true))
                throw new InvalidOperationException("Couldn't back up the scene, so nothing was changed.");
        }
    }

    // Asks before a UI prefab is deleted from the Project window.
    internal sealed class DeleteGuard : UnityEditor.AssetModificationProcessor
    {
        private static AssetDeleteResult OnWillDeleteAsset(string path, RemoveAssetOptions options)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null || prefab.GetComponent<NoirUIElement>() == null)
                return AssetDeleteResult.DidNotDelete; // let Unity carry on

            return EditorUtility.DisplayDialog("This prefab holds a UI",
                $"Every scene that uses {path} will lose that UI.\n\nTo keep it in a scene, " +
                "right-click it there and choose Prefab > Unpack Completely first.", "Delete anyway", "Keep it")
                ? AssetDeleteResult.DidNotDelete
                : AssetDeleteResult.FailedDelete;
        }
    }
}
