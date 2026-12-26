using System;
using System.IO;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Noir.ColorPalette
{
    /// <summary>
    /// Editor window for browsing and editing a <see cref="PaletteAsset"/>.
    /// Collapsed rows are made for quick lookup (click a swatch to copy its HEX);
    /// press "Edit" on a row to change its name, color and description.
    /// </summary>
    public class PaletteWindow : EditorWindow
    {
        // ---------------------------------------------------------------
        // Layout constants
        // ---------------------------------------------------------------
        private const float RowHeight = 36f;
        private const float ButtonHeight = 18f;
        private const float WideLayoutWidth = 380f; // below this the HEX label is hidden
        private const float DetailsLabelWidth = 80f;

        private static readonly Color SwatchBorderColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        private static readonly GUIContent DeleteContent = new GUIContent("×", "Delete this color");
        private static readonly GUIContent NameLabel = new GUIContent("Name");
        private static readonly GUIContent ColorLabel = new GUIContent("Color");
        private static readonly GUIContent DescriptionLabel = new GUIContent("Description");

        // ---------------------------------------------------------------
        // State
        // ---------------------------------------------------------------

        // [SerializeField] keeps these alive across script recompiles,
        // entering play mode and editor layout changes.
        [SerializeField] private PaletteAsset selectedPalette;
        [SerializeField] private string searchQuery = string.Empty;
        [SerializeField] private Vector2 scrollPosition;

        private SerializedObject serializedPalette;
        private SerializedProperty colorsProperty;
        private SearchField searchField;
        private GUIStyle containerStyle;

        private GUIStyle ContainerStyle =>
            containerStyle ??= new GUIStyle { padding = new RectOffset(6, 6, 4, 4) };

        /// <summary>Other tools set this to report where a color (by ID) is used.</summary>
        public static Func<PaletteAsset, string, string> DescribeUsage;

        // ---------------------------------------------------------------
        // Opening the window
        // ---------------------------------------------------------------

        [MenuItem("Window/Noir/Color Palette")]
        public static void OpenWindow()
        {
            Open();
        }

        // Right-click a Palette Asset in the Project window -> "Open in Noir Color Palette".
        [MenuItem("Assets/Open in Noir Color Palette", true)]
        private static bool ValidateOpenSelected()
        {
            return Selection.activeObject is PaletteAsset;
        }

        [MenuItem("Assets/Open in Noir Color Palette")]
        private static void OpenSelected()
        {
            PaletteWindow window = Open();
            window.SetPalette(Selection.activeObject as PaletteAsset);
        }

        private static PaletteWindow Open()
        {
            PaletteWindow window = GetWindow<PaletteWindow>();

            // Convenience: if nothing is assigned yet, pick up the selected asset.
            if (window.selectedPalette == null && Selection.activeObject is PaletteAsset selected)
                window.SetPalette(selected);

            return window;
        }

        // ---------------------------------------------------------------
        // Unity callbacks
        // ---------------------------------------------------------------

        private void OnEnable()
        {
            titleContent = new GUIContent("Noir Color Palette");
            minSize = new Vector2(320f, 200f);

            searchField = new SearchField();

            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            SavePalette();
        }

        private void OnLostFocus()
        {
            SavePalette();
        }

        // Keeps the window in sync if the asset is edited somewhere else (e.g. the Inspector).
        private void OnInspectorUpdate()
        {
            Repaint();
        }

        private void OnUndoRedo()
        {
            Repaint();
        }

        private void OnGUI()
        {
            SyncSerializedObject();

            bool addRequested = DrawToolbar();

            if (serializedPalette == null)
            {
                DrawNoPaletteState();
                return;
            }

            int total = colorsProperty.arraySize;
            int visible = CountVisible();

            DrawSummary(total, visible);
            int deleteIndex = DrawColorList(visible);

            // Structural changes are applied AFTER everything has been drawn.
            // Changing the list while drawing it can desync IMGUI's layout pass
            // from the event pass and cause "control X's position in a group..." errors.
            if (deleteIndex >= 0 && ConfirmDelete(deleteIndex))
            {
                colorsProperty.DeleteArrayElementAtIndex(deleteIndex);
                GUI.FocusControl(null);
            }

            if (addRequested)
                AddColor();

            // Writes changes back to the asset, records Undo and marks the asset dirty.
            serializedPalette.ApplyModifiedProperties();

            if (deleteIndex >= 0 || addRequested)
                Repaint();
        }

        // ---------------------------------------------------------------
        // Palette selection / binding
        // ---------------------------------------------------------------

        private void SetPalette(PaletteAsset palette)
        {
            SavePalette();

            selectedPalette = palette;
            searchQuery = string.Empty;
            scrollPosition = Vector2.zero;

            // Forces SyncSerializedObject to rebind on the next OnGUI.
            serializedPalette = null;
            colorsProperty = null;

            Repaint();
        }

        private void SyncSerializedObject()
        {
            // "== null" is also true when the asset was deleted from the project.
            if (selectedPalette == null)
            {
                serializedPalette = null;
                colorsProperty = null;
                return;
            }

            if (serializedPalette == null || serializedPalette.targetObject != selectedPalette)
            {
                serializedPalette = new SerializedObject(selectedPalette);
                colorsProperty = serializedPalette.FindProperty(nameof(PaletteAsset.colors));
            }

            serializedPalette.Update();
        }

        private void SavePalette()
        {
            // SetDirty / ApplyModifiedProperties only mark the asset as modified.
            // Saving here means a crash can't lose your latest edits.
            if (selectedPalette != null)
                AssetDatabase.SaveAssetIfDirty(selectedPalette);
        }

        // ---------------------------------------------------------------
        // Toolbar
        // ---------------------------------------------------------------

        /// <returns>True if the "+ Add" button was pressed.</returns>
        private bool DrawToolbar()
        {
            bool addRequested = false;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();

                PaletteAsset picked = EditorGUILayout.ObjectField(
                    selectedPalette,
                    typeof(PaletteAsset),
                    false,
                    GUILayout.MinWidth(120f),
                    GUILayout.MaxWidth(220f)
                ) as PaletteAsset;

                if (EditorGUI.EndChangeCheck())
                {
                    SetPalette(picked);
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }

                GUILayout.Space(4f);

                using (new EditorGUI.DisabledScope(serializedPalette == null))
                {
                    searchQuery = searchField.OnToolbarGUI(searchQuery, GUILayout.MinWidth(80f));

                    if (GUILayout.Button("+ Add", EditorStyles.toolbarButton, GUILayout.Width(50f)))
                    {
                        addRequested = true;
                        GUI.FocusControl(null);
                    }
                }
            }

            return addRequested;
        }

        // ---------------------------------------------------------------
        // Empty state (no palette selected)
        // ---------------------------------------------------------------

        private void DrawNoPaletteState()
        {
            using (new EditorGUILayout.VerticalScope(ContainerStyle))
            {
                GUILayout.Space(8f);

                EditorGUILayout.HelpBox(
                    "Pick a Palette Asset above, or create a new one.",
                    MessageType.Info
                );

                GUILayout.Space(4f);

                if (GUILayout.Button("Create New Palette", GUILayout.Height(28f)))
                    CreatePalette();
            }
        }

        private void CreatePalette()
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Create Color Palette",
                "NewPalette",
                "asset",
                "Choose where to save the palette."
            );

            if (!string.IsNullOrEmpty(path))
            {
                PaletteAsset asset = CreateInstance<PaletteAsset>();
                asset.paletteName = Path.GetFileNameWithoutExtension(path);

                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssets();

                SetPalette(asset);
            }

            // Modal dialogs inside OnGUI leave IMGUI in an undefined state.
            GUIUtility.ExitGUI();
        }

        // ---------------------------------------------------------------
        // Header + list
        // ---------------------------------------------------------------

        private void DrawSummary(int total, int visible)
        {
            string title = string.IsNullOrWhiteSpace(selectedPalette.paletteName)
                ? selectedPalette.name
                : selectedPalette.paletteName;

            string count;
            if (!string.IsNullOrWhiteSpace(searchQuery))
                count = visible + " of " + total;
            else
                count = total == 1 ? "1 color" : total + " colors";

            using (new EditorGUILayout.HorizontalScope(ContainerStyle))
            {
                GUILayout.Label(title, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(count, EditorStyles.miniLabel);
            }
        }

        /// <returns>The index of the color whose delete button was pressed, or -1.</returns>
        private int DrawColorList(int visible)
        {
            int deleteIndex = -1;

            using (EditorGUILayout.ScrollViewScope scroll = new EditorGUILayout.ScrollViewScope(scrollPosition))
            using (new EditorGUILayout.VerticalScope(ContainerStyle))
            {
                scrollPosition = scroll.scrollPosition;

                if (visible == 0)
                {
                    if (colorsProperty.arraySize == 0)
                    {
                        EditorGUILayout.HelpBox(
                            "This palette is empty. Press \"+ Add\" to create your first color.",
                            MessageType.Info
                        );
                    }
                    else
                    {
                        EditorGUILayout.HelpBox(
                            "No colors match \"" + searchQuery.Trim() + "\".",
                            MessageType.None
                        );
                    }
                }
                else
                {
                    for (int i = 0; i < colorsProperty.arraySize; i++)
                    {
                        SerializedProperty element = colorsProperty.GetArrayElementAtIndex(i);

                        if (!IsVisible(element))
                            continue;

                        if (DrawColorCard(element))
                            deleteIndex = i;
                    }
                }
            }

            return deleteIndex;
        }

        // ---------------------------------------------------------------
        // One color card
        // ---------------------------------------------------------------

        /// <returns>True if the delete button was pressed.</returns>
        private bool DrawColorCard(SerializedProperty element)
        {
            SerializedProperty nameProperty =
                element.FindPropertyRelative(nameof(PaletteColor.colorName));
            SerializedProperty colorProperty =
                element.FindPropertyRelative(nameof(PaletteColor.color));
            SerializedProperty descriptionProperty =
                element.FindPropertyRelative(nameof(PaletteColor.description));

            Color color = colorProperty.colorValue;
            string hex = FormatHex(color);
            bool hasAlpha = hex.Length > 7;
            bool deleteClicked = false;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                Rect row = GUILayoutUtility.GetRect(0f, RowHeight, GUILayout.ExpandWidth(true));

                // --- Swatch (click to copy) ---------------------------------
                Rect swatchRect = new Rect(row.x, row.y, RowHeight, RowHeight);
                DrawSwatch(swatchRect, color, hasAlpha);
                EditorGUIUtility.AddCursorRect(swatchRect, MouseCursor.Link);

                if (GUI.Button(swatchRect, new GUIContent(string.Empty, "Click to copy " + hex), GUIStyle.none))
                    CopyHex(hex);

                // --- Buttons, laid out from right to left -------------------
                float buttonY = row.y + (row.height - ButtonHeight) * 0.5f;
                float right = row.xMax;

                Rect deleteRect = new Rect(right - 22f, buttonY, 22f, ButtonHeight);
                right = deleteRect.x - 3f;

                Rect editRect = new Rect(right - 38f, buttonY, 38f, ButtonHeight);
                right = editRect.x - 3f;

                Rect copyRect = new Rect(right - 42f, buttonY, 42f, ButtonHeight);
                right = copyRect.x - 6f;

                bool showHex = row.width >= WideLayoutWidth;
                if (showHex)
                {
                    Rect hexRect = new Rect(right - 68f, buttonY, 68f, ButtonHeight);
                    GUI.Label(hexRect, hex, EditorStyles.centeredGreyMiniLabel);
                    right = hexRect.x - 6f;
                }

                // --- Name + description -------------------------------------
                float textX = swatchRect.xMax + 8f;
                float textWidth = Mathf.Max(0f, right - textX);
                Rect nameRect = new Rect(textX, row.y + 2f, textWidth, 16f);
                Rect descriptionRect = new Rect(textX, row.y + 19f, textWidth, 15f);

                if (string.IsNullOrWhiteSpace(nameProperty.stringValue))
                {
                    using (new EditorGUI.DisabledScope(true))
                        GUI.Label(nameRect, "(unnamed)", EditorStyles.label);
                }
                else
                {
                    GUI.Label(nameRect, nameProperty.stringValue, EditorStyles.boldLabel);
                }

                if (!string.IsNullOrEmpty(descriptionProperty.stringValue))
                {
                    using (new EditorGUI.DisabledScope(true))
                        GUI.Label(descriptionRect, descriptionProperty.stringValue, EditorStyles.miniLabel);
                }

                // --- Buttons -------------------------------------------------
                if (GUI.Button(copyRect, "Copy", EditorStyles.miniButton))
                    CopyHex(hex);

                bool wasExpanded = element.isExpanded;
                element.isExpanded = GUI.Toggle(editRect, wasExpanded, "Edit", EditorStyles.miniButton);
                if (wasExpanded != element.isExpanded)
                    GUI.FocusControl(null);

                if (GUI.Button(deleteRect, DeleteContent, EditorStyles.miniButton))
                    deleteClicked = true;

                // --- Editable details ---------------------------------------
                if (element.isExpanded)
                {
                    GUILayout.Space(4f);

                    float previousLabelWidth = EditorGUIUtility.labelWidth;
                    EditorGUIUtility.labelWidth = DetailsLabelWidth;

                    EditorGUILayout.PropertyField(nameProperty, NameLabel);
                    EditorGUILayout.PropertyField(colorProperty, ColorLabel);
                    // The [TextArea] attribute on PaletteColor.description is honoured here.
                    EditorGUILayout.PropertyField(descriptionProperty, DescriptionLabel);

                    EditorGUIUtility.labelWidth = previousLabelWidth;

                    if (DescribeUsage != null && GUILayout.Button("Where is this used?"))
                    {
                        string usage = UsageOf(element);
                        EditorUtility.DisplayDialog("Color usage",
                            string.IsNullOrEmpty(usage) ? "No theme uses this color." : usage, "OK");
                        GUIUtility.ExitGUI();
                    }
                    GUILayout.Space(2f);
                }
            }

            return deleteClicked;
        }

        private string UsageOf(SerializedProperty element) =>
            DescribeUsage?.Invoke(selectedPalette,
                element.FindPropertyRelative(nameof(PaletteColor.id)).stringValue);

        private bool ConfirmDelete(int index)
        {
            string usage = UsageOf(colorsProperty.GetArrayElementAtIndex(index));
            return string.IsNullOrEmpty(usage) || EditorUtility.DisplayDialog(
                "This color is in use", usage + "\n\nDelete it anyway?", "Delete", "Cancel");
        }

        private static void DrawSwatch(Rect rect, Color color, bool hasAlpha)
        {
            // 1px border so very dark / very light colors are visible on any editor theme.
            EditorGUI.DrawRect(rect, SwatchBorderColor);

            Rect inner = new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
            Color opaque = new Color(color.r, color.g, color.b, 1f);

            if (!hasAlpha)
            {
                EditorGUI.DrawRect(inner, opaque);
                return;
            }

            // Same idea as Unity's own color field: the color on top and a
            // small bar at the bottom that shows how opaque it is.
            const float meterHeight = 5f;

            Rect colorRect = new Rect(inner.x, inner.y, inner.width, inner.height - meterHeight);
            Rect meterBackground = new Rect(inner.x, colorRect.yMax, inner.width, meterHeight);
            Rect meterFill = new Rect(
                meterBackground.x,
                meterBackground.y,
                meterBackground.width * Mathf.Clamp01(color.a),
                meterHeight
            );

            EditorGUI.DrawRect(colorRect, opaque);
            EditorGUI.DrawRect(meterBackground, Color.black);
            EditorGUI.DrawRect(meterFill, Color.white);
        }

        // ---------------------------------------------------------------
        // Actions
        // ---------------------------------------------------------------

        private void AddColor()
        {
            int index = colorsProperty.arraySize;
            colorsProperty.InsertArrayElementAtIndex(index);

            SerializedProperty element = colorsProperty.GetArrayElementAtIndex(index);
            element.FindPropertyRelative(nameof(PaletteColor.id)).stringValue = Guid.NewGuid().ToString("N");
            element.FindPropertyRelative(nameof(PaletteColor.colorName)).stringValue = "New Color";
            element.FindPropertyRelative(nameof(PaletteColor.description)).stringValue = string.Empty;
            element.FindPropertyRelative(nameof(PaletteColor.color)).colorValue = Color.white;

            // Open the new card right away so it can be named, and make sure it is visible.
            element.isExpanded = true;
            searchQuery = string.Empty;
            scrollPosition.y = float.MaxValue;
        }

        private void CopyHex(string hex)
        {
            EditorGUIUtility.systemCopyBuffer = hex;
            ShowNotification(new GUIContent("Copied " + hex));
        }

        // ---------------------------------------------------------------
        // Search + helpers
        // ---------------------------------------------------------------

        private int CountVisible()
        {
            int count = 0;

            for (int i = 0; i < colorsProperty.arraySize; i++)
            {
                if (IsVisible(colorsProperty.GetArrayElementAtIndex(i)))
                    count++;
            }

            return count;
        }

        private bool IsVisible(SerializedProperty element)
        {
            string query = searchQuery == null ? string.Empty : searchQuery.Trim();

            if (query.Length == 0)
                return true;

            string colorName = element.FindPropertyRelative(nameof(PaletteColor.colorName)).stringValue;
            string description = element.FindPropertyRelative(nameof(PaletteColor.description)).stringValue;
            Color color = element.FindPropertyRelative(nameof(PaletteColor.color)).colorValue;

            return ContainsIgnoreCase(colorName, query)
                || ContainsIgnoreCase(description, query)
                || ContainsIgnoreCase(FormatHex(color), query); // so you can search "ff00" too
        }

        private static bool ContainsIgnoreCase(string source, string value)
        {
            return !string.IsNullOrEmpty(source)
                && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// "#RRGGBB" for opaque colors, "#RRGGBBAA" when the color is translucent.
        /// </summary>
        private static string FormatHex(Color color)
        {
            string rgba = ColorUtility.ToHtmlStringRGBA(color);

            return rgba.EndsWith("FF", StringComparison.Ordinal)
                ? "#" + rgba.Substring(0, 6)
                : "#" + rgba;
        }
    }
}
