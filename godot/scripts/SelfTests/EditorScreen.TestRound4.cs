using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round4 dir`: the first playtest's points: solid dirt, nudging holds its piece, walls keep their thickness in
/// a scaled room, a floor on an edited wall, Ctrl+click behind the arrows, undo selects dirt and water again, hotbar slots
/// with their own material, the tutorial's hotbar, number fields that keep their place, NEEDS colours, autosaves and
/// earlier versions. Pictures go into `dir`.</summary>
public partial class EditorScreen
{
    async void TestRound4AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) => _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, double x, double y, float yaw = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero);
                o.Yaw = yaw; o.Position = new Vector3((float)x, (float)y, g0 + o.HalfHeightUu());
                _objects.Objects.Add(o); return o;
            }
            async Task Clear()
            {
                _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _objects.Rebuild(); _water.Bodies.Clear(); _water.Rebuild();
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();
            }

            // ---- dirt on dirt: one solid block, the higher top wins
            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 9, 100, Solid: true)); _dirt.Add(new DirtAreas.Area(5, 0, 14, 9, 50, Solid: true)); await Frames();
            Check("dirt: overlapping areas are one block, the higher one's top", Math.Abs(_dirt.SurfaceUu(7, 5) - g0 - 100) < 1 && Math.Abs(_dirt.SurfaceUu(12, 5) - g0 - 50) < 1, $"{_dirt.SurfaceUu(7, 5) - g0:0} and {_dirt.SurfaceUu(12, 5) - g0:0} cm");

            // ---- number fields of dirt: a change keeps the field (it was rebuilt under the mouse: one step, then nothing)
            Look(150, 150, g0 + 700, 0, -89); await Frames(4);
            OpenObjectSettings(); await Frames();
            var h = _propsDialog.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().First(x => x.IsVisibleInTree());
            _test.LeftHeld = true; double hv = h.Value;
            for (int i = 0; i < 5; i++) { h.Value += 0.1; await Frames(1); }
            bool alive = IsInstanceValid(h) && h.IsInsideTree(); _test.LeftHeld = null;
            Check("a number of dirt can be changed step after step", alive && _dirt.Areas.Any(r => Math.Abs(r.Raise - hv * 100 - 50) < 1), $"field alive {alive}; {string.Join(" ", _dirt.Areas.Select(r => r.Raise.ToString("0")))}");
            await Shot("dirt_settings"); _propsDialog.Hide();

            // ---- undo selects dirt and water again
            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 9, 100, Solid: true)); await Frames();
            var tp = new TerrainProxy { Kind = TerrainProxy.Kinds.Area, AreaValue = _dirt.Areas[0], PrefabId = "", Material = "" }; FitProxy(tp);
            _objects.SetSelection(new PlacedObject[] { tp }); await Frames();
            DeleteSelection(); await Frames(); int gone = _dirt.Areas.Count;
            UndoRedo(false); await Frames();
            Check("undo: deleted dirt is back and selected", gone == 0 && _dirt.Areas.Count == 1 && _objects.Selected.OfType<TerrainProxy>().Count() == 1, $"{gone} left, then {_dirt.Areas.Count}, {_objects.Selected.Count} selected");

            // ---- the way out belongs to the spot aimed at: a hole of one room is not shown for the ground outside, and comes back
            await Clear();
            foreach (var (dx, dy, l, yaw) in new[] { (0, 210, 480, 0), (-210, 0, 360, 90), (210, 0, 360, 90), (-142, -210, 195, 0), (142, -210, 195, 0) })
            { var ww = Put("wall", dx, 600 + dy, yaw); ww.Size = new Vector3(l, 60, 300); }
            _objects.Rebuild(); Look(0, 600, g0 + 1500, 90, -80); await Frames(4);
            SetTool(Tool.Water); _waterPool = true; bool syncWas = _test.PreviewSync; _test.PreviewSync = true;
            string GapAt(float x, float y) { _aimOverride = Screen(new Vector3(x, y, (float)g0)); InvalidateAim(); UpdateFillPreview(); return $"{_poolPreview?.Leaks} {_poolPreview?.Out?.GapM ?? -1:0.0}"; }
            string in1 = GapAt(0, 600), out1 = GapAt(0, 100), in2 = GapAt(50, 650);
            Check("pool: the gap is shown inside its room only", in1 == in2 && in1.StartsWith("True 0.") | in1.StartsWith("True 1.") && out1 == "True 0.0", $"{in1} | outside {out1} | {in2}");
            _test.PreviewSync = syncWas; _aimOverride = mid; SetTool(Tool.Select);

            // ---- 12: X / Y / Z + wheel stay on their piece when another comes into view
            await Clear();
            var front = Put("wall", 0, 600); var back = Put("wall", 0, 1000); _objects.Rebuild();
            Look(0, 0, front.Position.Z, 90, 0); await Frames(4);
            _objects.SetSelection(new[] { front }); SetTool(Tool.Move);
            void Z(bool down) { Input.ParseInputEvent(new InputEventKey { Keycode = Key.Z, PhysicalKeycode = Key.Z, KeyLabel = Key.Z, Pressed = down }); Input.FlushBufferedEvents(); }
            Z(true); float z1 = front.Position.Z, z2 = back.Position.Z;
            for (int i = 0; i < 80 && front.Position.Z + front.Size.Z / 2 > z1 - 50; i++) { OnWheel(-1); await Frames(1); }
            Check("nudge: the piece behind does not move when the first leaves the crosshair", front.Position.Z < z1 - 100 && Mathf.Abs(back.Position.Z - z2) < 0.01f, $"front {front.Position.Z - z1:0}, back {back.Position.Z - z2:0}");
            Z(false);

            // ---- a room scaled as one keeps its walls' thickness alike
            await Clear();
            var room = new[] { Put("wall", 0, 300), Put("wall", 0, -300), Put("wall", 300, 0, 90), Put("wall", -300, 0, 90) }; _objects.Rebuild();
            _objects.SetSelection(room); SetTool(Tool.Scale); await Frames();
            for (int i = 0; i < 4; i++) OnWheel(1);
            float Thin(PlacedObject o) => Mathf.Min(o.Size.X, o.Size.Y);
            Check("scale a room: all walls equally thick", room.Max(Thin) - room.Min(Thin) < 0.1f, string.Join(" ", room.Select(o => $"{o.Size.X:0.0}x{o.Size.Y:0.0}")));

            // ---- 4: a floor lies on an edited wall too (a wall 60.6 cm thick was over the limit)
            await Clear();
            var ew = Put("wall", 0, 600); var es = ew.Size; if (es.X < es.Y) es.X = 60.6f; else es.Y = 60.6f; ew.Size = es; _objects.Rebuild();
            Look(0, 100, ew.Position.Z + 400, 90, -45); await Frames(4);
            Hold(Prefabs.Get("floor")); _aimOverride = Screen(new Vector3(0, 600, ew.Position.Z + ew.Size.Z / 2)); InvalidateAim(); UpdateGhost();
            float under = _ghost == null ? -1 : Centre(_ghost).Z - _ghost.Size.Z / 2 - (ew.Position.Z + ew.Size.Z / 2);
            Check("floor on an edited wall: lies on its top, edge flush", _ghost != null && Mathf.Abs(under) < 1.5f && _snapEdge != null, $"{under:0.0} cm over the top");
            _aimOverride = mid; SetTool(Tool.Select);

            // ---- Ctrl+click in Move picks a piece behind the arrows
            await Clear();
            var p1 = Put("block", 0, 600); var p2 = Put("block", 0, 900); _objects.Rebuild();
            _objects.SetSelection(new[] { p1 }); SetTool(Tool.Move); Look(-400, 0, g0 + 500, 60, -30); await Frames(4);
            _aimOverride = Screen(Centre(p2)); InvalidateAim(); await Frames(2);
            HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, CtrlPressed = true, Position = _aimOverride.Value });
            HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, CtrlPressed = true, Position = _aimOverride.Value });
            Check("Move: Ctrl+click adds the piece", _objects.Selected.Count == 2 && !GizmoDragging, $"{_objects.Selected.Count} selected");
            _aimOverride = mid;

            // ---- the hotbar: a slot keeps the material it was given
            var ids = _hotbar.Ids.ToArray(); var mats = _hotbar.Mats.ToArray();
            SetPlaceMaterial("metal"); OpenMenu(); await Frames();
            var slots = _menu.FindChildren("*", "Control", true, false).OfType<MenuSlot>().OrderBy(x => x.Number).ToList();
            var tile = _menu.FindChildren("*", "PanelContainer", true, false).OfType<PrefabTile>().First(x => x.Prefab.Id == "wall");
            slots[2]._DropData(Vector2.Zero, new Godot.Collections.Dictionary { ["prefab"] = tile.Prefab.Id, ["slot"] = -1, ["mat"] = PrefabIcon.PlaceMaterial });
            SetPlaceMaterial("rock"); _menu.Refresh(); await Frames(); await Shot("hotbar_materials");
            CloseMenu();
            HoldSlot(2); string m2 = _template.Material; HoldSlot(0); string m0 = _template?.Material;
            Check("hotbar: the dropped wall stays metal, the others stay as they were", m2 == "metal" && _hotbar.Mats[2] == "metal" && _hotbar.Mats[0] == mats[0] && m0 != "rock" && m0 != "metal", $"slot 3 {m2}, slot 1 {m0}");
            var bar = _hotbar.GetGlobalRect().GetCenter().X; var mbar = (slots[0].GetGlobalRect().Position.X + slots[8].GetGlobalRect().End.X) / 2;
            Check("Tab: the hotbar sits in the middle", Math.Abs(bar - mbar) < 12, $"{mbar:0} and {bar:0}");
            SetPlaceMaterial(null); SetTool(Tool.Select);

            // ---- the tutorial brings its own hotbar and gives the player's back
            _hotbar.Ids[0] = "couch"; _hotbar.Refresh();
            StartOnboarding(0); await Frames(); bool std = _hotbar.Ids.SequenceEqual(DefaultHotbar) && _hotbar.Mats.All(string.IsNullOrEmpty);
            StopOnboarding(); await Frames();
            Check("tutorial: the standard hotbar while it runs, then your own", std && _hotbar.Ids[0] == "couch" && _hotbar.Mats[2] == "metal", $"{std}, {_hotbar.Ids[0]}");
            ids.CopyTo(_hotbar.Ids, 0); mats.CopyTo(_hotbar.Mats, 0); _hotbar.Refresh();

            // ---- autosave: a file of its own; versions; a save without changes makes no backup
            await Clear(); Put("block", 0, 0); _objects.Rebuild(); await SaveProject();
            Put("block", 300, 0); _objects.Rebuild(); _dirty = true; await SaveProject(autosave: true); await SaveProject(autosave: true);
            var disk = LevelProject.Load(_project.Folder); var vs = LevelProject.Versions(_project.Folder); int autos = vs.Count(v => v.Auto);
            Check("autosave: the saved level stays, one autosave with the new block", disk.Objects.Count == 1 && _dirty && autos == 1 && vs.First(v => v.Auto).Objects == 2, $"saved {disk.Objects.Count}, {autos} autosaves, dirty {_dirty}");
            Check("versions: the autosave can be loaded", LevelProject.Load(_project.Folder, vs.First(v => v.Auto).Path).Objects.Count == 2 && _project.NewerAutosave() != null);
            await SaveProject(); int n1 = LevelProject.Versions(_project.Folder).Count; await SaveProject(); await SaveProject();
            Check("saving again without a change makes no backup", LevelProject.Versions(_project.Folder).Count == n1, $"{n1} -> {LevelProject.Versions(_project.Folder).Count}");
            OpenVersions(); await Frames(); await Shot("versions"); bool page = PageOpen; _versions.QueueFree(); await Frames();
            Check("versions: the page opens and closes", page && !PageOpen);
        }
        catch (Exception e) { Check("no exception", false, e.ToString()); }
        GD.Print($"round4: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
