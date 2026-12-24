using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round7 dir`: the fourth playtest's points: a held piece that jumps about, floors on a wall's or block's
/// levels, a misclick that loses the selection, the gauge's tab in front of its ruler.</summary>
public partial class EditorScreen
{
    async void TestRound7AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) { _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch)); InvalidateAim(); }
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, double x, double y, float yaw = 0, float up = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero);
                o.Yaw = yaw; o.Position = new Vector3((float)x, (float)y, g0 + up + o.HalfHeightUu());
                _objects.Objects.Add(o); return o;
            }
            async Task Clear()
            {
                _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _objects.Rebuild();
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();
            }

            // ---- 4a, 4b: a held piece follows the view without jumps (level 4 of the playtest: a slab on two walls, a block, a wall)
            foreach (var (what, name, eye, _, _, sweeps) in new (string, string, Vector3, float, float, (float Yaw, float Pitch)[])[]
            {
                ("lid", "slab off two walls, down", new(300, -500, 500), 90, -20, new[] { (90f, -75f) }),
                ("lid", "slab off two walls, up and down", new(300, -500, 500), 90, -20, new[] { (90f, 25f), (90f, -75f) }),
                ("lid", "slab off two walls, round", new(300, -500, 500), 90, -20, new[] { (200f, -20f), (200f, -45f), (60f, -45f) }),
                ("block", "block, up, down steeply", new(-750, -500, 180), 90, -10, new[] { (90f, 30f), (90f, -80f), (90f, -10f) }),
                ("block", "block, round past the walls", new(-750, -500, 180), 90, -10, new[] { (140f, -10f), (20f, -5f), (90f, 10f), (90f, -30f) }),
                ("wall", "wall, round", new(-900, -600, 250), 90, -8, new[] { (130f, -8f), (40f, -15f), (90f, 20f), (90f, -50f) }),
            })
            {
                await Clear();
                Put("wall", 300, 150); Put("wall", 300, 450); var lid = Put("floor", 300, 300, up: 300); var block = Put("block", -750, 217); var wall = Put("wall", -900, 600); _objects.Rebuild(); await Frames(2);
                var held = what == "lid" ? lid : what == "block" ? block : wall;
                SetTool(Tool.Move); _objects.SetSelection(new[] { held }); _test.LeftHeld = true;
                // aim at it first, whatever the start angles say
                var c0 = Centre(held); var d = c0 - (eye + new Vector3(0, 0, g0)); float yaw0 = Mathf.RadToDeg(Mathf.Atan2(d.Y, d.X)); float pitch0 = Mathf.RadToDeg(Mathf.Atan2(d.Z, new Vector2(d.X, d.Y).Length()));
                float yaw = yaw0, pitch = pitch0; Look(eye.X, eye.Y, g0 + eye.Z, yaw, pitch); await Frames(3);
                StartMove(mid); UpdateMove(); var last = Centre(held); int jumps = 0, over = 0; float hop = 0; var body = _objects.BodiesOf(_objects.Selected); object On() => SurfaceHitAt(mid, body) is var (h, hn) ? _objects.Objects.FirstOrDefault(t => t != held && ToBox(t, h).Dist < 2) is { } q ? (q, hn.Round()) : "ground" : "ground"; object lastOn = On(); Vector3 Spot() => SurfaceHitAt(mid, body)?.Point is Vector3 q ? q : last; var lastSpot = Spot(); float worst = 0; string log = "";
                foreach (var (ty, tp) in sweeps)
                {
                    float sy = yaw, sp = pitch; int n = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(ty - sy), Mathf.Abs(tp - sp)) / 0.5f);
                    for (int i = 1; i <= n; i++)
                    {
                        yaw = Mathf.Lerp(sy, ty, i / (float)n); pitch = Mathf.Lerp(sp, tp, i / (float)n);
                        Look(eye.X, eye.Y, g0 + eye.Z, yaw, pitch); if (i % 30 == 0) await Frames(1); UpdateMove();
                        var c = Centre(held); float step = c.DistanceTo(last); var now = On(); bool same = now.Equals(lastOn); lastOn = now; var spot = Spot(); float went = Mathf.Min(spot.DistanceTo(lastSpot), 100); lastSpot = spot;
                        if (!same) { if (step > 60) over++; hop = Mathf.Max(hop, step); last = c; continue; }   // the crosshair went on to another thing
                        if (step > 50 && WayBlocked(last - c0, c - c0)) { over++; hop = Mathf.Max(hop, step); last = c; continue; }   // past a piece in between, to the very spot aimed at
                        worst = Mathf.Max(worst, step);
                        if (step > 50 + went) { jumps++; if (jumps < 9) log += $"\n      yaw {yaw:0.0} pitch {pitch:0.0}: {step:0} cm to ({c.X:0}, {c.Y:0}, {c.Z - g0:0}), mode {_moveMode}"; }
                        last = c;
                    }
                }
                EndMove(); _test.LeftHeld = null;
                Check($"held: {name}: no jumps", worst < 150 && jumps < 6 && hop < 500 /* before: 134 jumps in all six, up to 635 cm */, $"{jumps} jumps, biggest step {worst:0} cm; {over} times onto another thing, at most {hop:0} cm{log}");
            }

            // ---- a floor in hand takes the levels of a wall or block, and a block's middle
            async Task<PlacedObject> GhostAt(Vector3 aim, Vector3 eye)
            {
                _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(aim)); InvalidateAim(); await Frames(2); _aimOverride = mid; UpdateGhost(); return _ghost;
            }
            foreach (float turn in new[] { 0f, 90f })
            {
                await Clear(); var w1 = Put("wall", 0, 600); var w2 = Put("wall", 0, 600, up: 300); var bl = Put("block", 900, 600); _objects.Rebuild(); await Frames();
                Hold(Prefabs.Get("floor"), null); SetTool(Tool.Place); _template.Yaw = turn; _followYaw = null; string lv = "";
                foreach (var (up, want) in new[] { (20f, 10f), (150f, 150f), (280f, 290f), (330f, 310f), (450f, 450f), (580f, 590f) })
                {
                    var gh = await GhostAt(new Vector3(30, 570, g0 + up), new Vector3(30, -300, g0 + 300));
                    if (gh == null) { lv += $" {up}: none;"; continue; }
                    var gc = Centre(gh); float gap = 570 - gc.Y - HalfExtentAlong(gh, new Vector3(0, 1, 0));
                    if (Mathf.Abs(gc.Z - g0 - want) > 2 || Mathf.Abs(gap) > 1) lv += $" aimed {up:0} up: at {gc.Z - g0:0} instead of {want:0}, gap {gap:0};";
                    if (up == 450f) await Shot($"floor_level{turn:0}");
                }
                Check($"a floor turned {turn:0} takes the bottom, middle and top of each wall of a tower", lv == "", lv);
                var bc = Centre(bl); var onTop = await GhostAt(bc + new Vector3(10, -8, bl.Size.Z / 2), new Vector3(900, -100, g0 + 500)); var t0 = onTop == null ? default : Centre(onTop);
                Check($"a floor turned {turn:0} lies on the middle of a block", onTop != null && new Vector2(t0.X - bc.X, t0.Y - bc.Y).Length() < 1 && Mathf.Abs(t0.Z - g0 - bl.Size.Z - 10) < 1, $"{t0 - bc}");
                await Shot($"floor_block{turn:0}");
                var sideOf = await GhostAt(bc + new Vector3(8, -bl.Size.Y / 2, 5), new Vector3(900, -100, g0 + 200)); t0 = sideOf == null ? default : Centre(sideOf);
                Check($"a floor turned {turn:0} at a block's side: in line with its middle", sideOf != null && Mathf.Abs(t0.X - bc.X) < 1 && Mathf.Abs(t0.Z - bc.Z) < 1, $"{t0 - bc}");
                // wide blocks 1 m high on each other: such a block counted as a floor itself and gave no levels (every aim: the ground)
                await Clear(); foreach (int i in new[] { 0, 1, 2 }) Put("block", -900, 600, up: 100 * i).Size = new Vector3(300, 300, 100); _objects.Rebuild(); await Frames(); lv = "";
                Hold(Prefabs.Get("floor"), null); SetTool(Tool.Place); _template.Yaw = turn; _followYaw = null;   // (Clear empties the hand)
                foreach (var (up, want) in new[] { (12f, 10f), (52f, 50f), (94f, 90f), (108f, 110f), (152f, 150f), (192f, 190f), (252f, 250f), (288f, 290f) })
                    if (await GhostAt(new Vector3(-890, 450, g0 + up), new Vector3(-890, -350, g0 + 200)) is not { } sg || Mathf.Abs(Centre(sg).Z - g0 - want) > 2) lv += $" aimed {up:0} up: at {(_ghost == null ? 0 : Centre(_ghost).Z - g0):0} instead of {want:0};";
                Check($"a floor turned {turn:0} takes the levels of a stack of wide blocks", lv == "", lv);
            }

            // ---- 5a: a misclick does not lose the selection
            {
                await Clear(); var a1 = Put("wall", 0, 600); var a2 = Put("wall", 0, 900); var other = Put("block", 700, 600); _objects.Rebuild(); await Frames(); var pair = new[] { a1, a2 };
                void Click(Vector3 aim, bool ctrl = false)
                {
                    _aimOverride = mid; _hotHandle = -1; _goalHot = false;
                    foreach (bool down in new[] { true, false }) { _test.LeftHeld = down; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = mid, CtrlPressed = ctrl }); }
                    _test.LeftHeld = null;
                }
                async Task Aim(Vector3 aim) { _camera.Set(G(new Vector3(200, -300, g0 + 500)), 0, 0); _camera.LookTowards(G(aim)); InvalidateAim(); await Frames(2); }
                bool Both() => _objects.Selected.Count == 2 && pair.All(_objects.Selected.Contains);
                string lost = "";
                foreach (var t in new[] { Tool.Move, Tool.Rotate, Tool.Scale })
                {
                    SetTool(t); _objects.SetSelection(pair); await Aim(new Vector3(400, 100, g0)); Click(default); if (!Both()) lost += $" {t}: on the ground;";
                    _objects.SetSelection(pair); if (t == Tool.Scale) { await Aim(Centre(a1)); Click(default, ctrl: true); if (!Both()) lost += $" {t}: Ctrl on a selected wall;"; }
                    _objects.SetSelection(pair); await Aim(Centre(other)); Click(default); if (_objects.Selected.Contains(a1)) lost += $" {t}: another piece is not picked;";
                    KeyZ(); if (!Both()) lost += $" {t}: Ctrl+Z does not bring it back;";
                }
                SetTool(Tool.Select); _objects.SetSelection(pair); await Aim(new Vector3(400, 100, g0)); Click(default); bool cleared = _objects.Selected.Count == 0; KeyZ();
                Check("a misclick keeps the selection, or Ctrl+Z brings it back", lost == "" && cleared && Both() && _objects.Objects.Count == 3, $"{lost} Select: cleared {cleared}, back {Both()}");
                void KeyZ() => _UnhandledInput(new InputEventKey { Keycode = Key.Z, PhysicalKeycode = Key.Y, CtrlPressed = true, Pressed = true });
            }

            // ---- playtest 5, 1b: carried to or placed at the middle of a wall's side, a block hangs there; elsewhere it stands
            foreach (float turn in new[] { 0f, 30f }) foreach (bool place in new[] { false, true })
            {
                await Clear(); var w = Put("wall", 0, 500, turn); var b = place ? null : Put("block", -400, 0, turn); if (b != null) b.Size = new Vector3(105, 105, 100); _objects.Rebuild(); await Frames(2);
                var wc = Centre(w); var (ax, ay, _) = w.UnrealAxes(); var n = ay.Y > 0 ? -ay : ay; float thick = w.Size.Y / 2; string miss = "";
                void See(Vector3 p) { _camera.Set(G(new Vector3(100, -400, g0 + 200)), 0, 0); _camera.LookTowards(G(p)); InvalidateAim(); }
                if (place) { Hold(Prefabs.Get("block")); await Frames(2); } else { SetTool(Tool.Move); _objects.SetSelection(new[] { b }); _test.LeftHeld = true; See(Centre(b)); await Frames(3); StartMove(mid, b); UpdateMove(); See(new Vector3(-200, -50, g0)); await Frames(3); }
                foreach (var (x, z) in new[] { (100f, 0f), (0, 0), (20, -20), (0, 90), (-100, 0), (0, -100), (-20, 20) })
                {
                    See(wc + n * thick + ax * x + new Vector3(0, 0, z)); await Frames(12); if (!place) for (int i = 0; i < 30; i++) UpdateMove();
                    var o = place ? _ghost : b; var d = Centre(o) - wc; bool stands = Mathf.Abs(o.Position.Z - o.HalfHeightUu() - g0) < 2; float level = z < -50 ? -100 : z > 50 ? 100 : 0;   // placed: the bottom, middle or top of the wall, wherever along it
                    bool middle = Mathf.Abs(x) < 30, right = place ? Mathf.Abs(d.Z - level) < 1 : middle && Mathf.Abs(z) < 30 ? Mathf.Abs(d.Z) < 1 : stands;
                    if (!right || middle && Mathf.Abs(d.Dot(ax)) > 1) miss += $" {x}/{z}: {d.Dot(ax):0}/{d.Z:0};";
                    if (x == 0 && z == 0) await Shot($"middle_{(place ? "place" : "move")}{turn:0}");
                }
                if (!place) { EndMove(); _test.LeftHeld = null; }
                Check($"a block {(place ? "placed" : "carried")} at a wall turned {turn:0}: {(place ? "takes the bottom, middle and top of its side" : "hangs at the middle of its side, stands elsewhere")}", miss == "", miss);
            }

            // ---- playtest 5, 1b: a block held in the air takes the middle of a wall's side, along it and half way up, and of its top
            foreach (float turn in new[] { 0f, 90f, 30f })
            {
                await Clear(); var w = Put("wall", 0, 500, turn); var b = Put("block", 0, -900, turn, 50); b.Size = new Vector3(105, 105, 100); _objects.Rebuild(); await Frames(2);
                var (ax, ay, _) = w.UnrealAxes(); bool longX = w.Size.X > w.Size.Y; var (m, n) = longX ? (ax, ay) : (ay, ax); float thick = Mathf.Min(w.Size.X, w.Size.Y) / 2;
                if (n.Y > 0) n = -n; var wc = Centre(w); string miss = ""; int taken = 0, free = 0;
                SetTool(Tool.Move); _objects.SetSelection(new[] { b }); _test.LeftHeld = true; Look(0, -1500, g0 + 200, 90, 0); await Frames(2); StartMove(mid, b); _moveFree = true;
                foreach (float along in new[] { -28f, 0, 25, 60 }) foreach (float up in new[] { -25f, 0, 28, 60 })
                {
                    var c = wc + n * (thick + 60) + m * along + new Vector3(0, 0, up); var at = Centre(b); b.Position = SnapMoved(c - b.TurnedOffset(), null) + b.TurnedOffset(); var d = Centre(b) - wc;
                    bool ma = Mathf.Abs(d.Dot(m)) < 1, mu = Mathf.Abs(d.Z) < 1; if (ma && mu) taken++; if (!ma && !mu) free++;
                    if (Mathf.Abs(d.Dot(n) - thick - 52.5f) > 1 || ma != (along != 60) || mu != (up != 60)) miss += $" {along}/{up}: {d.Dot(m):0}/{d.Z:0} off {d.Dot(n) - thick:0};";
                }
                Check($"a block held at a wall turned {turn:0}: its middle, both ways, only when close", miss == "" && taken == 9 && free == 1, $"{taken} in the middle, {free} free{miss}");
                b.Position = SnapMoved(wc + m * 25 + new Vector3(0, 0, w.Size.Z / 2 + 50 + 20), null); var td = Centre(b) - wc;
                Check($"... and the middle of its top", td.Length() < w.Size.Z / 2 + 51 && Mathf.Abs(td.Z - w.Size.Z / 2 - 50) < 1, $"{td}");
                EndMove(); _test.LeftHeld = null; _moveFree = false;
            }

            // ---- playtest 6: walls stop a dragged piece: with the wheel, held in the air, on one axis; over the top and through a door it goes on
            foreach (string way in new[] { "wheel", "air", "axis", "over", "door", "narrow door", "snap off", "stuck in it" })
            {
                await Clear(); bool door = way.EndsWith("door"); var w = Put(door ? "wall_door" : "wall", 0, 500); var b = Put("block", 0, way == "stuck in it" ? 470 : 0, 0, way == "air" ? 100 : 0);
                b.Size = way == "door" ? new Vector3(75, 75, 100) : new Vector3(way == "narrow door" ? 135 : 105, 105, 100); _objects.Rebuild(); await Frames(2);
                SetTool(Tool.Move); _objects.SetSelection(new[] { b }); _test.LeftHeld = true; Look(0, -600, g0 + (way == "air" ? 150 : 60), 90, 0); await Frames(2); StartMove(mid, b); _snap = way != "snap off";
                float deepest = 0; bool passed = false; bool At() { var d = Centre(b) - Centre(w); passed |= d.Y > 60; if (!door && Mathf.Abs(d.X) < 250 && Mathf.Abs(d.Z) < 199) deepest = Mathf.Max(deepest, 82.5f - Mathf.Abs(d.Y)); return true; }
                if (way == "axis") { var d0 = b.Position; for (int i = 1; i <= 100; i++) { float t = StopAlong(new Vector3(0, 1, 0), b.Position.Y - d0.Y, i * 10); b.Position = d0 + new Vector3(0, t, 0); At(); } }
                else if (way == "over") for (int i = 0; i <= 60; i++) { Look(0, -600, g0 + 60, 90, i * 0.75f); if (i == 0) for (int k = 0; k < 8; k++) HoldByWheel(1); UpdateMove(); At(); }
                else for (int i = 0; i < 14; i++) { HoldByWheel(1); for (int k = 0; k < 3; k++) UpdateMove(); At(); }
                bool through = way is "over" or "door" or "snap off" or "stuck in it"; float y = Centre(b).Y;
                Check($"dragged at a wall, {way}: {(through ? "gets past" : "stops")}", passed == through && (deepest < 2 || way is "snap off" or "stuck in it") && (through || y > 380), $"y {y:0}, z {Centre(b).Z - g0:0}, in the wall by {deepest:0} cm");
                _snap = true; EndMove(); _test.LeftHeld = null;
            }
            {   // round the wall's end and back with the view: never in the wall
                await Clear(); var w = Put("wall", 0, 500); var b = Put("block", 0, 200, 0, 60); _objects.Rebuild(); await Frames(2); SetTool(Tool.Move); _objects.SetSelection(new[] { b }); _test.LeftHeld = true;
                Look(0, -500, g0 + 200, 90, -5); await Frames(2); StartMove(mid, b); for (int k = 0; k < 6; k++) HoldByWheel(1); float deep = 0, jump = 0; var last = Centre(b); bool behind = false;
                for (int i = 0; i <= 160; i++) { float t = i <= 80 ? i / 80f : 2 - i / 80f; Look(0, -500, g0 + 200, 90 - 40 * t, -5); UpdateMove(); var d = Centre(b) - Centre(w); behind |= d.Y > 60; if (Mathf.Abs(d.X) < 255 && Mathf.Abs(d.Z) < 198) deep = Mathf.Max(deep, Mathf.Min(30 + b.Size.Y / 2 - Mathf.Abs(d.Y), 202.5f + b.Size.X / 2 - Mathf.Abs(d.X))); jump = Mathf.Max(jump, Centre(b).DistanceTo(last)); last = Centre(b); }
                Check("dragged round a wall's end and back: never in the wall", deep < 2 && behind, $"in it by {deep:0} cm, biggest step {jump:0} cm, got behind it: {behind}"); EndMove(); _test.LeftHeld = null;
            }

            // ---- playtest 6: a goal's centre has its ring, in any tool and away from the cursor
            await Clear(); { var g = Put("goal_area", 0, 600); g.Position = g.Position with { Z = g0 + 200 }; _objects.Rebuild(); Look(150, -400, g0 + 250, 90, -5); await Frames(6); await Shot("goal_ring"); var img = GetViewport().GetTexture().GetImage(); float k = img.GetWidth() / GetViewport().GetVisibleRect().Size.X; var c = Screen(Centre(g)) * k; int orange = 0; for (int a = 0; a < 36; a++) for (float r = 12; r <= 20; r += 0.5f) { var px = img.GetPixelv((Vector2I)(c + Vector2.FromAngle(a * Mathf.Tau / 36) * r * k)); if (px.R > 0.85f && px.G is > 0.35f and < 0.65f && px.B < 0.35f) { orange++; break; } } Check("a goal's centre has an orange ring", orange > 30, $"{orange} of 36 directions"); }

            // ---- the gauge's tab lies in front of its ruler
            await Clear();
            {
                _dirt.Add(new DirtAreas.Area(-5, 10, 5, 20, 250)); await Frames(); SetTool(Tool.Dirt); SelectDirt(_dirt.Areas[^1]); Look(0, -250, g0 + 450, 90, -25); _aimOverride = new Vector2(60, 500); await Frames(4);
                // at rest, hot and dragged, from the side and from steeply above (playtest 5: the ruler ran over it again)
                foreach (var (name, water) in new[] { ("dirt", false), ("water", true) })
                {
                    if (water) { await Clear(); _water.Bodies.Clear(); _water.Bodies.Add(new WaterLayer.Body(-10, 20, 9, 39, g0 + 250)); _water.Rebuild(); await Frames(); SetTool(Tool.Water); SelectPool(_water.Bodies[0]); }
                    foreach (float pitch in new[] { -25f, -48f, -70f }) foreach (int state in new[] { 0, 1, 2 })
                    {
                        float back = 500 * Mathf.Cos(Mathf.DegToRad(-pitch)), high = 500 * Mathf.Sin(Mathf.DegToRad(-pitch));
                        Look(90, 450 - back, g0 + 250 + high, 90, pitch);   // (the crosshair beside the tab)
                        _aimOverride = new Vector2(60, 500); await Frames(3);
                        var tp = GaugePiece; if (tp == null) { Check($"the {name}'s gauge shows", false); break; }
                        Vector2 Tab() => Screen(Uu(PieceTab(tp, TerrainHeight(tp))));
                        if (state > 0) { _aimOverride = Tab(); await Frames(3); }
                        if (state == 2) { _test.LeftHeld = true; StartPieceDrag(tp); await Frames(2); }
                        await Shot($"tab_{name}_{-pitch:0}_{state}"); var img = GetViewport().GetTexture().GetImage(); var spot = Tab() * img.GetWidth() / GetViewport().GetVisibleRect().Size.X; int yellow = 0, white = 0;
                        for (int y = -5; y <= 5; y++) for (int x = -9; x <= 9; x++) { var px = img.GetPixelv((Vector2I)(spot + new Vector2(x, y))); if (px.R > 0.6f && px.B < 0.65f * px.R || state == 0 && px.B > 0.9f && px.R < 0.65f) yellow++; else if (px.R > 0.75f && px.B > 0.75f) white++; }
                        Check($"the {name}'s tab is over its ruler, from {-pitch:0} deg, {(state == 0 ? "at rest" : state == 1 ? "aimed at" : "dragged")}", yellow > 80 && white < 25, $"{yellow} yellow, {white} white pixels at {spot}");
                        if (state == 2) { bool said = _crosshair.Hint.Contains(" m"); EndGizmoDrag(); _test.LeftHeld = null; Check("... and no second label at the crosshair", !said, _crosshair.Hint); }
                    }
                }
            }
        }
        catch (Exception e) { GD.Print($"FAIL exception {e}"); fails++; }
        GD.Print($"round7: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
