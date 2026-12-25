using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Ready-made examples of the tutorial (tutorial test): a step that needs something to try it on finds it standing in front of the
/// player. An example stays for the steps that share it and is taken away after them; it is never saved nor exported
/// (PlacedObject.Example, dirt and water of ExampleGroup), and copies of its pieces are the player's own.
/// </summary>
public partial class EditorScreen
{
    const int ExampleGroup = 1_000_000;
    const float Column = 30;   // uu: a dirt column (V)
    string _example;          // the one that stands there: pieces, basin, pool, window, source, hills
    int? _groundBefore;       // the base world to go back to after the step about hilly ground

    bool IsExample(DirtAreas.Area a) => a.Group == ExampleGroup;
    bool IsExample(WaterLayer.Body b) => b.Group == ExampleGroup;
    bool ExampleStands => _objects.Objects.Any(o => o.Example) || _dirt.Areas.Any(IsExample) || _water.Bodies.Any(IsExample);

    /// <summary>The example a step asks for; null: none. The one that stands there stays when it is the same and still whole.</summary>
    void ShowExample(string kind)
    {
        if (kind == _example && kind != null && Whole(kind)) return;
        DropExample();
        if (kind == null || kind == "hills" && BaseWorlds.IsFlat(_project.BaseWorld)) return;   // (first the player picks a hilly ground)
        if (_moving) EndMove();
        if (kind == "hills" ? !HillExample() : !BuildExample(kind)) return;
        _example = kind;
        _objects.Rebuild(); _dirt.Rebuild(); _water.Rebuild(); ObjectsChanged();
        DrawOnbCard(false);
    }

    /// <summary>Nothing the step needs was deleted or undone.</summary>
    bool Whole(string kind)
    {
        int Of(string id) => _objects.Objects.Count(o => o.Example && !o.Hidden && o.PrefabId == id);
        return kind switch
        {
            "pieces" => Of("wall") >= 2 && Of("block") >= 1,
            "basin" => Of("wall") >= 4,
            "pool" => Of("wall") >= 4 && _dirt.Areas.Any(IsExample) && _water.Bodies.Any(IsExample),
            "hills" => _dirt.Areas.Any(IsExample),
            _ => ExampleStands,
        };
    }

    /// <summary>Takes the example away (also what an undo brought back of it).</summary>
    void DropExample()
    {
        _example = null;
        if (!ExampleStands) return;
        if (_moving) EndMove();
        if (PropsObjects().Any(o => o.Example)) _propsDialog.Hide();
        var stay = _objects.Selected.Where(o => o is TerrainProxy t ? !IsExample(t.AreaValue) && t.WaterBodies?.Any(IsExample) != true : !o.Example).ToList();
        _objects.Objects.RemoveAll(o => o.Example);
        _dirt.Areas.RemoveAll(IsExample); _water.Bodies.RemoveAll(IsExample);
        _objects.SetSelection(stay);
        _objects.Rebuild(); _dirt.Rebuild(); _water.Rebuild(); ObjectsChanged();
    }

    /// <summary>The step about hilly ground is over: the level gets its own ground back (its pieces kept their heights).</summary>
    void GroundBack()
    {
        if (_groundBefore is int b && b != _project.BaseWorld) { DropExample(); SetBaseWorld(b); ShowStatus($"Your level stands on {BaseWorlds.Get(b).Name} again."); }
        _groundBefore = null;
    }

    bool BuildExample(string kind)
    {
        if (FreeSpot(500) is not Vector2 at) return false;
        float g = (float)GroundAt(at.X, at.Y);
        PlacedObject Put(string id, float x, float y, float yaw = 0, Vector3? size = null, float up = 0)
        {
            var o = PlacedObject.Create(Prefabs.Get(id), default);
            o.Yaw = yaw; if (size is Vector3 s) o.Size = s; o.Example = true;
            o.Position = new Vector3(at.X + x, at.Y + y, g + up + o.HalfHeightUu());
            _objects.Objects.Add(o);
            return o;
        }
        void Basin(float high, bool front = true)
        {   // four walls in a square, its inside whole water cells
            var size = new Vector3(405, 60, high);
            Put("wall", 202.5f, 30, 90, size); Put("wall", -30, 202.5f, 0, size); Put("wall", -202.5f, -30, 90, size);
            if (front) Put("wall", 30, -202.5f, 0, size);
        }
        void Water(float deep)
        {
            int C(float v) => Mathf.FloorToInt(v / (float)WaterLayer.CellUu);
            _water.Bodies.Add(new(C(at.X - 172.5f + 1), C(at.Y - 172.5f + 1), C(at.X + 172.5f - 1), C(at.Y + 172.5f - 1), g + deep, Group: ExampleGroup));
        }
        float back = 850, above = 420;
        switch (kind)
        {
            case "pieces":
                Put("wall", 0, 7.5f); Put("wall", 172.5f, 240, 90);
                Put("block", -330, -120, size: new Vector3(105, 105, 100)); Put("block", 330, -180, size: new Vector3(105, 105, 100));
                break;
            case "basin": Basin(150); above = 550; break;
            case "pool":
                Basin(150); Water(110); above = 600; back = 650;
                int D(float v) => (int)Math.Floor(v / GameUnits.Voxel);
                _dirt.Areas.Add(new(D(at.X - 172), D(at.Y - 172), D(at.X + 172), D(at.Y + 172), 50, Group: ExampleGroup));
                break;
            case "window":   // a hole built by hand: a low wall, a post on each side, a piece across the top
                Basin(240, front: false); Water(125);
                Put("wall", 30, -202.5f, 0, new Vector3(405, 60, 90));
                Put("wall", -105, -202.5f, 0, new Vector3(135, 60, 90), 90); Put("wall", 165, -202.5f, 0, new Vector3(135, 60, 90), 90);
                Put("wall", 30, -202.5f, 0, new Vector3(405, 60, 60), 180);
                back = 700; above = 330;
                break;
            case "source":
                Put("wall", 0, 7.5f); Put("water_source", 0, -80, 270, up: 120); back = 750; above = 350;
                break;
        }
        LookAtExample(new Vector3(at.X, at.Y, g + 90), new Vector2(-0.25f, -1), back, above);
        return true;
    }

