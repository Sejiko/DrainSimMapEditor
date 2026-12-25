using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// A prefab placed in the level, in Unreal terms: Position = actor location (uu; feet for the player start, ground point for
/// the truck spawn, centre for meshes), rotation as Unreal's yaw/pitch/roll in degrees, Size in uu.
/// </summary>
public class PlacedObject
{
    public string PrefabId;
    public Vector3 Position;      // Unreal uu
    public float Yaw, Pitch, Roll; // degrees, Unreal FRotator
    public Vector3 Size;          // uu along the object's own X (length), Y (width), Z (height)
    public string Material;
    public bool BlocksWater = true;
    /// <summary>Game settings of this object (copied from the prefab, editable in the properties panel).</summary>
    public Dictionary<string, double> Settings;
    /// <summary>A text setting (the hint area's text); null = the prefab's default.</summary>
    public string Text;
    /// <summary>What an imported piece had in its scene and the editor has no field for (its tags, collision, physics, a goal's
    /// measuring points): written back on export, not shown. Never changed after the import, so copies may share it.</summary>
    public JsonObject Kept;
    /// <summary>Editor only (still exported): hidden objects are not drawn; hidden or locked ones can't be picked or box-selected.</summary>
    public bool Hidden, Locked;
    /// <summary>A piece of the tutorial's ready-made example: not saved, not exported; a copy of it is an ordinary piece.</summary>
    public bool Example;

    public Prefab Prefab => Prefabs.Get(PrefabId);

    public static PlacedObject Create(Prefab p, Vector3 position) => new()
    {
        PrefabId = p.Id, Position = position, Size = p.Size, Material = p.Material, BlocksWater = p.BlocksWater, Pitch = p.Pitch,
        Settings = p.Settings != null ? new(p.Settings) : null,
        Text = p.TextKey != null ? p.DefaultText : null,
    };

    /// <summary>`same`: stands for this very piece (undo), not for a copy of it.</summary>
    public PlacedObject Clone(bool same = false)
    {
        var c = (PlacedObject)MemberwiseClone();
        c.Example &= same;
        if (Settings != null) c.Settings = new(Settings);
        return c;
    }

    // ---------------------------------------------------------------- rotation
    /// <summary>The object's own axes in Unreal world space (Unreal's FRotationMatrix).</summary>
    public (Vector3 X, Vector3 Y, Vector3 Z) UnrealAxes()
    {
        float p = Mathf.DegToRad(Pitch), y = Mathf.DegToRad(Yaw), r = Mathf.DegToRad(Roll);
        float sp = Mathf.Sin(p), cp = Mathf.Cos(p), sy = Mathf.Sin(y), cy = Mathf.Cos(y), sr = Mathf.Sin(r), cr = Mathf.Cos(r);
        var ax = new Vector3(cp * cy, cp * sy, sp);
        var ay = new Vector3(sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp);
        var az = new Vector3(-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp);
        return (ax, ay, az);
    }

    static Vector3 ToGodot(Vector3 u) => new(u.X, u.Z, u.Y);

    /// <summary>Godot transform with unit scale: local x = Unreal X (length), local y = Unreal Z (up), local z = Unreal Y (width).</summary>
    public Transform3D GodotTransform()
    {
        var (ax, ay, az) = UnrealAxes();
        var basis = new Basis(ToGodot(ax), ToGodot(az), ToGodot(ay));
        return new Transform3D(basis, WorldCoords.FromUnreal(Position.X, Position.Y, Position.Z));
    }

    /// <summary>The prefab's centre offset, scaled with this object's size (uu, own axes).</summary>
    public Vector3 ScaledOffset
    {
        get
        {
            var p = Prefab;
            if (p == null) return Vector3.Zero;
            var d = p.Size;
            return new Vector3(d.X > 0 ? p.Offset.X * Size.X / d.X : 0, d.Y > 0 ? p.Offset.Y * Size.Y / d.Y : 0, d.Z > 0 ? p.Offset.Z * Size.Z / d.Z : 0);
        }
    }

    /// <summary>ScaledOffset turned into Unreal world space: where the visual centre lies relative to the pivot.</summary>
    public Vector3 TurnedOffset()
    {
        var (ax, ay, az) = UnrealAxes();
        var off = ScaledOffset;
        return ax * off.X + ay * off.Y + az * off.Z;
    }

    /// <summary>Size in Godot metres along the local axes (x = length, y = height, z = width).</summary>
    public Vector3 GodotSize => new(Size.X / 100, Size.Z / 100, Size.Y / 100);

    /// <summary>Unreal's FRotator -> FQuat.</summary>
    public (double x, double y, double z, double w) UnrealQuat()
    {
        double d = Math.PI / 360;
        double sp = Math.Sin(Pitch * d), cp = Math.Cos(Pitch * d), sy = Math.Sin(Yaw * d), cy = Math.Cos(Yaw * d);
        double sr = Math.Sin(Roll * d), cr = Math.Cos(Roll * d);
        return (cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy);
    }

