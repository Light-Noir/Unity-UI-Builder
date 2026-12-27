# Noir UI Builder: page file format

A page is one JSON file for Unity uGUI. Follow these rules and the schema at the end.

## Output
- Give each page as a downloadable .json file.
- When changing a page, start from its current file, return the whole file, and never change existing "id" values. The tool updates the UI by id.
- Don't write "canvas" or "dependencies". The tool records those. Keep them if they are already in a file.

## Layout
- "designSize" is the reference resolution: [1920, 1080] for landscape, [1080, 1920] for portrait. +y is up.
- With a preset anchor, the pivot matches the anchor, so an element anchored "top" needs a negative y in "pos".
- "stretch" uses "margin": [left, right, top, bottom] instead of "pos" and "size". "padding" has the same order.
- An element has "image" or "text", never both. A button has "image" and "button": {}, plus a child holding the "text".
- Children of a "layout" element need a "size"; the layout positions them.
- Make pages work on 4:3, 16:9, 21:9 and notched phones (portrait: 9:16, 3:4 and notched). Anchor to edges or the center, keep buttons away from screen edges, and keep text contrast high.

## Theme
- Colors are theme role names such as "background" or "button.primary". "style" is a text style name.
- If project knowledge has theme notes, use those roles and styles.
- If there are no theme notes, or a page needs a new role or style, add a top-level "theme" block. Use semantic role names, readable color names ("Midnight Blue") and a theme name fitting the project:
  "theme": {"name": "Noir", "colors": {"background": {"name": "Ink", "hex": "#101014"}}, "textStyles": {"title": 96}}
- The tool only adds new entries from this block. It never changes existing colors.

## Scripts and assets
- Don't invent script names, field names, sprite paths or font paths.
- To wire a script the user names: "components": [{"type": "Namespace.Script", "set": {"playButton": "#playButton"}}]

## Example
{"version": 1, "designSize": [1920, 1080], "root": {"id": "pauseMenu", "name": "PauseMenu", "children": [
  {"id": "dim", "image": {"color": "background"}},
  {"id": "resumeButton", "rect": {"anchor": "center", "size": [440, 110]}, "image": {"color": "button.primary"}, "button": {}, "children": [
    {"id": "resumeLabel", "text": {"value": "Resume", "color": "text.button", "style": "button"}}]}]}}

## Images, text and layouts
- "image": "type" (Simple, Sliced, Tiled, Filled), "ppuMultiplier", "raycast". "text": "raycast". Turn raycast off on decoration.
- "layout": "type" vertical, horizontal or grid; "align" (MiddleCenter, UpperLeft...). Lines: "controlSize" and "expand" as [width, height]. Grid: "cellSize", "spacing" [x, y], "constraint" columns or rows, "count".

- Right-to-left text (Persian, Arabic): "rtl": true, with "value" as normally typed letters, never shaped glyphs. Needs RTLTMPro. "wrap": false keeps text on one line.

## Other components and references
Any component goes in "components". "set" uses Unity's serialized names. Values: "#id" for an element, an asset path (or "path::subAsset") for sprites, ScriptableObjects and prefabs, and lists of either.
- Fit content: {"type": "UnityEngine.UI.ContentSizeFitter", "set": {"m_VerticalFit": 2}} (2 = preferred size)
- Scroll view: {"type": "UnityEngine.UI.ScrollRect", "set": {"m_Content": "#content", "m_Viewport": "#viewport", "m_Horizontal": false}}; the viewport has {"type": "UnityEngine.UI.RectMask2D"}. Content uses anchor "custom", min [0,1], max [1,1], pivot [0.5,1].
- Input field: {"type": "TMPro.TMP_InputField", "set": {"m_TextViewport": "#textArea", "m_TextComponent": "#inputText", "m_Placeholder": "#placeholder", "m_TargetGraphic": "#inputBox"}}
- Your script: {"type": "MyGame.ShopView", "set": {"rowPrefab": "Assets/UI/Row.prefab", "avatars": "Assets/Data/Avatars.asset"}}
- Scene object: "@Parent/Child" (full hierarchy path). It is linked on Apply only if the field is empty and exactly one object matches. Use only paths the user gave you.
- Only use asset paths and script or field names the user gave you.

