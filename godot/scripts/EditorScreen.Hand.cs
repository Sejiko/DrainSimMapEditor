using System;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>What is in hand: the prefab, its material and its turn.</summary>
public partial class EditorScreen
{
    /// <summary>The material for new building pieces (Tab › Build; the Paint tool has its own, round 3, 39).</summary>
    void SetPlaceMaterial(string id)
    {
        _placeMaterial = id;
        PrefabIcon.PlaceMaterial = id;
        if (_template?.Prefab?.Kind == PrefabKind.Mesh) _template.Material = id ?? PlacedObject.Create(_template.Prefab, Vector3.Zero).Material;
        _hotbar.Refresh();
        _toolIcon?.QueueRedraw();
    }

    /// <summary>A hotbar slot in hand, in the slot's own material.</summary>
    void HoldSlot(int slot)
    {
        if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is not Prefab p) return;
        if (p.Id == "dirt" && !_hotbar.Ids.Any(i => i != "dirt" && i != null && Prefabs.Get(i)?.IsDirt == true))
        {   // the bar's only dirt slot: the type used last (playtest 2, 6)
            SetTool(_lastDirt);
            _hotbar.Active = slot; _hotbar.Refresh();
            return;
        }
        Hold(p);
        if (_template?.Prefab?.Kind == PrefabKind.Mesh && _tool == Tool.Place)
        {
            _template.Material = _hotbar.Mats[slot] is { Length: > 0 } m ? m : PlacedObject.Create(p, Vector3.Zero).Material;
            if (_toolIcon != null) { _toolIcon.Mat = _hotbar.Mats[slot] ?? ""; _toolIcon.QueueRedraw(); }
        }
        _hotbar.Active = slot; _hotbar.Refresh();
    }

    void Hold(Prefab p, PlacedObject like = null)
    {
        if (_toolIcon != null) _toolIcon.Mat = null;
        if (p.Kind == PrefabKind.WaterFill)
        {
            SetTool(Tool.Water);
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        if (p.IsDirt)
        {
            SetTool(p.Kind switch { PrefabKind.DirtSphere => Tool.DirtSphere, PrefabKind.DirtColumn => Tool.DirtColumn, _ => Tool.Dirt });
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        _template = like?.Clone() ?? PlacedObject.Create(p, Vector3.Zero);
        if (like == null && _placeMaterial != null && p.Kind == PrefabKind.Mesh) _template.Material = _placeMaterial;
        _followYaw = null; _wheelTurned = false;
        if (like == null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }   // 3.1: follows the view until turned
        _tool = Tool.Place;
        SetTool(Tool.Place);   // the selection holds (PO: "make selection hold when switching tools")
        _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id);
        _hotbar.Refresh();
    }

    /// <summary>
    /// 3.1: a freshly picked piece keeps its broad side (its length, Unreal X) across the view, in 90° steps. While
    /// `_followYaw` equals the template's yaw the piece follows the camera; any other change of the yaw (the wheel, a test,
    /// a taken prefab) fixes the turn until a prefab is picked again.
    /// </summary>
    float? _followYaw;
    bool _wheelTurned;   // the held piece was turned with the wheel (not only taken with its turn from another one)
    float ViewYaw() => _camera != null ? Mathf.PosMod(Mathf.Round(Mathf.RadToDeg(-_camera.Yaw) / 90f) * 90f, 360) : 0;
    void FollowView()
    {
        if (_template == null || _followYaw is not float f) return;
        if (!Mathf.IsEqualApprox(_template.Yaw, f) || _zoopStart != null) { _followYaw = null; return; }
        _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw;
    }

    /// <summary>The turn a held piece follows: walls across the view; a tilted piece (a ramp) along it,
    /// its high end away from the camera (you look up the ramp).</summary>
    float HeldYaw(PlacedObject t)
    {
        float y = ViewYaw();
        if (_camera != null && FrontOf(t.PrefabId) is float front)
        {   // round 3, 5: the front towards you (stairs: the lowest step, so they climb away from you)
            var v = _camera.GlobalBasis.Z;   // from the aimed spot back to the camera
            return Mathf.PosMod(Mathf.Round(Mathf.RadToDeg(Mathf.Atan2(v.Z, v.X)) / 90f) * 90f - front, 360);
        }
        if (Mathf.IsZeroApprox(t.Pitch) || _camera == null) return SameTurnedRound(t) ? y % 180 : y;   // a fresh wall said 180°
        var f = -_camera.GlobalBasis.Z;   // Godot forward; Unreal x = Godot x, Unreal y = Godot z
        foreach (float d in new[] { 90f, 270f })
        {
            var (ax, _, _) = new PlacedObject { Yaw = Mathf.PosMod(y + d, 360), Pitch = t.Pitch }.UnrealAxes();
            if (ax.X * f.X + ax.Y * f.Z > 0 == ax.Z > 0) return Mathf.PosMod(y + d, 360);   // +X rises: it points away
        }
        return y;
    }

    /// <summary>Half a turn changes nothing about it: walls, floors, blocks, doors.</summary>
    static bool SameTurnedRound(PlacedObject o) => IsPiece(o) && o.PrefabId is not ("ladder" or "spillway" or "wall_pipe");

    /// <summary>Which way a prefab's front points at turn 0 (degrees from its +X), read from the game's meshes: a couch's
    /// back rest, a toilet's tank, a screen's flat side. Null: no front, or not known.</summary>
    static float? FrontOf(string id) => id switch
    {
        "couch" or "tv" or "old_tv" or "fridge" or "snowman" => 0,
        "stairs" or "outside_chair" => 180,
        "toilet" or "radio" => 270,
        "prop_shelf_tall" or "prop_shelf_narrow" or "prop_shelf_low" or "prop_workbench" or "prop_rack" or "prop_rack_b" or "sewer_shelf"
            or "prop_water_heater" or "prop_fuse_box" => 90,
        _ => null,
    };
}