    /// <summary>Height of the pivot above the surface it is set on (uu): half the turned height for centred basic shapes,
    /// the prefab's lift for base-pivot objects (lights and water sources hang in the air).</summary>
    public float HalfHeightUu()
    {
        var p = Prefab;
        if (p == null) return 0;
        if (p.Sticks || p.StandsOn) return 0;
        if (p.Hangs && !p.Measured) return p.Lift;
        if (p.IsDirt) return 0;
        // lowest point of the turned box = centre offset (turned) minus the turned half height; lift the pivot by that much
        var (ax, ay, az) = UnrealAxes();
        var off = ScaledOffset;
        float centreZ = ax.Z * off.X + ay.Z * off.Y + az.Z * off.Z;
        float half = 0.5f * (Mathf.Abs(ax.Z) * Size.X + Mathf.Abs(ay.Z) * Size.Y + Mathf.Abs(az.Z) * Size.Z);
        return half - centreZ;
    }

    /// <summary>Stand upright on a surface: the object's up along its normal, keeping the turn.</summary>
    public void StandOn(Vector3 normal)
    {
        var az = normal.Normalized();
        float y = Mathf.DegToRad(Yaw);
        var ax = new Vector3(Mathf.Cos(y), Mathf.Sin(y), 0);
        ax -= az * ax.Dot(az);   // keep the turn: the old forward, laid onto the surface
        if (ax.Length() < 1e-3f) ax = new Vector3(1, 0, 0) - az * az.X;
        ax = ax.Normalized();
        var ay = az.Cross(ax);
        float cp;
        Pitch = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(ax.Z, -1, 1)));
        Yaw = Mathf.RadToDeg(Mathf.Atan2(ax.Y, ax.X));
        cp = Mathf.Cos(Mathf.DegToRad(Pitch));
        Roll = cp < 1e-4f ? 0 : Mathf.RadToDeg(Mathf.Atan2(-ay.Z, az.Z));
    }

    /// <summary>Lift (uu) from the surface to the pivot along the object's up: the bottom of the box sits on the surface.</summary>
    public float BottomLiftUu() => Size.Z / 2 - ScaledOffset.Z;

    /// <summary>Hang on a wall: upright, the front (local +Y) facing out of the wall, the back of the box touching it, centred
    /// sideways on the aimed point (the switch box's door is on its +Y side).</summary>
    public void MountAt(Vector3 point, Vector3 normal)
    {
        normal = new Vector3(normal.X, normal.Y, 0).Normalized();
        bool flip = Prefab?.MountBackPlusY == true;
        Yaw = Mathf.RadToDeg(Mathf.Atan2(normal.Y, normal.X)) + (flip ? 90 : -90);
        Pitch = 0; Roll = 0;
        var (ax, ay, az) = UnrealAxes();
        var off = ScaledOffset;
        if (flip)
        {   // the +Y face on the wall, the box centred on the aimed point in height and across
            Position = point - ax * off.X - ay * (off.Y + Size.Y / 2) - az * off.Z;
            return;
        }
        Position = point - ax * off.X + ay * (Size.Y / 2 - off.Y);
    }

    /// <summary>Turn so the object's X points along a surface normal (Unreal axes).</summary>
    public void FaceAlong(Vector3 normal)
    {
        normal = normal.Normalized();
        Pitch = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(normal.Z, -1, 1)));
        Yaw = new Vector2(normal.X, normal.Y).Length() < 1e-3f ? Yaw : Mathf.RadToDeg(Mathf.Atan2(normal.Y, normal.X));
        Roll = 0;
    }

    // ---------------------------------------------------------------- level.json
    public JsonObject ToJson() => new()
    {
        ["prefab"] = PrefabId,
        ["pos"] = new JsonArray(Position.X, Position.Y, Position.Z),
        ["rot"] = new JsonArray(Yaw, Pitch, Roll),
        ["size"] = new JsonArray(Size.X, Size.Y, Size.Z),
        ["material"] = Material,
        ["blocks_water"] = BlocksWater,
        ["text"] = Text,
        ["hidden"] = Hidden ? true : null,
        ["locked"] = Locked ? true : null,
        ["kept"] = Kept?.DeepClone(),
        ["settings"] = Settings == null ? null : new JsonObject(Settings.Select(kv => new KeyValuePair<string, JsonNode>(kv.Key, kv.Value))),
    };

    public static PlacedObject FromJson(JsonNode n)
    {
        var pos = n["pos"].AsArray(); var rot = n["rot"].AsArray(); var size = n["size"].AsArray();
        var sz = new Vector3((float)size[0], (float)size[1], (float)size[2]);
        if (Prefabs.OldSizes.TryGetValue((string)n["prefab"], out var old) && (sz - old).Abs() is var dv
            && Mathf.Max(dv.X, Mathf.Max(dv.Y, dv.Z)) < 0.5f && Prefabs.Get((string)n["prefab"]) is { } np)
            sz = np.Size;   // saved with the old default box (game scale 1): the re-measured box, still scale 1
        return new PlacedObject
        {
            PrefabId = (string)n["prefab"],
            Position = new Vector3((float)pos[0], (float)pos[1], (float)pos[2]),
            Yaw = (float)rot[0], Pitch = (float)rot[1], Roll = (float)rot[2],
            Size = sz,
            Material = (string)n["material"] ?? "concrete",
            BlocksWater = (bool?)n["blocks_water"] ?? true,
            Text = (string)n["text"],
            Hidden = (bool?)n["hidden"] ?? false,
            Locked = (bool?)n["locked"] ?? false,
            Kept = n["kept"]?.DeepClone() as JsonObject,
            Settings = n["settings"] is JsonObject s ? s.ToDictionary(kv => kv.Key, kv => (double)kv.Value) : Prefabs.Get((string)n["prefab"])?.Settings is { } d ? new(d) : null,
        };
    }
}
