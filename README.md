# Unity UI Builder

Build and update Unity uGUI screens from JSON files. Describe a screen or share a mockup with an AI, preview the result in the Game view, then apply it.

## Features

- **Build and update** by element ID, so changing a file keeps your hand edits to everything else.
- **Preview** in the Game view before anything changes, with layout and readability warnings.
- **History** of each UI prefab, which you can view and restore.
- **Themes and color palettes** to restyle screens from one place.
- **Script wiring** with `"#id"` references, plus sprite, prefab and ScriptableObject references.
- **Export** existing UI to JSON, including its canvas settings and scene connections.
- **AI-friendly format** with a written guide and JSON schema.

## Packages

| Package | What it does |
| --- | --- |
| [Noir Color Palette](Noir.ColorPalette) | A window for managing your project's colors. |
| [Noir UI Builder](Noir.UIBuilder) | Builds, updates, previews and exports uGUI screens. Needs the palette. |

## Requirements

- Unity 6 (6000.0 or newer)
- uGUI with TextMeshPro

## Install

In Unity, open **Window > Package Manager**, choose **+ > Install package from git URL**, and add these **in this order**:

```
https://github.com/Light-Noir/Unity-UI-Builder.git?path=/Noir.ColorPalette
https://github.com/Light-Noir/Unity-UI-Builder.git?path=/Noir.UIBuilder
```

Then import **TMP Essential Resources** from **Window > TextMeshPro**.

## Quick start

1. Copy `Examples/MainMenu.json` from the UI Builder package into your `Assets` folder.
2. Choose **Create > Noir > UI Theme**, assign a palette and pick a color for each role.
3. Open **Window > Noir > UI Builder** and select the file and theme.
4. Press **Preview**, then **Apply**.

## Using it with an AI

Give your assistant the [page format guide](Noir.UIBuilder/Docs/AI_GUIDE.md), then describe the screen or attach a mockup. Save its reply as a `.json` file and preview it.

## Documentation

- [Workflow and limitations](Noir.UIBuilder/Documentation~/Workflow.md)
- [Page format](Noir.UIBuilder/Docs/AI_GUIDE.md)
- [Changelog](Noir.UIBuilder/CHANGELOG.md)

## Before you start

Keep your project in version control. The tool creates prefabs, and deleting one removes that UI from every scene that uses it.

## License

[MIT](LICENSE)
