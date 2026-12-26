using System;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Noir.UIBuilder
{
    /// <summary>Copies of each prefab, kept in NoirUIHistory/ beside Assets.</summary>
    internal static class History
    {
        private const int Limit = 30;

        private static string Folder(string prefab) =>
            "NoirUIHistory/" + AssetDatabase.AssetPathToGUID(prefab);

        /// <returns>Snapshot files, newest first.</returns>
        public static string[] List(string prefab) =>
            Directory.Exists(Folder(prefab))
                ? Directory.GetFiles(Folder(prefab), "*.prefab").OrderByDescending(f => f).ToArray()
                : new string[0];

        public static void Save(string prefab, string label)
        {
            Directory.CreateDirectory(Folder(prefab));
            File.Copy(prefab, $"{Folder(prefab)}/{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff} {label}.prefab");
            foreach (string old in List(prefab).Skip(Limit)) File.Delete(old);
        }

        public static void Restore(string prefab, string snapshot)
        {
            byte[] data = File.ReadAllBytes(snapshot);
            Save(prefab, "before restore");
            File.WriteAllBytes(prefab, data); // the .meta stays, so references survive
            AssetDatabase.ImportAsset(prefab, ImportAssetOptions.ForceUpdate);
        }
    }
}
