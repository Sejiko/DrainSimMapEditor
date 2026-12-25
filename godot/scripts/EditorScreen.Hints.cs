using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The short hint under the crosshair and the glow on what a tool would act on.</summary>
public partial class EditorScreen
{
    /// <summary>The size of what is selected: one piece's own, several pieces' together.</summary>
    string SizeText()
    {
        var sel = _objects.Selected.ToList();
        if (sel.Count == 0) return "";
        Vector3 s = sel[0].Size;
        if (sel.Count > 1)
            for (int k = 0; k < 3; k++)
            {
                var n = k == 0 ? new Vector3(1, 0, 0) : k == 1 ? new Vector3(0, 1, 0) : new Vector3(0, 0, 1);
                s[k] = sel.Max(o => Centre(o).Dot(n) + HalfExtentAlong(o, n)) - sel.Min(o => Centre(o).Dot(n) - HalfExtentAlong(o, n));
            }
        return $"{s.X / 100:0.00} × {s.Y / 100:0.00} m, {s.Z / 100:0.00} m high";
    }

    /// <summary>How far a carried piece is from where it was (a copy: from its original).</summary>
    string CarriedText()
    {
        if (_movePrimary == null || _moveStart == null || !_moveStart.TryGetValue(_movePrimary, out var from)) return "";
        var d = _movePrimary.Position - (_copyOf ?? from);
        float flat = new Vector2(d.X, d.Y).Length() / 100;
        return $"{flat:0.00} m{(Mathf.Abs(d.Z) > 1 ? $", {d.Z / 100:+0.00;-0.00} m up" : "")}";
    }

    /// <summary>A piece's turn in degrees, and its tilt when it has one (playtest 3).</summary>
    static string AngleText(PlacedObject o)
    {
        static string D(float a) => $"{Mathf.PosMod(Mathf.Round(a * 10) / 10, 360):0.#}°";
        string tilt = Mathf.Abs(Wrap(o.Pitch)) > 0.05f || Mathf.Abs(Wrap(o.Roll)) > 0.05f ? $"   ·   tilted {Wrap(o.Pitch):0.#}° / {Wrap(o.Roll):0.#}°" : "";
        return $"Turned {D(o.Yaw)}{tilt}";
    }

