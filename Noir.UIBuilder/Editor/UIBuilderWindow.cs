using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Noir.UIBuilder
{
    public class UIBuilderWindow : EditorWindow
    {
        [SerializeField] private TextAsset file;
        [SerializeField] private ThemeAsset theme;
        [SerializeField] private Canvas canvas;

        private bool overwrite;
        private bool previewing;
        private int viewing = -1;
        private List<(string path, int count)> pending;
        private string missing, colorView, problems, notes;
        private string previewSource, changes, message;
        private MessageType messageType;
        private int version;
        private Vector2 scroll;

        [MenuItem("Window/Noir/UI Builder")]
        private static void Open() => GetWindow<UIBuilderWindow>("Noir UI Builder");

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayMode;

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            ClearPreview();
        }

        private void OnPlayMode(PlayModeStateChange change) => ClearPreview();

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUI.BeginChangeCheck();
            file = (TextAsset)EditorGUILayout.ObjectField("UI File", file, typeof(TextAsset), false);
            theme = (ThemeAsset)EditorGUILayout.ObjectField("Theme", theme, typeof(ThemeAsset), false);
            canvas = (Canvas)EditorGUILayout.ObjectField("Canvas (optional)", canvas, typeof(Canvas), true);
            overwrite = EditorGUILayout.Toggle("Overwrite manual edits", overwrite);
            if (EditorGUI.EndChangeCheck())
            {
                ClearPreview();
                version = 0;
                pending = null;
            }

            DrawThemeTools();

            bool ready = file != null && theme != null && !EditorApplication.isPlaying
                         && PrefabStageUtility.GetCurrentPrefabStage() == null;

            using (new EditorGUI.DisabledScope(!ready))
                if (GUILayout.Button("Preview", GUILayout.Height(28)))
                    Run(MakePreview);

            if (previewing) DrawPreview(ready);
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, messageType);
            if (ready) DrawHistory();
            if (!EditorApplication.isPlaying
                && PrefabStageUtility.GetCurrentPrefabStage() == null) DrawExport();

            EditorGUILayout.EndScrollView();
        }

        private void DrawThemeTools()
        {
            JObject block = null;
            try { if (file != null) block = JObject.Parse(file.text)["theme"] as JObject; }
            catch { } // Preview reports a broken file

            if (block != null && GUILayout.Button(theme == null ? "Create theme from file" : "Add new theme roles from file"))
            {
                Run(() => theme = ThemeFromFile.Apply(block, theme, AssetDatabase.GetAssetPath(file)));
                ClearPreview();
                GUIUtility.ExitGUI();
            }
            if (theme != null && GUILayout.Button("Save theme notes for AI")) Run(SaveNotes);
        }

        private void SaveNotes()
        {
            var lines = new List<string> { "# UI theme: " + theme.name, "", "Color roles:" };
            foreach (ColorRole entry in theme.colors)
                if (theme.TryGetColor(entry.role, out Color color))
                    lines.Add($"- {entry.role}: #{ColorUtility.ToHtmlStringRGB(color)}");
            lines.Add("");
            lines.Add("Text styles:");
            lines.AddRange(theme.textStyles.Select(s => $"- {s.name}: {s.size}"));

            string path = Path.ChangeExtension(AssetDatabase.GetAssetPath(theme), null) + " notes.md";
            File.WriteAllLines(path, lines);
            AssetDatabase.ImportAsset(path);
            messageType = MessageType.Info;
            message = "Saved " + path + ". Add it to your AI project's knowledge.";
        }

        private void OnSelectionChange() => Repaint();

        private void DrawExport()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Existing UI", EditorStyles.boldLabel);
            GameObject selected = Selection.activeGameObject;
            using (new EditorGUI.DisabledScope(selected == null || !selected.scene.IsValid()))
                if (GUILayout.Button("Export selected UI"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("Export UI", selected.name, "json", "");
                    int choice = path.Length == 0 ? 1 : EditorUtility.DisplayDialogComplex("Export the theme too?",
                        "Create a new theme and palette from this UI's colors, fonts and text sizes?",
                        "Create theme", "Cancel", "Use selected theme");
                    if (choice != 1)
                        Run(() =>
                        {
                            if (choice == 2 && theme == null)
                                throw new InvalidOperationException("Select a theme first, or create one.");
                            ClearPreview();
                            ThemeAsset used = theme;
                            message = Exporter.Export(selected, ref used, path, choice == 0);
                            theme = used;
                            messageType = MessageType.Info;
                            file = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                        });
                    GUIUtility.ExitGUI();
                }
        }

        private void DrawPreview(bool ready)
        {
            string shownName = colorView == null ? "The new result is" : Path.GetFileName(colorView) + " is";
            EditorGUILayout.LabelField(shownName + " showing in the Game view.", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(changes.Trim(), MessageType.None);

            if (string.IsNullOrEmpty(problems))
                EditorGUILayout.HelpBox("No layout or readability problems found.", MessageType.Info);
            else
                EditorGUILayout.HelpBox(problems, MessageType.Warning);
            EditorGUILayout.LabelField("Change the Game view resolution to see other screens.",
                EditorStyles.miniLabel);
            if (!string.IsNullOrEmpty(notes)) EditorGUILayout.HelpBox(notes, MessageType.Warning);
            DrawOthers();

            bool stale = file == null || file.text != previewSource;
            if (stale) EditorGUILayout.HelpBox("The file changed. Preview it again.", MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!ready || stale))
                    if (GUILayout.Button("Apply")) Run(ApplyFile);
                if (GUILayout.Button("Cancel")) ClearPreview();
            }
        }

        private void DrawHistory()
        {
            string path = null;
            try { path = Builder.TargetPath(JObject.Parse(file.text), FindCanvas()); }
            catch { return; } // a broken file is reported by Preview

            string[] versions = History.List(path);
            if (versions.Length == 0) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("History of " + Path.GetFileName(path), EditorStyles.boldLabel);
            version = Mathf.Min(version, versions.Length - 1);
            version = EditorGUILayout.Popup(version, versions.Select(Label).ToArray());

            // While viewing, picking another version shows it straight away.
            if (viewing >= 0 && viewing != version) Run(() => View(versions[version]));

            using (new EditorGUILayout.HorizontalScope())
            {
                if (viewing < 0)
                {
                    if (GUILayout.Button("View")) Run(() => View(versions[version]));
                }
                else if (GUILayout.Button("Close view")) ClearPreview();

                if (GUILayout.Button("Restore"))
                {
                    Run(() => Restore(path, versions[version]));
                    GUIUtility.ExitGUI();
                }
            }
            if (viewing >= 0)
                EditorGUILayout.HelpBox("This version is showing in the Game view.", MessageType.Info);
        }

        private void View(string snapshot)
        {
            ClearPreview();
            Stage.ShowVersion(snapshot, FindCanvas(), DesignSize(JObject.Parse(file.text)));
            viewing = version;
        }

        // "2026-12-22_14-03-12-123 before update" -> "2026-12-22  14:03:12  before update"
        private static string Label(string snapshot)
        {
            string n = Path.GetFileNameWithoutExtension(snapshot);
            return $"{n.Substring(0, 10)}  {n.Substring(11, 8).Replace('-', ':')}  {n.Substring(24)}";
        }

        private void Run(Action action)
        {
            message = null;
            try { action(); }
            catch (Exception e)
            {
                messageType = MessageType.Error;
                message = e.Message;
                Debug.LogException(e);
            }
        }

        private Canvas FindCanvas()
        {
            if (canvas != null) return canvas;
            Canvas found = FindAnyObjectByType<Canvas>();
            return found != null ? found.rootCanvas : null;
        }

        private Vector2 DesignSize(JObject doc)
        {
            float[] design = doc["designSize"]?.ToObject<float[]>();
            if (design != null) return new Vector2(design[0], design[1]);
            Canvas target = FindCanvas();
            var scaler = target != null ? target.rootCanvas.GetComponent<CanvasScaler>() : null;
            return scaler != null ? scaler.referenceResolution : new Vector2(1920, 1080);
        }

        private void ClearPreview()
        {
            Stage.Close();
            previewing = false;
            viewing = -1;
            colorView = null;
        }

        private void DrawOthers()
        {
            if (!string.IsNullOrEmpty(missing))
                EditorGUILayout.HelpBox("No color set for: " + missing, MessageType.Warning);
            if (pending == null || pending.Count == 0) return;

            EditorGUILayout.LabelField("Other UIs that Apply will recolor");
            foreach (var (path, count) in pending)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"{Path.GetFileName(path)}: {count} color(s)");
                    bool shown = colorView == path;
                    if (GUILayout.Button(shown ? "Back" : "View", GUILayout.Width(80)))
                    {
                        if (shown) Run(MakePreview);
                        else Run(() => ViewColors(path));
                        GUIUtility.ExitGUI();
                    }
                }
        }

        private void ViewColors(string path)
        {
            Transform stage = Stage.Open(FindCanvas(), DesignSize(new JObject()));
            GameObject copy = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path), stage, false);
            Colors.Recolor(copy, theme, null);
            Check(stage, DesignSize(new JObject()));
            Stage.Show(stage);
            notes = null;
            colorView = path;
        }

        // The UI being previewed is the last thing added to the stage.
        private void Check(Transform stage, Vector2 design) =>
            problems = Checks.Run(stage.GetChild(stage.childCount - 1).gameObject,
                stage.GetComponent<CanvasScaler>(), design);

        private void MakePreview()
        {
            ClearPreview();
            JObject doc = JObject.Parse(file.text);
            Canvas like = FindCanvas();
            Transform stage = Stage.Open(like, DesignSize(doc));
            try
            {
                Builder.Preview(doc, theme, like, overwrite, stage, out changes);
                var lines = Dependencies.Check(doc, null);
                if (doc["canvas"] is JObject settings)
                {
                    CanvasSettings.ApplyScaler(settings, stage.GetComponent<CanvasScaler>());
                    if (like != null)
                        lines.AddRange(CanvasSettings.Differences(settings, like).Select(d => "Canvas " + d));
                }
                notes = string.Join("\n", lines);
                Check(stage, DesignSize(doc));
                Stage.Show(stage);
            }
            catch
            {
                Stage.Close();
                throw;
            }
            var roles = new HashSet<string>();
            string target = Builder.TargetPath(doc, like);
            pending = Colors.Run(theme, false, roles).Where(p => p.path != target).ToList();
            missing = string.Join(", ", roles);
            colorView = null;
            previewing = true;
            previewSource = file.text;
        }

        private void ApplyFile()
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                ClearPreview();
                JObject doc = JObject.Parse(file.text);
                Vector2 size = DesignSize(doc);
                canvas = FindCanvas();
                var settings = doc["canvas"] as JObject;
                if (canvas == null)
                {
                    canvas = CreateCanvas(size);
                    if (settings != null) CanvasSettings.Apply(settings, canvas);
                }
                else if (settings != null)
                {
                    var differences = CanvasSettings.Differences(settings, canvas);
                    int answer = differences.Count == 0 ? 2 : EditorUtility.DisplayDialogComplex(
                        "Canvas settings differ",
                        string.Join("\n", differences) + "\n\nChanging them affects everything on this canvas.",
                        "Use the file's", "Cancel", "Keep the canvas's");
                    if (answer == 1) return;
                    if (answer == 0) CanvasSettings.Apply(settings, canvas);
                }

                GameObject root = Builder.Sync(doc, file.text, theme, canvas, overwrite, out string report);
                foreach (string note in Dependencies.Check(doc, root)) report += "\n" + note;
                Undo.CollapseUndoOperations(group);
                int others = Colors.Run(theme, true, null).Count;
                if (others > 0) report += $"\nAlso recolored {others} other UI(s).";
                Selection.activeGameObject = root;

                var scaler = canvas.rootCanvas.GetComponent<CanvasScaler>();
                bool matches = scaler != null
                               && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize
                               && scaler.referenceResolution == size;
                messageType = matches ? MessageType.Info : MessageType.Warning;
                message = root.name + " is up to date." + report
                          + (matches ? "" : $"\nThe Canvas Scaler doesn't use {size.x} x {size.y}.");
                overwrite = false;
                version = 0;
                ClearPreview();
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private void Restore(string path, string snapshot)
        {
            int choice = EditorUtility.DisplayDialogComplex("Restore version",
                "Restore only the prefab, or also put the UI file back? " +
                "Restoring the file replaces its current text.",
                "Prefab and UI file", "Cancel", "Prefab only");
            if (choice == 1) return;

            ClearPreview();
            History.Restore(path, snapshot);

            var marker = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<NoirUIElement>();
            bool hasSource = marker != null && !string.IsNullOrEmpty(marker.source);
            if (choice == 0 && hasSource)
            {
                string filePath = AssetDatabase.GetAssetPath(file);
                File.WriteAllText(filePath, marker.source);
                AssetDatabase.ImportAsset(filePath);
            }

            version = 0;
            messageType = MessageType.Info;
            message = choice == 0 && !hasSource
                ? "Prefab restored. This version has no saved UI file."
                : "Restored.";
        }

        private static Canvas CreateCanvas(Vector2 size)
        {
            var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))
                { layer = LayerMask.NameToLayer("UI") };
            Undo.RegisterCreatedObjectUndo(go, "Create Canvas");

            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = size;
            scaler.matchWidthOrHeight = 0.5f;

            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var events = new GameObject("EventSystem", typeof(EventSystem));
                Undo.RegisterCreatedObjectUndo(events, "Create EventSystem");
#if ENABLE_INPUT_SYSTEM
                Type module = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
                if (module != null) events.AddComponent(module);
#else
                events.AddComponent<StandaloneInputModule>();
#endif
            }
            return canvas;
        }
    }
}