    /// <summary>A flat patch near where the player looks, with nothing on it and nothing between it and the spot to look from.</summary>
    Vector2? FreeSpot(float r)
    {
        var cam = CameraUu(); var f = -_camera.GlobalTransform.Basis.Z; var ahead = new Vector2(f.X, f.Z);
        var near = new Vector2(cam.X, cam.Y) + (ahead.Length() > 0.05f ? ahead.Normalized() * 1200 : Vector2.Zero);
        const float edge = 6200;
        near = near.Clamp(new Vector2(-edge, -edge + 1000), new Vector2(edge, edge));
        var taken = _objects.Objects.Select(o => (new Vector2(Centre(o).X, Centre(o).Y), new Vector2(o.Size.X, o.Size.Y).Length() / 2))
            .Concat(_dirt.Areas.Select(a => (new Vector2((a.X0 + a.X1 + 1) * Column / 2f, (a.Y0 + a.Y1 + 1) * Column / 2f), new Vector2(a.X1 - a.X0 + 1, a.Y1 - a.Y0 + 1).Length() * Column / 2f)))
            .Concat(_water.Bodies.Select(b => (new Vector2((b.X0 + b.X1 + 1) * 7.5f, (b.Y0 + b.Y1 + 1) * 7.5f), new Vector2(b.X1 - b.X0 + 1, b.Y1 - b.Y0 + 1).Length() * 7.5f))).ToList();
        bool Free(Vector2 p, float d) => taken.All(t => t.Item1.DistanceTo(p) > t.Item2 + d);
        float Snap(float v) => Mathf.Round(v / 15) * 15 + 7.5f;
        Vector2? best = null; float bestFar = float.MaxValue;
        for (float x = -edge; x <= edge; x += 300)
            for (float y = -edge + 1000; y <= edge; y += 300)
            {
                var p = new Vector2(Snap(x), Snap(y)); float far = p.DistanceTo(near);
                if (far >= bestFar || !Free(p, r) || !Free(p + new Vector2(-120, -500), 250) || !Free(p + new Vector2(-220, -850), 150)) continue;
                best = p; bestFar = far;
            }
        return best;
    }

    void LookAtExample(Vector3 at, Vector2 from, float back, float above)
    {
        if (_camera.Walking) _camera.SetWalking(false);
        var eye = new Vector3(at.X, at.Y, at.Z) + new Vector3(from.X, from.Y, 0).Normalized() * back + new Vector3(0, 0, above);
        eye.Z = Mathf.Max(eye.Z, (float)GroundAt(eye.X, eye.Y) + 200);
        var to = WorldCoords.FromUnreal(at.X, at.Y, at.Z) - WorldCoords.FromUnreal(eye.X, eye.Y, eye.Z);
        _camera.Set(WorldCoords.FromUnreal(eye.X, eye.Y, eye.Z), Mathf.Atan2(-to.X, -to.Z), Mathf.Asin(to.Normalized().Y));
    }

    /// <summary>Dirt that follows a bumpy piece of ground, near the middle of the map: 6 m wide, the ground under it 1 to 2.5 m uneven.</summary>
    bool HillExample()
    {
        const int half = 10; Vector2I best = default; double bestAt = double.MaxValue;
        for (int x = -180; x <= 180; x += 12)
            for (int y = -180; y <= 180; y += 12)
            {
                var h = new List<double>();
                for (int i = -half; i <= half; i += 5) for (int j = -half; j <= half; j += 5) h.Add(GroundAt((x + i) * Column, (y + j) * Column));
                double uneven = h.Max() - h.Min(); var mid = new Vector2(x, y) * Column;
                if (uneven is < 100 or > 250 || _objects.Objects.Any(o => new Vector2(Centre(o).X, Centre(o).Y).DistanceTo(mid) < 900)) continue;
                double far = Math.Abs(uneven - 180) * 3 + mid.Length() / 20;
                if (far < bestAt) { bestAt = far; best = new(x, y); }
            }
        if (bestAt == double.MaxValue) return false;
        _dirt.Areas.Add(new(best.X - half, best.Y - half, best.X + half, best.Y + half, 50, Group: ExampleGroup));
        // looked at along the slope's side: both its bumps and a level top show there
        double Slope(int dx, int dy) => Math.Abs(GroundAt((best.X + dx) * Column, (best.Y + dy) * Column) - GroundAt((best.X - dx) * Column, (best.Y - dy) * Column));
        var from = Slope(half, 0) > Slope(0, half) ? new Vector2(0.15f, -1) : new Vector2(-1, 0.15f);
        LookAtExample(new Vector3(best.X * Column, best.Y * Column, (float)GroundAt(best.X * Column, best.Y * Column) + 60), from, 900, 330);
        return true;
    }
}
