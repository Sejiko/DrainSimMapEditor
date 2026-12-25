using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round12 dir`: what ten testers found (docs/ux-round-7.md), one check per fix.</summary>
public partial class EditorScreen
{
    async void TestRound12AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        try
        {
            await Frames(5);
            _focusLost = false; _snap = false; _test.PreviewSync = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, float x, float y, float z, Vector3 size)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); o.Size = size;
                o.Position = new(x, y, g0 + z + o.HalfHeightUu()); _objects.Objects.Add(o); return o;
            }
            async Task Clear() { _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _dirt.Clear(); _water.Bodies.Clear(); _water.Rebuild(); _objects.Rebuild(); SetTool(Tool.Select); await Frames(); }
            async Task See(Vector3 eye, Vector3 at) { Look(eye, at); await Frames(); }

            // ---- building: side walls on a floor whose back wall stands, a pipe through a wall, a row and the wheel
            var floor = Put("floor", 0, 0, 0, new(405, 405, 20)); Put("wall", 0, 172.5f, 20, new(405, 60, 300)); _objects.Rebuild(); _snap = true;
            Hold(Prefabs.Get("wall")); _template.Yaw = 90; _followYaw = null;
            await See(new(0, -700, g0 + 900), new(-180, -30, g0 + 20)); UpdateGhost();
            Check("a side wall stands on the floor's edge beside the back wall", _ghost != null && Math.Abs(_ghost.Position.X + 172.5f) < 8 && Math.Abs(_ghost.Position.Z - _ghost.HalfHeightUu() - g0 - 20) < 1, $"{_ghost?.Position}");
            await Clear(); Put("wall", 0, 0, 0, new(405, 60, 300)); _objects.Rebuild(); await Frames(); Hold(Prefabs.Get("wall_pipe"));
            await See(new(0, -800, g0 + 200), new(0, -30, g0 + 150)); UpdateGhost();
            Check("a wall pipe goes through the wall", _ghost != null && Math.Abs(_ghost.UnrealAxes().X.Y) > 0.99f && _placeHint == "Through the wall", $"yaw {_ghost?.Yaw}, {_placeHint}");
            await Clear(); Hold(Prefabs.Get("wall")); await See(new(0, -1400, g0 + 800), new(0, 0, g0)); UpdateGhost(); _test.LeftHeld = true; _test.ZoopNow = true; StartZoop(); float turn = _template.Yaw; OnWheel(1);
            Check("the wheel leaves a row alone", _zoopStart != null && _template.Yaw == turn && !ToolChips().Any(c => c.Item2 == "turn"));
            ToggleEscMenu(true); UpdateGhost(); _test.LeftHeld = false; UpdateGhost(); ToggleEscMenu(false); _test.ZoopNow = null;
            Check("Esc in the middle of a row places nothing", _zoopStart == null && _objects.Objects.Count == 0, $"{_objects.Objects.Count} pieces");

            // ---- moving: no step for a grab that moved nothing, and the button's release behind a menu drops the piece
            await Clear(); var w = Put("wall", 0, 0, 0, new(405, 60, 300)); _objects.Rebuild(); await See(new(0, -900, g0 + 400), Centre(w)); SetTool(Tool.Move);
            Remember(); int steps = _undo.Count; UndoRedo(false); int redo = _redo.Count; w = _objects.Objects[0];
            StartMove(mid); EndMove();
            Check("a grab that moved nothing leaves no undo step and keeps redo", _undo.Count == steps - 1 && _redo.Count == redo && redo > 0, $"{_undo.Count} / {steps - 1}, redo {_redo.Count} / {redo}");
            _test.LeftHeld = true; StartMove(mid); _test.LeftHeld = false; UpdateMove(); Check("the piece drops when the button is up", !_moving); _test.LeftHeld = null;

            // ---- pools: the overflow after a wall was lowered or went
            await Clear(); SetTool(Tool.Select); var south = Put("wall", 0, -330, 0, new(720, 60, 300)); Put("wall", 0, 330, 0, new(720, 60, 300)); Put("wall", -330, 0, 0, new(60, 600, 300)); Put("wall", 330, 0, 0, new(60, 600, 300)); _objects.Rebuild(); await Frames();
            var fill = WaterFill.PoolToRim(Blockers, _water.Ground, new Vector2I(0, 0), g0, g0 + 250, PoolCap); _water.Bodies.AddRange(fill.Rects.Select(b => b with { Pool = true, Group = 1 })); _water.Rebuild(); await Frames();
            string Rim() { SelectPool(_water.Bodies[0]); return InfoOf(SelectedPool).RimText; }
            string whole = Rim(); south.Size = south.Size with { Z = 150 }; south.Position = south.Position with { Z = g0 + 75 }; _objects.ShapeChanged(); _objects.Rebuild(); string low = Rim();
            _objects.Objects.Remove(south); _objects.ShapeChanged(); _objects.Rebuild(); string gone = Rim();
            Check("pool: it says where it overflows now", whole.EndsWith("3.00 m") && low.EndsWith("1.50 m") && gone.StartsWith("not closed"), $"{whole} | {low} | {gone}");

            // ---- dirt: a click from far away, a sweep over the red border
            await Clear(); SetTool(Tool.Dirt);
            DirtAreas.Area Sweep(Vector3 eye, Vector3 from, Vector3 to)
            {
                void Mouse(bool down) => TakeInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = mid }, null);
                Look(eye, from); Mouse(true); Look(eye, to); Mouse(false); var a = _dirt.Areas[^1]; _dirt.Clear(); SetTool(Tool.Dirt); return a;
            }
            var click = Sweep(new(-4000, -4000, g0 + 3500), new(300, 300, g0), new(300, 300, g0));
            Check("dirt: one click from 70 m away is one column", click.X0 == click.X1 && click.Y0 == click.Y1 && Math.Abs(click.Raise - _dirt.RaiseUu) < 1, $"{click}");
            var edge = Sweep(new(6600, 0, g0 + 800), new(7000, -300, g0), new(8000, 300, g0));
            Check("dirt: past the red border it stops there, as high as before", edge.X1 >= 250 && edge.X0 is > 225 and < 240 && Math.Abs(edge.Raise - _dirt.RaiseUu) < 1, $"{edge}");

            // ---- the walker's own colliders: a slope over the stairs' steps, their box only for aiming (no walking here)
            await Clear(); var stairs = Put("stairs", 0, 0, 0, new(300, 290, 200)); stairs.Position -= stairs.TurnedOffset() with { Z = 0 }; _objects.Rebuild(); await Frames();
            float Top(float x, uint layer)
            {
                using var q = PhysicsRayQueryParameters3D.Create(G(new Vector3(x, 0, g0 + 400)), G(new Vector3(x, 0, g0 - 50)), layer);
                var hit = GetWorld3D().DirectSpaceState.IntersectRay(q); return hit.Count == 0 ? -1 : hit["position"].AsVector3().Y * 100 - g0;
            }
            Check("stairs: walked up from their low end", Math.Abs(Top(-75, ObjectLayer.WalkLayer) - 50) < 3 && Math.Abs(Top(75, ObjectLayer.WalkLayer) - 150) < 3 && Math.Abs(Top(-75, ObjectLayer.PickLayer) - 200) < 3, $"{Top(-75, ObjectLayer.WalkLayer):0}, {Top(75, ObjectLayer.WalkLayer):0}, box {Top(-75, ObjectLayer.PickLayer):0}");

            // ---- undo takes a base world back; the window's mixed button; unlocking keeps the window
            int world = _project.BaseWorld; int pieces = _objects.Objects.Count; SetBaseWorld(2); await Frames(); UndoRedo(false); await Frames();
            Check("undo: the base world comes back, no piece goes", _project.BaseWorld == world && _objects.Objects.Count == pieces, $"world {_project.BaseWorld}, {_objects.Objects.Count} pieces");
            await Clear(); var a1 = Put("wall", -500, 0, 0, new(405, 60, 300)); var a2 = Put("wall", 500, 0, 0, new(405, 90, 300)); _objects.Rebuild(); await Frames(); _objects.SetSelection(new[] { a1, a2 }); UpdateProps(); _propsDialog.PopupCentered(); await Frames();
            bool before = _mixed.Any(m => m.Button.Visible); a2.Size = a1.Size; SyncPropsNumbers(); bool after = _mixed.Any(m => m.Button.Visible);
            Check("E: \"mixed\" goes when the values are the same", before && !after, $"{before} {after}");
            a1.Locked = true; _objects.SetSelection(Array.Empty<PlacedObject>()); _propsTarget = new() { a1 }; UpdateProps(); UnlockShown(new() { a1 }); await Frames();
            Check("E: unlocking keeps the window open", _propsDialog.Visible && !a1.Locked && _objects.Selected.Contains(a1)); _propsDialog.Hide();

            // ---- the tutorial's hotbar after a slot was changed on its card
            var (ids, mats) = (_hotbar.Ids.ToArray(), _hotbar.Mats.ToArray()); StartOnboarding(14); _hotbar.Ids[5] = "pillar"; GoToStep(15); bool std = _hotbar.Ids.SequenceEqual(DefaultHotbar); StopOnboarding();
            Check("tutorial: later cards have the standard slots again", std, string.Join(" ", _hotbar.Ids)); ids.CopyTo(_hotbar.Ids, 0); mats.CopyTo(_hotbar.Mats, 0); _hotbar.Refresh();

            // ---- texts with a changed key
            string had = Settings.KeyChanges; var keys = Keys.Parse("");
            foreach (var (act, key) in new[] { (Act.ShowHidden, Key.F10), (Act.Expert, Key.F6) }) Keys.Set(keys, act, Keys.Of(act).Default with { Code = key });
            Keys.Use(Keys.Write(keys)); _objects.SetSelection(new[] { a1 }); UpdateProps();
            string note = _props.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text).FirstOrDefault(t => t.StartsWith("Hide:")), mark = Keys.Say("Box markers (F2)"); Keys.Use(had);
            Check("texts name the changed keys", note != null && !note.Contains("Alt+H shows") && note.Contains("F10") && mark.Contains("F6"), $"{note} | {mark}");

            // ---- an earlier version keeps today's name and folder; an own scene comes back with its window and pool
            string levels = System.IO.Path.Combine(dir, "versions"); if (System.IO.Directory.Exists(levels)) System.IO.Directory.Delete(levels, true);
            var p = LevelProject.Create(levels, "Old name", "", 0); p.Save(5); p.Objects.Add(PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero)); p.Save(5);
            p.Rename("New name"); p.MoveToListFolder("Keep"); var old = LevelProject.Load(p.Folder, LevelProject.Versions(p.Folder).Last(v => !v.Current).Path);
            Check("an earlier version keeps the name and the folder of now", old.Title == "New name" && old.ListFolder == "Keep" && old.Objects.Count == 0, $"{old.Title}, {old.ListFolder}, {old.Objects.Count}");
            await Clear(); var win = Put("wall_window", 0, 0, 0, new(405, 60, 300)); win.Yaw = 90; win.Locked = true; var pool = new WaterLayer.Body(5, -10, 20, 10, g0 + 90, true, 3);
            var back = LevelProject.Temporary(0); back.Objects.AddRange(Slabs.Plain(_objects.Objects).Select(o => { o.PrefabId = "block"; o.Locked = false; return o; })); int parts = back.Objects.Count;
            back.Water.Add(new(5, -10, 20, 0, g0 + 90, Group: 1)); back.Water.Add(new(5, 1, 20, 10, g0 + 90, Group: 1)); back.Water.Add(new(40, -10, 50, 10, g0 + 90, Group: 1));
            back.TakeEditorNotes(_project.EditorNotes(_objects.Objects, new[] { pool }));
            Check("import of an own scene: the window wall is one piece again, the pool a pool", parts == 4 && back.Objects.Count == 1 && back.Objects[0].PrefabId == "wall_window" && back.Objects[0].Locked && back.Water.Count(b => b.Pool) == 2 && !back.Water[2].Pool, $"{parts} -> {back.Objects.Count}, pools {back.Water.Count(b => b.Pool)}");
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"round12: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
