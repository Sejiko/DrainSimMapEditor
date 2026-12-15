# 04-1 Width / Depth / Height labels

- **Source:** Fixes.md 4.1 "E-Menu Dimension Labels"
- **Type:** fix (UI text and layout)
- **Priority:** low effort, do early

## Current behaviour
- E dialog "Size (m)" row: three fields labelled with single letters **x / y / z**
  (`Row3`, `EditorScreen.Tools.cs:1569` and `:1659`; label 12 px wide, full name only in the tooltip).
- The Scale tool calls the same axes "X (length)", "Y (width)", "Z (height)"
  (`ScaleAxisNames`, `EditorScreen.Handles.cs:27`): **Y is "width" there**, which conflicts with the new names.
- Zoop comments and hints use "length / width / height" (`EditorScreen.Handles.cs:782`).
- The Scale crosshair hint shows "1.00 x 0.61 x 3.00 m" without names.

## Change
One naming everywhere for an object's size along its own axes:

| axis | name | colour (gizmo) |
|---|---|---|
| X | **Width** | red |
| Y | **Depth** | green |
| Z | **Height** | blue |

- E dialog: the Size row shows "Width", "Depth", "Height" (small headers above the three fields, or labels
  about 50 px wide; the dialog's min width is 470 px, `EditorScreen.ObjectSettings.cs:25`). Keep dragging
  the label to change the value (`DragToChange`). Optional: tint the labels with the axis colours.
- Scale tool axis names: "all sides", "Width (X)", "Depth (Y)", "Height (Z)".
- Scale hint while dragging: "W 1.00 x D 0.61 x H 3.00 m".
- Zoop and any other "length" wording for X → "width".
- Position stays x / y / z (coordinates, not dimensions); Turn stays yaw / pitch / roll.
- Docs: `docs/ui-spec.md`, `docs/map-creation-test.md` where they name sizes.

## Acceptance criteria
- No size field or size hint uses x/y/z or "length" for an object dimension.
- The E dialog still fits at 1280 x 720 (`--object-settings --ui-shot`).
