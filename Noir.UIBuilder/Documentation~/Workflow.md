# Workflow

Open **Window > Noir > UI Builder**.

## New screen
1. Ask an AI for a page, giving it `Docs/AI_GUIDE.md`, or write the JSON yourself.
2. Pick the file and a theme (or **Create theme from file**).
3. **Preview** in the Game view, read the changes and warnings, then **Apply**.

## Change a screen
Edit the JSON and keep the ids. Only values that changed in the file (or theme) are rewritten, so hand edits stay. **Overwrite manual edits** reapplies everything in the file.

## Bring in an existing screen
Commit first. Select its root, **Export selected UI**, then Preview: it should report no changes. Export in the scene that holds the objects it connects to.

## Theme, history, scripts
- Change palette or theme colors, then Preview any page to apply them to all UIs using that theme.
- History lists earlier prefabs: **View**, then **Restore**.
- `"#id"` fills script fields with elements. Outside scene objects are linked only when exactly one matches by path and type.

## Limitations
- Click events (UnityEvents) are not created; wire them in code or by hand.
- Preview and History show the prefab, not overrides on the scene object.
- Export skips built-in Unity sprites, legacy Text and nested serialized settings. Test a fresh build before using an export as a template.
- Removing a component entry removes the component, with any values you set on it.
- Contrast checks skip sprite backgrounds; notch sizes are approximate.
- Deleting a UI prefab removes that UI from scenes using it. Keep your project in version control.
