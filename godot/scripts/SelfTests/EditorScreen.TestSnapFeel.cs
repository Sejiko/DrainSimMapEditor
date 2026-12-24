using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-snap-feel`: sweeps the crosshair over and around placed pieces with each building piece in hand and
/// counts what makes building annoying: a small gap left, a piece inside another, a piece in the ground, a ghost that
/// runs off behind the aimed piece, one that flickers between two spots. Prints a table; fails above the limits.</summary>
public partial class EditorScreen
{
    /// <summary>How far two turned boxes are apart (positive, uu) or stuck into each other (negative): the largest
    /// distance over their separating axes.</summary>
    static float BoxGap(PlacedObject a, PlacedObject b)
    {
        var (ax, ay, az) = a.UnrealAxes(); var (bx, by, bz) = b.UnrealAxes();
        var A = new[] { ax, ay, az }; var B = new[] { bx, by, bz };
        var d = b.Position + b.TurnedOffset() - a.Position - a.TurnedOffset();
        float best = float.MinValue;
        void Try(Vector3 n)
        {
            if (n.LengthSquared() < 1e-4f) return;
            n = n.Normalized();
            float r = 0;
            for (int i = 0; i < 3; i++) r += 0.5f * (Mathf.Abs(A[i].Dot(n)) * a.Size[i] + Mathf.Abs(B[i].Dot(n)) * b.Size[i]);
            best = Mathf.Max(best, Mathf.Abs(d.Dot(n)) - r);
        }
        foreach (var n in A) Try(n);
        foreach (var n in B) Try(n);
        foreach (var n in A) foreach (var m in B) Try(n.Cross(m));
        return best;
    }

    async void TestSnapFeelAndQuit()
    {
        int fails = 0;
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            await Frames(5);
            _water.Bodies.Clear(); _snap = true;
            float g0 = (float)GroundAt(0, 0);
            PlacedObject P(string id, float x, float y, float bottom, float yaw = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); o.Yaw = yaw;
                o.Position = new Vector3(x, y, g0 + bottom + o.HalfHeightUu());
                AlignToWaterGrid(o, size: true); return o;
            }
            var scenes = new (string Name, PlacedObject[] Objs)[]
            {
                ("wall", new[] { P("wall", 0, 0, 0) }),
                ("wall 30°", new[] { P("wall", 0, 0, 0, 30) }),
                ("floor", new[] { P("floor", 0, 0, 0) }),
                ("floor up 3 m", new[] { P("floor", 0, 0, 300) }),
                ("block", new[] { P("block", 0, 0, 0) }),
                ("L of walls", new[] { P("wall", 0, 0, 0), P("wall", 232.5f, 172.5f, 0, 90) }),
            };
            // `--part 1..3`: a third of the scenes (run_tests.sh runs the three side by side: 45,000 aimed spots took 12 s in a row)
            if (int.TryParse(App.Arg(OS.GetCmdlineUserArgs(), "--part"), out int part)) scenes = scenes.Skip((part - 1) * 2).Take(2).ToArray();
            var total = new Dictionary<string, int>(); int all = 0;
            double worstMs = 0, sumMs = 0; var clock = new System.Diagnostics.Stopwatch();
            GD.Print($"{"scene",-14}{"held",-9}{"n",6}{"gap",7}{"overlap",9}{"buried",8}{"ran off",9}{"flicker",9}   (% of the aimed spots)");
            var examples = new Dictionary<string, List<string>>();
            foreach (var (name, objs) in scenes)
            {
                _objects.Objects.Clear(); _objects.Objects.AddRange(objs); _objects.Rebuild(); await Frames();
                foreach (var id in new[] { "wall", "floor", "block", "ramp" })
                {
                    var c = new Dictionary<string, int> { ["gap"] = 0, ["overlap"] = 0, ["buried"] = 0, ["off"] = 0, ["flicker"] = 0 }; int n = 0;
                    foreach (float turn in new[] { 0f, 90f })
                        foreach (var (cx, cy, cz, yaw, pitch) in new[] { (0f, -800f, 320f, 90f, -18f), (-620f, -620f, 560f, 45f, -30f) })
                        {
                            _camera.Set(WorldCoords.FromUnreal(cx, cy, g0 + cz), WorldCoords.YawFromUnreal(yaw), Mathf.DegToRad(pitch));
                            Hold(Prefabs.Get(id)); _template.Yaw = turn; _followYaw = null;
                            await Frames(2);
                            // the pieces' rectangle on screen, grown by a tenth of the screen
                            var pts = objs.SelectMany(o => { var (x, y, z) = o.UnrealAxes(); var m = o.Position + o.TurnedOffset(); return from i in new[] { -.5f, .5f } from j in new[] { -.5f, .5f } from k in new[] { -.5f, .5f } select Screen(m + x * i * o.Size.X + y * j * o.Size.Y + z * k * o.Size.Z); }).ToArray();
                            var view = GetViewport().GetVisibleRect().Size; float grow = view.Y * 0.1f;
                            var lo = new Vector2(pts.Min(p => p.X) - grow, pts.Min(p => p.Y) - grow).Max(Vector2.Zero);
                            var hi = new Vector2(pts.Max(p => p.X) + grow, pts.Max(p => p.Y) + grow).Min(view);
                            const int W = 44, H = 11;
                            for (int r = 0; r < H; r++)
                            {
                                Vector3? p1 = null, p2 = null;
                                for (int q = 0; q < W; q++)
                                {
                                    var at = new Vector2(Mathf.Lerp(lo.X, hi.X, (q + .5f) / W), Mathf.Lerp(lo.Y, hi.Y, (r + .5f) / H));
                                    _aimOverride = at; InvalidateAim(); clock.Restart(); UpdateGhost(); double took = clock.Elapsed.TotalMilliseconds; sumMs += took; worstMs = Math.Max(worstMs, took);
                                    if (_ghost == null) { p1 = p2 = null; continue; }
                                    n++;
                                    void Bad(string what) { c[what]++; var l = examples.TryGetValue(what, out var e) ? e : examples[what] = new(); if (c[what] % 25 == 1) l.Add($"{name} / {id} {turn:0}° cam {cx:0},{cy:0} aim {at.X:0},{at.Y:0} -> {_ghost.Position.X:0},{_ghost.Position.Y:0},{_ghost.Position.Z - g0:0} yaw {_ghost.Yaw:0}"); }
                                    var pos = _ghost.Position;
                                    float bottom = pos.Z - _ghost.HalfHeightUu();
                                    if (bottom < g0 - (IsUpright(_ghost) ? 5 : _ghost.HalfHeightUu() + 1)) Bad("buried");   // (a ramp's foot may sink in: that is the way down)
                                    // a ramp's ends slope away from what they touch: measured across the ground
                                    float Gap(PlacedObject o) { if (IsUpright(_ghost)) return BoxGap(_ghost, o); var (x, y, _) = o.UnrealAxes(); var d = Centre(_ghost) - Centre(o); return Mathf.Max(Mathf.Abs(d.Dot(x)) - HalfExtentAlong(_ghost, x) - o.Size.X / 2, Mathf.Abs(d.Dot(y)) - HalfExtentAlong(_ghost, y) - o.Size.Y / 2); }
                                    float gap = objs.Min(Gap);
                                    if (gap < -1 && _ghost.Prefab.Id != "ramp") Bad("overlap");
                                    bool level = objs.Any(o => Gap(o) < 60 && Mathf.Min(pos.Z + _ghost.HalfHeightUu(), o.Position.Z + o.HalfHeightUu()) - Mathf.Max(bottom, o.Position.Z - o.HalfHeightUu()) > 5);
                                    if (gap > 1 && gap < 45 && level) Bad("gap");
                                    // aimed within 30 px of a piece, yet more than 6 m behind it
                                    if (gap > 600 && new[] { Vector2.Zero, Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down }.Any(v => IsPiece(PickObject(at + v * 30)))) Bad("off");
                                    if (p1 is Vector3 a && p2 is Vector3 b && b.DistanceTo(pos) < 20 && a.DistanceTo(pos) > 30) Bad("flicker");
                                    p2 = p1; p1 = pos;
                                }
                            }
                        }
                    string Pc(string k) => $"{100f * c[k] / Math.Max(1, n):0.0}";
                    GD.Print($"{name,-14}{id,-9}{n,6}{Pc("gap"),7}{Pc("overlap"),9}{Pc("buried"),8}{Pc("off"),9}{Pc("flicker"),9}");
                    foreach (var kv in c) total[kv.Key] = total.GetValueOrDefault(kv.Key) + kv.Value; all += n;
                }
            }
            GD.Print($"one ghost update: {sumMs / all:0.000} ms, the slowest {worstMs:0.0} ms");
            {   // held Alt: exactly where aimed; a turn of its own (the wheel) is kept beside a piece, touching or clear of it
                var w = P("wall", 0, 0, 0); _objects.Objects.Clear(); _objects.Objects.Add(w); _objects.Rebuild(); await Frames();
                _camera.Set(WorldCoords.FromUnreal(0, -800, g0 + 320), WorldCoords.YawFromUnreal(90), Mathf.DegToRad(-18)); await Frames(2);
                var spot = new Vector3(-7, -97, g0);
                PlacedObject At(float yaw, bool ctrl) { Hold(Prefabs.Get("wall")); _template.Yaw = yaw; _followYaw = null; _aimOverride = Screen(spot); InvalidateAim(); _test.FreeHeld = ctrl; UpdateGhost(); _test.FreeHeld = null; return _ghost; }
                var snapped = At(0, false); float touch = BoxGap(snapped, w);
                var free = At(0, true); float off = new Vector2(free.Position.X - spot.X, free.Position.Y - spot.Y).Length();
                bool okCtrl = Mathf.Abs(touch) < 0.5f && off < 1 && _snap; if (!okCtrl) fails++;
                GD.Print($"{(okCtrl ? "PASS" : "FAIL")} snap feel: Alt held places freely, let go it snaps (gap {touch:0.0}, off the aim {off:0.0})");
                spot = new Vector3(255, 0, g0);   // on the ground, half a metre past the wall's end: the row goes on, in line
                var next = At(0, false); bool okRow = Mathf.Abs(next.Position.Y - w.Position.Y) < 0.5f && Mathf.Abs(next.Position.X - w.Position.X - w.Size.X) < 0.5f; if (!okRow) fails++;
                GD.Print($"{(okRow ? "PASS" : "FAIL")} snap feel: aimed at the ground past a wall's end, the next wall goes on in line (at {next.Position.X:0},{next.Position.Y:0})");
                spot = new Vector3(-7, -97, g0);
                var own = At(20, false); bool okTurn = Mathf.Abs(own.Yaw - 20) < 0.1f && BoxGap(own, w) > -1; if (!okTurn) fails++;
                GD.Print($"{(okTurn ? "PASS" : "FAIL")} snap feel: a turn of 20° set by hand stays beside a wall, not inside it (yaw {own.Yaw:0}, gap {BoxGap(own, w):0.0})");
            }
            {   // found by the UX testers: the way down from a platform, the wall that closes a corner on a slab, a floor pulled away
                void Say(string what, bool good, string got) { if (!good) fails++; GD.Print($"{(good ? "PASS" : "FAIL")} snap feel: {what} ({got})"); }
                async Task<PlacedObject> Aim(string id, float turn, Vector3 from, float yaw, float pitch, Vector3 spot)
                {
                    _camera.Set(WorldCoords.FromUnreal(from.X, from.Y, g0 + from.Z), WorldCoords.YawFromUnreal(yaw), Mathf.DegToRad(pitch)); await Frames(2);
                    Hold(Prefabs.Get(id)); _template.Yaw = turn; _followYaw = null; _aimOverride = Screen(spot with { Z = g0 + spot.Z }); InvalidateAim(); UpdateGhost(); return _ghost;
                }
                async Task Only(params PlacedObject[] objs) { _objects.Objects.Clear(); _objects.Objects.AddRange(objs); _objects.Rebuild(); await Frames(); }
                foreach (float top in new[] { 100f, 200f })
                {
                    var plat = P("floor", 0, 0, top - 20); await Only(plat);
                    var ramp = await Aim("ramp", 90, new Vector3(0, -900, top + 300), 90, -25, new Vector3(0, -plat.Size.Y / 2 + 12, top));
                    var far = TopEdges(ramp).OrderBy(e => e.At.Y).First().At.Z - g0;   // the end away from the platform
                    Say($"a ramp from a {top / 100:0} m platform goes down", far < top - 50, $"its far end at {far / 100:0.00} m, yaw {ramp.Yaw:0}");
                }
                var slab = P("floor", 0, 0, 0); float h = slab.Size.X / 2;
                var back = P("wall", 0, slab.Position.Y + h - 30, 20); await Only(slab, back);
                var side = await Aim("wall", 90, new Vector3(-200, -900, 500), 80, -28, new Vector3(slab.Position.X + h - 15, -40, 20));
                Say("the wall that closes a corner stays on the slab", side.Position.X + HalfExtentAlong(side, Vector3.Right) < slab.Position.X + h + 1, $"its outer side {side.Position.X + HalfExtentAlong(side, Vector3.Right):0}, the slab's edge {slab.Position.X + h:0}");
                await Only();
                var first = await Aim("floor", 0, new Vector3(0, -500, 170), 90, -20, new Vector3(0, 0, 0));
                _test.LeftHeld = true; _test.ZoopNow = true; _zoopStart = first.Clone(); _zoopAxis = -1; _zoopCount = 0;
                bool up = false; int most = 0;
                foreach (float y in new[] { 100f, 300, 600, 1000, 1600 }) { _aimOverride = Screen(new Vector3(0, y, g0)); InvalidateAim(); UpdateGhost(); up |= _zoopAxis == 2; most = Math.Max(most, _zoopRow.Count); }
                Say("a floor pulled away from you lays a row on the ground, never a pile", !up && most >= 3, $"{most} pieces, upwards {up}");
                _zoopStart = null; _zoopRow = null; _test.LeftHeld = null; _test.ZoopNow = null; _objects.ShowGhost(null, true);
            }
            foreach (var (what, limit) in new[] { ("gap", 2f), ("overlap", 2f), ("buried", 0.1f), ("off", 0.5f), ("flicker", 0.5f) })
            {
                float pc = 100f * total[what] / all; bool ok = pc <= limit; if (!ok) fails++;
                GD.Print($"{(ok ? "PASS" : "FAIL")} snap feel: {what} {pc:0.00} % of {all} aimed spots (limit {limit} %)");
                if (examples.TryGetValue(what, out var ex)) foreach (var e in ex.Take(OS.GetCmdlineUserArgs().Contains("--verbose") ? 40 : 3)) GD.Print("    " + e);
            }
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); fails++; }
        GD.Print(fails == 0 ? "SNAP FEEL OK" : $"SNAP FEEL FAILED ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