## Schema
```json
{
  "$schema": "http://json-schema.org/draft-07/schema#",
  "type": "object",
  "required": ["version", "root"],
  "additionalProperties": false,
  "properties": {
    "version": { "const": 1 },
    "designSize": { "$ref": "#/definitions/pair" },
    "prefab": { "type": "string", "pattern": "^Assets/.+\\.prefab$" },
    "canvas": { "type": "object" },
    "dependencies": { "type": "array" },
    "theme": {
      "type": "object", "additionalProperties": false,
      "properties": {
        "name": { "type": "string" },
        "colors": { "type": "object", "additionalProperties": { "type": "object", "required": ["hex"], "properties": { "name": { "type": "string" }, "hex": { "type": "string" } } } },
        "textStyles": { "type": "object", "additionalProperties": { "type": "number" } }
      }
    },
    "root": { "$ref": "#/definitions/element" }
  },
  "definitions": {
    "pair": { "type": "array", "items": { "type": "number" }, "minItems": 2, "maxItems": 2 },
    "sides": { "type": "array", "items": { "type": "number" }, "minItems": 4, "maxItems": 4 },
    "element": {
      "type": "object",
      "required": ["id"],
      "additionalProperties": false,
      "properties": {
        "id": { "type": "string", "minLength": 1 },
        "name": { "type": "string" },
        "active": { "type": "boolean" },
        "rect": {
          "type": "object", "additionalProperties": false,
          "properties": {
            "anchor": { "enum": ["topLeft", "top", "topRight", "left", "center", "right", "bottomLeft", "bottom", "bottomRight", "stretch", "custom"] },
            "pos": { "$ref": "#/definitions/pair" }, "size": { "$ref": "#/definitions/pair" },
            "margin": { "$ref": "#/definitions/sides" },
            "min": { "$ref": "#/definitions/pair" }, "max": { "$ref": "#/definitions/pair" }, "pivot": { "$ref": "#/definitions/pair" }
          }
        },
        "image": { "type": "object", "additionalProperties": false, "properties": { "color": { "type": "string" }, "sprite": { "type": "string" }, "type": { "enum": ["Simple", "Sliced", "Tiled", "Filled"] }, "ppuMultiplier": { "type": "number" }, "raycast": { "type": "boolean" } } },
        "text": {
          "type": "object", "additionalProperties": false,
          "properties": { "value": { "type": "string" }, "color": { "type": "string" }, "style": { "type": "string" }, "size": { "type": "number" }, "font": { "type": "string" }, "align": { "type": "string" }, "raycast": { "type": "boolean" }, "rtl": { "type": "boolean" }, "wrap": { "type": "boolean" } }
        },
        "button": { "type": "object", "additionalProperties": false },
        "layout": {
          "type": "object", "required": ["type"], "additionalProperties": false,
          "properties": { "type": { "enum": ["vertical", "horizontal", "grid"] }, "spacing": {}, "padding": { "$ref": "#/definitions/sides" }, "align": { "type": "string" },
            "controlSize": { "type": "array", "items": { "type": "boolean" } }, "expand": { "type": "array", "items": { "type": "boolean" } },
            "cellSize": { "$ref": "#/definitions/pair" }, "constraint": { "enum": ["columns", "rows"] }, "count": { "type": "integer" } }
        },
        "components": {
          "type": "array",
          "items": { "type": "object", "required": ["type"], "additionalProperties": false, "properties": { "type": { "type": "string" }, "set": { "type": "object" } } }
        },
        "children": { "type": "array", "items": { "$ref": "#/definitions/element" } }
      }
    }
  }
}
```
