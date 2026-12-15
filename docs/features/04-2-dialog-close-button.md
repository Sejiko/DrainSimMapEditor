# 04-2 Dialog close button spacing

- **Source:** Fixes.md 4.2
- **Type:** fix (theme)
- **Priority:** low effort, do early

## Current behaviour
- Dialogs are Godot `Window`s (`AcceptDialog`, `ConfirmationDialog`); the X in the title bar is Godot's own
  close button. The E dialog relies on it as its only way out (`EditorScreen.ObjectSettings.cs:27`).
- `UiTheme` draws a custom frame that reaches **6 px past the window** on every side
  (`ExpandMarginLeft/Right/Bottom = 6`, `Ui/UiTheme.cs:73-91`) and sets `title_height` 36, but not the close
  button's offsets (`close_h_offset`, `close_v_offset`), so Godot's defaults put the X tight against the
  visible frame's right edge.
- The theme sets some of these twice and the later call wins: `embedded_border` for `Window`
  (`UiTheme.cs:85` in the loop, then `:167-168` with a different box) and `panel` for `AcceptDialog`
  (`:92`, then `:170`). Clean up so each is set once.

## Change
- Set `close_h_offset` and `close_v_offset` for `Window`, `AcceptDialog` and `ConfirmationDialog` so the X
  sits vertically centred in the 36 px title bar, with right padding equal to the content's left padding
  (18 px panel margin) measured from the *visible* frame (include the 6 px expand margin).
- Remove the duplicate theme settings; keep one source per style.

## Acceptance criteria
- In every dialog the X has the same visible gap to the frame's right edge as the title text has to the
  left edge, and is centred in the title bar.
- Check with pictures of: E dialog (`--object-settings`), confirm/info/prompt (`Ui/Widgets.cs:134-153`),
  Test in game, Saving failed, the tour dialog, level browser rename prompt; at 100 % and 125 % UI scale.
