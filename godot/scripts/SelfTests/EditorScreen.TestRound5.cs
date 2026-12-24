using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round5 dir`: the second playtest's points: one level top for dirt on dirt, a scaled room keeps its walls'
/// thickness and closed corners, a moved wall snaps to another, a held piece stays in the hand, the missing pak in the E
/// window, folders / search / sorting of the levels, the dirt key, the preview scene, walls with a door or window.</summary>
public partial class EditorScreen
{
    async void TestRound5AndQuit(string dir)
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

            // ---- 1a: a new area over a block gets one level top, its height counted from the block
            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 9, 100, Solid: true)); await Frames();
            _dirt.Add(_dirt.OnTop(new DirtAreas.Area(5, 0, 14, 9, 0, Solid: true), 50, _dirt.Areas.Count)); await Frames();
            double on = _dirt.SurfaceUu(7, 5) - g0, beside = _dirt.SurfaceUu(12, 5) - g0;
            Check("dirt on dirt: one level top, 50 cm over the block, down to the ground beside it", Math.Abs(on - 150) < 2 && Math.Abs(beside - 150) < 2, $"{on:0} and {beside:0} cm");

            // ---- 5b: a closed room scaled as one: thickness stays, corners stay closed; also turned, and with Snap off
            foreach (var (turn, snap, steps) in new[] { (0f, true, 5), (0f, false, 5), (30f, true, 5), (0f, true, -4), (30f, false, -4) })
            {
                await Clear(); _snap = snap;
                PlacedObject W(double x, double y, float len, float yaw)
                {
                    var v = Turned(new Vector3((float)x, (float)y, 0), 0, turn);
                    var w = Put("wall", v.X, v.Y + 900, yaw + turn); w.Size = new Vector3(len, 60, 300); return w;
                }
                var room = new[] { W(0, 270, 600, 0), W(0, -270, 600, 0), W(270, 0, 480, 90), W(-270, 0, 480, 90) };
                _objects.Rebuild(); _objects.SetSelection(room); SetTool(Tool.Scale); await Frames();
                for (int i = 0; i < Math.Abs(steps); i++) { OnWheel(Math.Sign(steps)); await Frames(1); }
                // back into the room's own frame: outer and inner sides of the four walls
                var c = room.Aggregate(Vector3.Zero, (a, w) => a + w.Position) / 4;
                Vector3 L(int i) => Turned(room[i].Position - c, 0, -turn);
                float gapA = L(0).Y - room[0].Size.Y / 2 - room[2].Size.X / 2, gapB = room[0].Size.X / 2 - (L(2).X + room[2].Size.Y / 2);
                Check($"room scaled ({turn:0} degrees, snap {(snap ? "on" : "off")}, {steps} steps): walls 60 cm thick, corners closed",
                      room.All(w => Mathf.Abs(w.Size.Y - 60) < 0.1f) && Mathf.Abs(gapA) < 1 && Mathf.Abs(gapB) < 1 && Mathf.Abs(room[0].Size.X - 600) > 30,
                      $"{room[0].Size.X:0.0} long, thick {string.Join(" ", room.Select(w => w.Size.Y.ToString("0.0")))}, gaps {gapA:0.0} {gapB:0.0}");
                if (turn == 30 && steps > 0) { Look(-900, -300, g0 + 1100, 50, -35); await Frames(2); await Shot("room_scaled"); }
            }
            _snap = true;

            // ---- 10: a moved wall lines up with another one's end; G / Alt leaves it free
            async Task<PlacedObject> Drag(double toX, double toY, bool snap)
            {
                await Clear(); _snap = snap;
                Put("wall", 0, 607.5f); var b = Put("wall", 900, 300); _objects.Rebuild();
                Look(450, -500, g0 + 1100, 90, -45); await Frames(4);
                SetTool(Tool.Move); _objects.SetSelection(new[] { b });
                _test.LeftHeld = true; _aimOverride = Screen(b.Position); InvalidateAim(); StartMove(_aimOverride.Value); UpdateMove();
                for (int i = 1; i <= 20; i++)
                { float t = i / 20f; _aimOverride = Screen(new Vector3(Mathf.Lerp(900, (float)toX, t), Mathf.Lerp(300, (float)toY, t), g0)); InvalidateAim(); await Frames(1); UpdateMove(); }
                if (snap) await Shot("move_snaps");
                EndMove(); _test.LeftHeld = null; _aimOverride = mid; await Frames();
                return b;
            }
            var m1 = await Drag(424, 630, true);
            Check("a moved wall lines up with another wall's end", Mathf.Abs(m1.Position.X - 405) < 0.6f && Mathf.Abs(m1.Position.Y - 607.5f) < 0.6f, $"at {m1.Position.X:0.0}, {m1.Position.Y:0.0} (405, 607.5)");
            var m2 = await Drag(424, 630, false);
            Check("Snap off: the moved wall stays where it was put", Mathf.Abs(m2.Position.X - 405) > 5 || Mathf.Abs(m2.Position.Y - 607.5f) > 5, $"at {m2.Position.X:0.0}, {m2.Position.Y:0.0}");
            _snap = true;

            // ---- 4c: held in the air, looking down at the far ground does not drop it
            await Clear();
            var hb = Put("block", 0, 600); hb.Position = hb.Position with { Z = g0 + 900 }; _objects.Rebuild();
            Look(0, 0, g0 + 900, 90, 0); await Frames(4);
            SetTool(Tool.Move); _objects.SetSelection(new[] { hb }); _test.LeftHeld = true;
            StartMove(mid); UpdateMove(); float maxStep = 0, last = hb.Position.Z;
            for (int i = 1; i <= 25; i++) { Look(0, 0, g0 + 900, 90, -i); InvalidateAim(); await Frames(1); UpdateMove(); maxStep = Mathf.Max(maxStep, last - hb.Position.Z); last = hb.Position.Z; }
            float highNow = hb.Position.Z - hb.HalfHeightUu() - g0;
            Check("a held piece sinks with the crosshair, it does not drop", highNow > 300 && maxStep < 60, $"{highNow:0} cm up at 25 degrees down, biggest step {maxStep:0} cm");
            EndMove(); _test.LeftHeld = null;

            // ---- 6a: the E window of a model whose pak is missing
            await Clear();
            var lost = PlacedObject.Create(Prefabs.Get("block"), new Vector3(0, 600, g0 + 50)); lost.PrefabId = Paks.PakLibrary.IdPrefix + "NoSuchPak:Meshes/SM_Thing"; _objects.Objects.Add(lost); _objects.Rebuild();
            _objects.SetSelection(new[] { lost }); OpenObjectSettings(); await Frames();
            var find = _propsDialog.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.Text.StartsWith("Find the pak") && b.IsVisibleInTree());
            await Shot("missing_pak");
            find?.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            Check("missing pak: the E window opens the pak list", find != null && IsInstanceValid(_paksPanel) && _paksPanel.IsInsideTree() && !_propsDialog.Visible);
            if (IsInstanceValid(_paksPanel)) _paksPanel.QueueFree(); await Frames();

            // ---- 2a: a depth over the walls fills to the rim, a door still shows its gap, open ground has no basin
            await Clear();
            void Room(double cx, bool gap)
            {
                foreach (var (dx, dy, l, yaw) in new[] { (0, 210, 480, 0), (-210, 0, 360, 90), (210, 0, 360, 90) }) Put("wall", cx + dx, 600 + dy, yaw).Size = new Vector3(l, 60, 300);
                if (!gap) Put("wall", cx, 390).Size = new Vector3(480, 60, 300);
                else { Put("wall", cx - 142.5, 390).Size = new Vector3(195, 60, 300); Put("wall", cx + 142.5, 390).Size = new Vector3(195, 60, 300); }
            }
            Room(0, false); Room(900, true); _objects.Rebuild(); Look(450, 550, g0 + 2000, 90, -88); await Frames(4);
            SetTool(Tool.Water); _waterPool = true; _waterDepth = 850; _test.PreviewSync = true;
            string At(float x, float y) { _aimOverride = Screen(new Vector3(x, y, g0)); InvalidateAim(); UpdateFillPreview(); UpdateFillPreview(); var r = _poolPreview; return r == null ? "none" : r.Leaks ? r.Out is { GapM: > 0 } w ? $"gap {w.GapM:0.0}" : "open" : $"{(r.Level - g0) / 100:0.0} m, {r.Cells} cells"; }
            string closed = At(0, 600), doorway = At(900, 600), free = At(450, 100), back2 = At(0, 600); await Shot("pool_rim");
            FillWater(WaterLayer.CellAt(WorldCoords.FromUnreal(0, 600, g0)));
            Check("pool 8.5 m deep: to the rim of a closed room, the door's gap, none on open ground", closed.StartsWith("3.0 m") && doorway.StartsWith("gap") && free == "open" && back2 == closed
                  && _water.Bodies.Count > 0 && Math.Abs(_water.Bodies[0].Level - g0 - 300) < 3, $"{closed} | {doorway} | {free} | {back2}; placed {(_water.Bodies.Count > 0 ? _water.Bodies[0].Level - g0 : -1):0} cm");
            _test.PreviewSync = false; _waterDepth = 50; _aimOverride = mid;

            // ---- 6: the dirt key takes the type used last
            await Clear();
            int six = Array.IndexOf(_hotbar.Ids, "dirt");
            SetTool(Tool.DirtSphere); SetTool(Tool.Select); HoldSlot(six); var again = _tool;
            SetTool(Tool.Dirt); SetTool(Tool.Select); HoldSlot(six);
            Check("the dirt key: the type used last", again == Tool.DirtSphere && _tool == Tool.Dirt && _hotbar.Active == six, $"{again}, then {_tool}");

            // ---- W: walls with a door or window
            await Clear();
            var plain = Put("wall", 0, 607.5f); var door = Put("wall_door", 405, 607.5f); var win = Put("wall_window", 810, 607.5f); _objects.Rebuild();
            Look(405, -250, g0 + 260, 90, -8); await Frames(4); await Shot("door_window");
            bool Through(float x, float z)
            {   // from the front through the wall at this spot
                var from = WorldCoords.FromUnreal(x, 300, g0 + z); var to = WorldCoords.FromUnreal(x, 900, g0 + z);
                using var q = PhysicsRayQueryParameters3D.Create(from, to, ObjectLayer.PickLayer);
                return GetWorld3D().DirectSpaceState.IntersectRay(q).Count == 0;
            }
            Check("door: open to 2.10 m, solid above and beside", Through(405, 20) && Through(405, 200) && !Through(405, 230) && !Through(300, 100));
            Check("window: open from 90 cm to 2.75 m, high enough to swim through", Through(810, 100) && Through(810, 270) && !Through(810, 60) && !Through(810, 282) && !Through(700, 150) && Through(780, 150) && Through(840, 150) && !Through(766, 150) && !Through(860, 150));
            int Blocked(float x, float z) => WaterBlockedRays(new Vector2I(Mathf.FloorToInt(x / (float)WaterLayer.CellUu), Mathf.FloorToInt(607.5f / (float)WaterLayer.CellUu)), g0 + z);
            Check("water: through the door, held by the sill, held by the wall", Blocked(405, 50) == 0 && Blocked(810, 50) > 0 && Blocked(810, 120) == 0 && Blocked(300, 50) > 0, $"{Blocked(405, 50)} {Blocked(810, 50)} {Blocked(810, 120)} {Blocked(300, 50)}");
            door.Size = door.Size with { X = 900 }; var parts = Slabs.Of("wall_door", door.Size);
            Check("door: keeps its width in a longer wall, sides on the water grid", Mathf.Abs(parts[2].Size.X - 105) < 15.1f && Mathf.Abs(parts[0].Size.X % 15) < 0.01f && Mathf.Abs(parts[0].Size.X + parts[1].Size.X + parts[2].Size.X - 900) < 0.01f, string.Join(" ", parts.Select(p => p.Size.X)));
            door.Size = door.Size with { X = 405 };
            var ex = new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water };
            Check("export: both walls go out as plain walls", ex.Objects.Count == 1 + 3 + 4 && ex.Objects.All(o => o.PrefabId == "wall") && ex.Objects.Count(o => !o.BlocksWater) == 2 && _objects.Objects.Count == 3, $"{ex.Objects.Count} pieces");
            Hold(Prefabs.Get("wall_door")); Look(100, 0, g0 + 500, 90, -30); await Frames(4);
            _aimOverride = Screen(new Vector3(-195, 607, g0 + 300)); InvalidateAim(); UpdateGhost();
            _ghost.Yaw = 0; _template.Yaw = 0; _followYaw = null; InvalidateAim(); UpdateGhost();
            Check("a held door wall continues a wall's row", _ghost != null && Mathf.Abs(_ghost.Position.X + 405) < 1 && Mathf.Abs(_ghost.Position.Y - 607.5f) < 1, _ghost == null ? "no ghost" : $"at {_ghost.Position.X:0.0}, {_ghost.Position.Y:0.0}");
            _aimOverride = mid; SetTool(Tool.Select);

            // ---- T: 15 degree steps
            var tb = Put("block", 0, 0); _objects.Rebuild(); Hold(Prefabs.Get("wall")); _followYaw = null; float y0 = _template.Yaw = 0;
            for (int i = 0; i < 6; i++) OnWheel(1);
            Check("six wheel steps are a quarter turn", Mathf.Abs(Mathf.Abs(Mathf.Wrap(_template.Yaw - y0, -180, 180)) - 90) < 0.01f, $"{_template.Yaw:0.0}");
            SetTool(Tool.Select);

            // ---- B: the preview is a scene of its own and does not count as an export
            string scenes = System.IO.Path.Combine(dir, "scenes"); System.IO.Directory.CreateDirectory(scenes);
            string own = Settings.ScenesDirOverride; Settings.ScenesDirOverride = scenes;
            try
            {
                Put("water_source", 0, -400); _objects.Rebuild(); await SaveProject();
                ExportPreview(); for (int i = 0; i < 600 && (_busy || !System.IO.File.Exists(System.IO.Path.Combine(scenes, PreviewScene + ".json"))); i++) await Frames(1);
                await Frames(5);
                Check("preview: its own scene, the level is not marked as exported", PreviewScene == SceneName + "_preview" && System.IO.File.Exists(System.IO.Path.Combine(scenes, PreviewScene + ".json"))
                      && !System.IO.File.Exists(System.IO.Path.Combine(scenes, SceneName + ".json")) && _project.LastExported == null && _project.WroteScene(scenes, PreviewScene), $"{PreviewScene}; {_status.Text.Split('\n')[0]}");
            }
            finally { Settings.ScenesDirOverride = own; }

            // ---- 58: the level list: search, sorting, folders
            string root = System.IO.Path.Combine(dir, $"levels{System.Environment.ProcessId}"); string wasDir = Settings.ProjectsDirRunOverride; int wasSort = Settings.LevelSort;
            Settings.ProjectsDirRunOverride = root; Settings.LevelSort = 0;
            try
            {
                foreach (var t in new[] { "Harbour 10", "Harbour 2", "Farm" }) { LevelProject.Create(root, t, "", 0).Save(0); await Task.Delay(30); }
                var list = new BrowserScreen(_app); _ui.AddChild(list); await Frames();
                string Titles() => string.Join(", ", list.ShownTitles());
                string edited = Titles();
                var sort = list.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().First(); var search = list.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().First();
                sort.Selected = 1; sort.EmitSignal(OptionButton.SignalName.ItemSelected, 1); string byName = Titles();
                Check("levels: last edited first, or by name with 2 before 10", edited == "Farm, Harbour 2, Harbour 10" && byName == "Farm, Harbour 2, Harbour 10" && Settings.LevelSort == 1, $"{edited} | {byName}");
                search.Text = "HARB 10"; search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text); string found = Titles();
                search.Text = "nothing"; search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text); string none = Titles();
                search.Text = ""; search.EmitSignal(LineEdit.SignalName.TextChanged, "");
                Check("levels: search finds words in any order and case", found == "Harbour 10" && none == "", $"'{found}' '{none}'");
                var h2 = LevelProject.List(root).First(p => p.Title == "Harbour 2"); var edit0 = h2.Modified; h2.MoveToListFolder("Sea"); list.QueueFree();
                list = new BrowserScreen(_app); _ui.AddChild(list); await Frames();
                var chips = list.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.HasMeta("folder")).ToList();
                chips.Last().EmitSignal(BaseButton.SignalName.Pressed); string sea = Titles(); await Shot("level_list");
                chips.First().EmitSignal(BaseButton.SignalName.Pressed); string all = Titles();
                var back = LevelProject.Load(h2.Folder); back.Save(0);
                Check("levels: a folder shows its levels, stays through a save, keeps the edited date", chips.Count == 2 && sea == "Harbour 2" && all.Split(", ").Length == 3 && back.ListFolder == "Sea" && back.Modified >= edit0 && LevelProject.List(root).First(p => p.Title == "Harbour 2").ListFolder == "Sea", $"{chips.Count} chips, '{sea}', '{all}'");
                list.QueueFree(); await Frames();
            }
            finally { Settings.ProjectsDirRunOverride = wasDir; Settings.LevelSort = wasSort; }
        }
        catch (Exception e) { Check("no exception", false, e.ToString()); }
        GD.Print($"round5: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