    /// <summary>Glow on the object a tool would act on, and a short hint under the crosshair.</summary>
    void UpdateHoverAndHint()
    {
        RefreshChips();   // follows the sweep (dirt: wheel = height)
        _crosshair.Warn = false;
        bool objectTool = _tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Delete or Tool.Duplicate;
        var aimed = objectTool && !_moving && !ToolMenusOpen ? PickObject(AimPoint()) : null;
        if (_tool == Tool.Delete && aimed != null && WaterBeforeObject(AimPoint())) aimed = null;   // the water in front goes first
        if (_noMidpoints) aimed = null;   // pictures: nothing lit up
        _objects.SetHover(aimed);
        GizmoToAimed(aimed);
        UpdateTerrainHover(objectTool && !_noMidpoints, aimed);
        string name = aimed?.Prefab?.Name;
        if (GizmoDragging || _goalDrag) return;
        if (_goalHot && GoalSelected != null) { _crosshair.Hint = ""; return; }   // (its label says it)
        if (_hotHandle >= 0 && GaugePiece is TerrainProxy) { _crosshair.Hint = ""; return; }
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle && Settings.KeyHints != AppSettings.KeyHintsOff)
        { _crosshair.Hint = ""; return; }   // the key list says what this handle does
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle && (_tool == Tool.Scale || _handles[_hotHandle].Axis < 3))
        {
            int a = _handles[_hotHandle].Axis;
            _crosshair.Hint = _tool switch
            {
                Tool.Move => $"This handle: move along {"XYZ"[a]}",
                Tool.Rotate => $"This ring: {RotateAxisNames[a]}",
                _ => a == 3 ? "This handle: all sides"
                    : Stretching ? $"This handle: stretch {ScaleAxisNames[a + 1]} (the other side stays)" : $"This handle: {ScaleAxisNames[a + 1]}",
            };
            return;
        }
        var swept = _tool == Tool.Water ? SweptWater(AimPoint()) : null;   // once per frame: hint and preview
        // PO round 2: the hint only carries live values (sizes, depths, what a snap does); the keys are in the list
        // beside the crosshair and the aimed object's name is on its tag
        _crosshair.Hint = _moving ? CarriedText()
            : _tool switch
            {
                Tool.Select when _selStart != null && SelectRect(AimPoint()) is var (smin, smax) =>
                    $"{smax.X - smin.X:0.0} × {smax.Z - smin.Z:0.0} m, {_selHeight:0.0} m high",
                Tool.Delete when name == null && AimedTerrain(AimPoint()).Kind is var tk and not Terrain.None => $"This {TerrainName(tk)}",
                Tool.Place when _template?.PrefabId == "ramp" && _zoopStart == null => $"Tilt {_template.Pitch:0}°",
                Tool.Place => JustTurned && _template != null ? AngleText(_ghost ?? _template) + (string.IsNullOrEmpty(_placeHint) ? "" : $"   ·   {_placeHint}") : _placeHint ?? "",
                Tool.Rotate when JustTurned && _turnOf?.SetEquals(_objects.Selected) == true => TurnedText,   // your turn, not the compass
                Tool.Scale when JustScaled && _objects.Selected.Count > 0 => SizeText(),
                Tool.DirtSphere => $"Brush {_sphereRadius * 0.6:0.0} m wide, {BallHigh / 100:0.0} m high",
                Tool.DirtBlob => $"Blob {_sphereRadius * 0.6:0.0} m wide, {BallHigh / 100:0.0} m high",
                Tool.Dirt or Tool.DirtColumn when _dragStart.HasValue && _sweptDirt is DirtAreas.Area sa =>
                    $"{(sa.X1 - sa.X0 + 1) * 0.3:0.0} × {(sa.Y1 - sa.Y0 + 1) * 0.3:0.0} m, {(_dirt.RaiseOf(sa) - _sweepUnder) / 100:0.0#} m high{(_sweepUnder > 5 ? " on the dirt here, level top" : "")}",
                Tool.DirtFill => DirtFillHint(),
                Tool.Water when swept is WaterLayer.Body wb =>
                    $"{(wb.X1 - wb.X0 + 1) * 0.15:0.0} × {(wb.Y1 - wb.Y0 + 1) * 0.15:0.0} m, {(wb.Level - _water.LowestGround(wb)) / 100:0.0} m deep",
                Tool.Water when _waterPool && PoolSaysOpen() => _poolPreview?.Out is { GapM: > 0 } gap ? $"Not closed: {(gap.Gaps.Count > 1 ? $"{gap.Gaps.Count} gaps" : $"a gap of {gap.GapM:0.0#} m")} (red)" : "No basin here: a Pool needs walls or higher ground all round",
                Tool.Water when _waterPool && _fillPreviewAt != null && _fillCells > 0 => _poolPreview?.Wanted != null
                    ? $"Pool {_fillCells * 0.0225:#,0.0} m², as deep as it holds: {_waterDepth / 100:0.0} m would run out"
                    : $"Pool {_fillCells * 0.0225:#,0.0} m², {_waterDepth / 100:0.0} m deep",
                Tool.Water when _waterPool && _previewJob != null => "Looking at the basin ...",
                Tool.Water when _waterPool && AimedWater(AimPoint()) is { Body.Pool: true } && SelectedPool != null => "",   // its gauge says how deep
                Tool.Water when _waterPool && AimedWater(AimPoint()) is { Body.Pool: true } aw =>   // its real depth, not the tool's (round 3, 32)
                    $"This pool: {PoolDepthOf(aw.Body) / 100:0.00} m deep",
                Tool.Water => _waterPool ? $"Pool, {_waterDepth / 100:0.0} m deep" : "",   // (box: the pole at the crosshair says it)
                _ => "",
            };
        if (_test.Hint != null) _crosshair.Hint = _test.Hint;
        _crosshair.Warn = !_moving && (_tool == Tool.DirtFill && DirtFillAt(AimPoint()) is { Leaks: true } || _tool == Tool.Water && _waterPool && PoolSaysOpen());
        if (swept is WaterLayer.Body wcur)
        {
            var psw = System.Diagnostics.Stopwatch.StartNew();
            _water.ShowPreview(wcur);
            Prof("sweep: box mesh", psw);
        }
        if (_tool == Tool.DirtSphere && !ToolMenusOpen && DirtSphereAt() is Vector3 sc)
            _dirt.ShowSpherePreview(new DirtAreas.Sphere(sc.X, sc.Y, sc.Z, _sphereRadius));
        else _dirt.ShowSpherePreview(null);
        if (_tool == Tool.DirtBlob && !ToolMenusOpen && BlobAt() is Vector3 bc)
            _dirt.ShowBlobPreview(new DirtAreas.Sphere(bc.X, bc.Y, bc.Z, _sphereRadius), _blobSurface);
        else _dirt.ShowBlobPreview(null);
    }

    /// <summary>Time per part of the frame, summed while a lag probe runs (`_profiling`).</summary>
    readonly Dictionary<string, double> _profMs = new();
    bool _profiling;
}
