using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-fit dir`: every message, window, menu and tutorial card at several window and interface sizes: no text is cut
/// off, nothing runs off the screen, the parts of the screen do not cover each other.</summary>
public partial class EditorScreen
{
    /// <summary>What does not fit under a node: one line per finding.</summary>
    static List<string> Misfits(Node root, Rect2 view)
    {
        var bad = new List<string>();
        void Walk(Node n, Rect2 room, bool scrolls)
        {
            if (n is Window w)
            {   // a dialog: its own window in the big one
                if (!w.Visible) return;
                if (w is Popup or PopupMenu) return;
                var frame = new Rect2(w.Position, w.Size);
                if (!view.Grow(1).Encloses(frame)) bad.Add($"window \"{w.Title}\" {frame} is not inside {view.Size}");
                room = new Rect2(Vector2.Zero, w.Size); scrolls = false;
            }
            if (n is Control c)
            {
                if (!c.Visible) return;
                var r = c.GetGlobalRect();
                string text = c switch { Label l => l.Text, Button b => b.Text, RichTextLabel t => t.GetParsedText(), LineEdit e => e.PlaceholderText, _ => "" };
                string who = $"{c.GetType().Name} \"{(text.Length > 60 ? text[..60] + "..." : text).Replace("\n", " / ")}\"";
                if (text.Length > 0 && r.Size.X > 0)
                {
                    if (!scrolls && !room.Grow(1).Encloses(r)) bad.Add($"{who} {r} runs out of {room}");
                    if (c is Label lb)
                    {
                        var font = lb.GetThemeFont("font"); int fs = lb.GetThemeFontSize("font_size");
                        float wide = lb.Text.Split('\n').Max(x => font.GetStringSize(x, HorizontalAlignment.Left, -1, fs).X);
                        if (lb.AutowrapMode == TextServer.AutowrapMode.Off && wide > r.Size.X + 1.5f && (lb.TextOverrunBehavior == TextServer.OverrunBehavior.NoTrimming || lb.TooltipText.Length == 0))
                            bad.Add($"{who} is {wide:0} px wide in {r.Size.X:0}");
                        if (lb.GetVisibleLineCount() < lb.GetLineCount()) bad.Add($"{who} shows {lb.GetVisibleLineCount()} of {lb.GetLineCount()} lines");
                    }
                    if (c is Button bt && bt.GetCombinedMinimumSize() is var min && (min.X > r.Size.X + 1 || min.Y > r.Size.Y + 1)) bad.Add($"{who} needs {min}, has {r.Size}");
                }
                if (c is ScrollContainer sc)
                {   // one that does not scroll sideways grows with its content, past the window
                    if (!scrolls && !room.Grow(1).Encloses(r)) bad.Add($"scrolled part {r} of {sc.GetParent()?.GetType().Name} runs out of {room}");
                    if (sc.HorizontalScrollMode == ScrollContainer.ScrollMode.Disabled)
                        foreach (var k in sc.GetChildren().OfType<Control>().Where(k => k is not ScrollBar && k.Visible))
                            if (k.GetCombinedMinimumSize().X > sc.Size.X + 1) bad.Add($"scrolled part of {sc.GetParent()?.GetType().Name} is {k.GetCombinedMinimumSize().X:0} px wide in {sc.Size.X:0}");
                    scrolls = true;
                }
                else if (c.ClipContents) scrolls = true;
            }
            foreach (var k in n.GetChildren()) Walk(k, room, scrolls);
        }
        Walk(root, view, false);
        return bad;
    }

    async void TestFitAndQuit(string dir)
    {
        int fails = 0;
        System.IO.Directory.CreateDirectory(dir);
        // (from 3 on also drawn once more: the key list and the hints note their places while they draw)
        async Task Frames(int n = 2) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (n >= 3) for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
        async Task Shot(string name) { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        try
        {
            await Frames(5);
            _focusLost = false;
            var root = GetTree().Root; int hints0 = Settings.KeyHints;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            // `--part 1..3`: one window size (run_tests.sh runs the three side by side)
            int part = int.TryParse(App.Arg(OS.GetCmdlineUserArgs(), "--part"), out int pt) ? pt : 0;
            foreach (var (size, scale) in new[] { (new Vector2I(1100, 680), 1f), (new Vector2I(1280, 720), 1f), (new Vector2I(1920, 1080), 1f) }.Where((_, i) => part == 0 || i == part - 1))   // (150 % at 1920 x 1080 is laid out like 1280 x 720)
            {
                root.Size = size; root.ContentScaleFactor = scale; _app.ApplyScale(scale); await Frames(4);
                var view = GetViewport().GetVisibleRect(); string at = $"{root.Size.X}x{root.Size.Y} at {root.ContentScaleFactor * 100:0} %", tag = $"{size.X}_{scale * 100:0}";
                async Task Check(string what, Node part = null, string shot = null, params (string Name, Rect2 R)[] apart)
                {
                    await Frames(3);
                    var bad = Misfits(part ?? _ui, GetViewport().GetVisibleRect());
                    for (int i = 0; i < apart.Length; i++)
                    {
                        if (apart[i].R.HasArea() && !view.Grow(1).Encloses(apart[i].R)) bad.Add($"{apart[i].Name} {apart[i].R} runs out of {view.Size}");
                        for (int k = 0; k < i; k++) if (apart[i].R.HasArea() && apart[k].R.HasArea() && apart[i].R.Grow(-1).Intersects(apart[k].R.Grow(-1))) bad.Add($"{apart[k].Name} {apart[k].R} and {apart[i].Name} {apart[i].R} cover each other");
                    }
                    bool ok = bad.Count == 0;
                    if (!ok) fails++;
                    GD.Print($"{(ok ? "PASS" : "FAIL")} fits, {at}: {what}{string.Concat(bad.Distinct().Take(6).Select(b => "\n      " + b))}");
                    if (!ok || shot != null) await Shot($"{tag}_{shot ?? what.Replace(' ', '_').Replace('/', '_')}"[..Math.Min(60, $"{tag}_{shot ?? what}".Length)]);
                }
                (string, Rect2)[] Parts() => new[] { ("info panel", _topLeft.GetGlobalRect()), ("right column", _rightCol.GetGlobalRect()), ("hotbar", _hotbar.GetGlobalRect()), ("key list", _crosshair.ChipsRect),
                    ("hotbar hint", _crosshair.HotbarHintRect), ("strip", _paintStrip?.Visible == true ? _paintStrip.GetGlobalRect() : default) };

                // ---- the tutorial: every card, with the longest message and the key list beside it
                StartOnboarding(0);
                var cards = new List<string>();
                for (int i = 0; i < _onbSteps.Length; i++)
                {
                    GoToStep(i); await Frames(3);
                    var bad = Misfits(_rightCol, view); var r = _rightCol.GetGlobalRect();
                    if (r.End.Y > _hotbar.GetGlobalRect().Position.Y && r.Intersects(_hotbar.GetGlobalRect())) bad.Add("covers the hotbar");
                    if (r.Intersects(_crosshair.ChipsRect)) bad.Add("covers the key list");
                    if (r.Intersects(new Rect2(view.Size / 2 - new Vector2(25, 25), new Vector2(50, 50)))) bad.Add("covers the crosshair");
                    if (bad.Count > 0) cards.Add($"{i + 1} {_onbSteps[i].Title}: {string.Join("; ", bad.Take(3))}");
                }
                if (cards.Count > 0) { fails++; await Shot(tag + "_tutorial"); }
                GD.Print($"{(cards.Count == 0 ? "PASS" : "FAIL")} fits, {at}: the {_onbSteps.Length} tutorial cards{string.Concat(cards.Select(c => "\n      " + c))}");
                ShowOnbSteps(); await Check("tutorial steps list", shot: "steps"); foreach (var d in _ui.GetChildren().OfType<ConfirmationDialog>()) d.QueueFree(); StopOnboarding(); await Frames();

                // ---- the screen while editing: the longest messages, every tool, the full key list, the expert view
                ShowStatus("Nothing deleted: the selection (Large ventilation machine) is out of view or behind something, 123.4 m behind you, to the left. Look at it, or clear it with a right click.");
                foreach (int where in new[] { AppSettings.KeyHintsBottomLeft, AppSettings.KeyHintsBottomRight, AppSettings.KeyHintsTopLeft, AppSettings.KeyHintsTopRight })
                { Settings.KeyHints = where; SetTool(Tool.Select); RefreshChips(); _crosshair.QueueRedraw(); await Frames(3); await Check($"long message, key list {AppSettings.KeyHintNames[where].ToLower()}", _hud, null, Parts()); }
                Settings.KeyHints = hints0;
                foreach (var t in Enum.GetValues<Tool>())
                {
                    if (t == Tool.Place) Hold(Prefabs.Get("ramp")); else SetTool(t);
                    RefreshChips(); await Frames(3); await Check($"tool {t}", _hud, null, Parts());
                    _keymapHidden = false; _keymapFull = true; UpdateKeymap(); await Frames(3); await Check($"tool {t}, all keys", _hud, null, Parts());
                    _keymapHidden = true; _keymapFull = false; UpdateKeymap();
                }
                SetTool(Tool.Select); _expert = true; ApplyExpertView(); UpdateKeymap(); await Frames(3); await Check("expert view", _hud, "expert", Parts());
                // F2 on and off with the real key: the column is as wide as before (the key chip stayed 415 px wide)
                _expert = false; ApplyExpertView(); UpdateKeymap(); ShowStatus(""); SetTool(Tool.Move); SetTool(Tool.Select); RefitRightColumn(); await Frames(4);
                async Task F2() { foreach (bool down in new[] { true, false }) GetViewport().PushInput(new InputEventKey { Keycode = Key.F2, PhysicalKeycode = Key.F2, Pressed = down }); await Frames(6); }
                var col0 = _rightCol.GetGlobalRect(); await F2(); bool wasOn = _expert; var colOn = _rightCol.GetGlobalRect(); await F2(); var col1 = _rightCol.GetGlobalRect(); ShowStatus("");
                bool back = wasOn && !_expert && colOn.Size.X > col0.Size.X + 50 && col1.IsEqualApprox(col0); if (!back) fails++;
                GD.Print($"{(back ? "PASS" : "FAIL")} fits, {at}: the key chip is as wide as before after F2 on and off ({col0.Size} > {colOn.Size} > {col1.Size})");
                foreach (string hint in new[] { "No basin here: a Pool needs walls or higher ground all round", "Pool 1,234.5 m², as deep as it holds: 12.5 m would run out", "Not walled in: a click fills nothing here" })
                {
                    _test.Hint = hint; await Frames(3);
                    await Check($"hint \"{hint[..20]}\"", _hud, null, ("hint", _crosshair.HintRect), ("info panel", _topLeft.GetGlobalRect()), ("hotbar", _hotbar.GetGlobalRect()));
                }
                _test.Hint = null;

                // ---- labels in the view at the screen's edges: a scale's text, an object's name
                {
                    _dirt.SetState(new[] { new DirtAreas.Area(-8, -8, 8, 8, 150, false, false) }, Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); var bad = new List<string>(); int seen = 0;
                    var wall = PlacedObject.Create(Prefabs.Get("wall"), new Vector3(0, 600, g0 + 150)); _objects.Objects.Add(wall); _objects.Rebuild();
                    foreach (bool dirt in new[] { true, false })
                        for (int a = -9; a <= 9; a++)
                            for (int b = -4; b <= 4; b += 2)
                            {
                                if (dirt) { SelectDirt(_dirt.Areas[0]); SetTool(Tool.Select); } else _objects.SetSelection(new[] { wall });
                                _camera.Set(WorldCoords.FromUnreal(0, -900, g0 + 300), WorldCoords.YawFromUnreal(90 + a * 5), Mathf.DegToRad(b * 6)); InvalidateAim(); await Frames(1);
                                foreach (var t in (_poolTags ?? Array.Empty<PanelContainer>()).Where(t => t.Visible))
                                { seen++; if (!view.Grow(1).Encloses(t.GetGlobalRect())) bad.Add($"scale's label {t.GetGlobalRect()} at {a * 5} / {b * 6}"); }
                                foreach (var t in _midTags.Drawn) { seen++; if (t.End.X > view.Size.X + 1) bad.Add($"name tag {t} at {a * 5} / {b * 6}"); }
                            }
                    if (bad.Count > 0) fails++;
                    GD.Print($"{(bad.Count == 0 && seen > 20 ? "PASS" : "FAIL")} fits, {at}: labels in the view, {seen} seen, {bad.Count} cut off{string.Concat(bad.Take(5).Select(x => "\n      " + x))}");
                    _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Remove(wall); _objects.Rebuild(); _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); _camera.Set(new Vector3(0, 20, 30), 0, -0.3f);
                }

                // ---- the menus and windows over the level
                OpenMenu();
                foreach (var g in Prefabs.Groups) { _menu.ShowGroup(g); await Check($"Tab, {g}"); }
                await Shot(tag + "_tab"); CloseMenu();
                ToggleEscMenu(true); await Check("Esc menu", shot: "esc");
                ShowMenuWarning(ClosedText(12)); await Check("Esc menu with a warning", shot: "esc_warning"); ToggleEscMenu(false);
                OpenMapSettings(); await Check("map settings", shot: "map"); CloseMapSettings();
                OpenVersions(); await Check("earlier versions"); _versions.QueueFree(); await Frames();
                OpenSettingsPage();
                for (int p = 0; p < _settingsPage.PageCount; p++) { _settingsPage.OpenPage(p); await Frames(3); await Check($"settings: {_settingsPage.PageName(p)}", shot: $"settings{p}"); }
                _settingsPage.OpenPage(0); CloseSettingsPage(); await Frames();
                OpenFinish(); ShowFinishForm(); await Check("publish page", shot: "publish");
                for (int i = 0; i < 12; i++) { try { ShowTutorialPage(i); } catch (Exception) { break; } if (_finish == null) break; await Check($"publish help {i + 1}"); }
                CloseFinish(); await Frames();
                OpenPaks(); await Check("paks"); _paksPanel.QueueFree(); await Frames();

                // ---- E on one of every kind that has settings of its own
                foreach (var p in new[] { "wall", "goal_area", "water_source" }.Concat(Prefabs.Menu(true).Where(p => p.Kind == PrefabKind.Game && (p.Hint?.Length > 60 || p.TextKey != null || p.NotInGame != null || p.Settings != null)).Select(p => p.Id)).Distinct())
                {
                    var o = PlacedObject.Create(Prefabs.Get(p), new Vector3(0, 0, g0 + 500)); _objects.Objects.Add(o); _objects.Rebuild(); _objects.SetSelection(new[] { o });
                    _propsAdvanced = true; _propsOpening = true; UpdateProps(); _propsOpening = false; _propsDialog.Title = o.Prefab.Name + ": settings"; FitPropsDialog(); _propsDialog.PopupCentered();
                    await Check($"E on {p}", _propsDialog, p is "water_source" or "goal_area" ? "E_" + p : null); _propsDialog.Hide(); _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Remove(o); _objects.Rebuild();
                }
                _propsAdvanced = false;
                CheckNeedsForTest(() => { }); await Check("needs dialog", shot: "needs"); foreach (var d in _ui.GetChildren().OfType<AcceptDialog>().Where(d => d != _propsDialog)) d.QueueFree();
                SaveFailed("The file /home/someone/Documents/DrainSimMapEditor/projects/A level with a rather long name/level.json could not be written: No space left on device", () => { });
                await Check("save failed"); foreach (var d in _ui.GetChildren().OfType<AcceptDialog>().Where(d => d != _propsDialog)) d.QueueFree(); await Frames();

                // ---- the pages outside a level
                foreach (var (name, make) in new (string, Func<Control>)[] { ("start page", () => new StartScreen(_app)), ("first setup", () => new SetupScreen(_app, true)), ("level list", () => new BrowserScreen(_app)), ("new level", () => new CreateScreen(_app)) })
                {
                    var page = make(); page.Theme = UiTheme.Shared; _ui.AddChild(page); await Check(name, page, name.Replace(' ', '_')); page.QueueFree(); await Frames();
                }
                var imp = new ImportPanel(_app); _ui.AddChild(imp); imp.PopupCentered(); await Check("import", imp, "import"); imp.QueueFree(); await Frames();
            }
            Settings.KeyHints = hints0;
        }
        catch (Exception ex) { GD.PrintErr(ex.ToString()); GD.Print("FAIL fit test CRASHED"); }
        GD.Print(fails == 0 ? "ALL PASS" : $"{fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
