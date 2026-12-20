using System;
using System.Collections.Generic;
using System.Linq;

namespace DrainSimMapEditor.Paks;

/// <summary>A model placed in a level: its mesh package ("/Plugin/Dir/SM_X"), place (Unreal cm), turn (Unreal FQuat) and
/// scale. Foliage: one copy of an instanced (foliage) mesh.</summary>
public readonly record struct LevelPlacement(string Mesh, double X, double Y, double Z,
                                             (double x, double y, double z, double w) Quat,
                                             double Sx, double Sy, double Sz, bool Foliage);

/// <summary>
/// The models placed in a level (.umap) inside a pak: a scene can load a pak's level as its world (the stream loader's
/// CustomLevel) and then holds almost none of its models itself. Reads cooked UE 5.6 levels:
/// - StaticMeshComponent (of StaticMeshActor): unversioned properties; this engine's schema puts StaticMesh at index 4,
///   RelativeLocation / Rotation / Scale3D at 161 / 162 / 163 (doubles), a few one-byte flags after them, then 20 bytes
///   of the component's own data. Read from the end, so the variable properties before 161 (body setup, ...) need no
///   decoding. Every value is checked; an unreadable component is counted, not guessed.
/// - FoliageInstancedStaticMeshComponent: its mesh (the import of class StaticMesh among its properties) and the
///   instance list after the properties (element size 128, count, then one double FMatrix per copy, in level space).
/// Lights and everything else are counted by class.
/// </summary>
public sealed class PakLevel
{
    public readonly List<LevelPlacement> Placements = new();
    /// <summary>Exports left out, by class (lights, unreadable components, ...).</summary>
    public readonly SortedDictionary<string, int> Other = new();
    public int Unreadable;

    const int MeshIndex = 4, LocationIndex = 161, RotationIndex = 162, ScaleIndex = 163, TailBytes = 20;

    /// <summary>The level at "/Plugin/Maps/Name" in the content, or null when the pak has no such level.</summary>
    public static PakLevel Read(PakContent content, string levelPath)
    {
        var head = content.Read(levelPath, ".umap");
        var body = content.Read(levelPath, ".uexp");
        if (head == null || body == null) return null;
        return Read(UPackage.Parse(head), body);
    }

    public static PakLevel Read(UPackage pkg, byte[] uexp)
    {
        var level = new PakLevel();
        foreach (var e in pkg.Exports)
        {
            long start = e.SerialOffset - pkg.HeaderSize;
            if (start < 0 || e.SerialSize <= 0 || start + e.SerialSize > uexp.Length) { level.Count(e.Class); continue; }
            var b = uexp.AsSpan((int)start, (int)e.SerialSize).ToArray();
            switch (e.Class)
            {
                case "StaticMeshComponent":
                    if (!level.ReadComponent(pkg, b)) level.Unreadable++;
                    break;
                case "FoliageInstancedStaticMeshComponent" or "InstancedStaticMeshComponent" or "HierarchicalInstancedStaticMeshComponent":
                    if (!level.ReadInstances(pkg, b)) level.Unreadable++;
                    break;
                case "StaticMeshActor" or "Model" or "Level" or "World" or "WorldSettings" or "BodySetup" or "BrushComponent"
                     or "SceneComponent" or "Actor" or "InstancedFoliageActor" or "NavigationSystemModuleConfig":
                    break;   // the actors' parts read above, or level plumbing
                default:
                    if (!e.Class.EndsWith("Component", StringComparison.Ordinal)) level.Count(e.Class);
                    break;
            }
        }
        return level;
    }

    void Count(string cls) => Other[cls] = Other.TryGetValue(cls, out int n) ? n + 1 : 1;

    /// <summary>The unversioned header: the schema indices of the values that follow, and where they start.</summary>
    static List<int> Indices(byte[] b, out int start, out bool zeroes)
    {
        var list = new List<int>();
        int o = 0, i = 0;
        zeroes = false;
        while (o + 2 <= b.Length)
        {
            int v = BitConverter.ToUInt16(b, o); o += 2;
            i += v & 0x7f;
            zeroes |= (v & 0x80) != 0;
            int n = v >> 9;
            for (int k = 0; k < n; k++) list.Add(i++);
            if ((v & 0x100) != 0) break;
        }
        start = o;
        return list;
    }

    string MeshOf(UPackage pkg, int index)
    {
        var im = pkg.Import(index);
        return im != null && im.Class == "StaticMesh" && !string.IsNullOrEmpty(im.PackagePath) ? im.PackagePath : null;
    }

    bool ReadComponent(UPackage pkg, byte[] b)
    {
        var ix = Indices(b, out int o, out bool zeroes);
        if (zeroes || !ix.Contains(MeshIndex) || ix[0] != MeshIndex || o + 4 > b.Length) return false;
        string mesh = MeshOf(pkg, BitConverter.ToInt32(b, o));
        if (mesh == null) return false;
        int end = b.Length - TailBytes - ix.Count(k => k > ScaleIndex);   // the flags after the transform: one byte each
        double[] Vec(int index, double fallback)
        {
            if (!ix.Contains(index)) return new[] { fallback, fallback, fallback };
            end -= 24;
            if (end < o) return null;
            return new[] { BitConverter.ToDouble(b, end), BitConverter.ToDouble(b, end + 8), BitConverter.ToDouble(b, end + 16) };
        }
        var scale = Vec(ScaleIndex, 1);
        var rot = Vec(RotationIndex, 0);
        var loc = Vec(LocationIndex, 0);
        if (loc == null || rot == null || scale == null) return false;
        if (loc.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e6) || rot.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e5)
            || scale.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e4)) return false;
        Placements.Add(new LevelPlacement(mesh, loc[0], loc[1], loc[2], QuatOfRotator(rot[0], rot[1], rot[2]),
                                          scale[0], scale[1], scale[2], false));
        return true;
    }

    bool ReadInstances(UPackage pkg, byte[] b)
    {
        Indices(b, out int o, out _);
        // the instance list: element size 128 (a double matrix), a count, the matrices; the first one must look like a
        // transform (last column 0 0 0 1)
        int list = -1, count = 0;
        for (int p = o; p + 8 + 128 <= b.Length; p++)
        {
            if (BitConverter.ToInt32(b, p) != 128) continue;
            int n = BitConverter.ToInt32(b, p + 4);
            if (n <= 0 || p + 8 + 128L * n > b.Length) continue;
            double M(int k) => BitConverter.ToDouble(b, p + 8 + 8 * k);
            if (Math.Abs(M(3)) < 1e-6 && Math.Abs(M(7)) < 1e-6 && Math.Abs(M(11)) < 1e-6 && Math.Abs(M(15) - 1) < 1e-6) { list = p; count = n; break; }
        }
        if (list < 0) return false;
        string mesh = null;
        for (int p = o; p + 4 <= list && mesh == null; p++)
        {
            int v = BitConverter.ToInt32(b, p);
            if (v < 0) mesh = MeshOf(pkg, v);
        }
        if (mesh == null) return false;
        for (int i = 0; i < count; i++)
        {
            int at = list + 8 + 128 * i;
            var m = new double[16];
            for (int k = 0; k < 16; k++) m[k] = BitConverter.ToDouble(b, at + 8 * k);
            double sx = Len(m, 0), sy = Len(m, 4), sz = Len(m, 8);
            if (sx < 1e-6 || sy < 1e-6 || sz < 1e-6 || !double.IsFinite(m[12] + m[13] + m[14])) { Unreadable++; continue; }
            // a mirrored copy: one axis flipped (its scale negative)
            double det = m[0] * (m[5] * m[10] - m[6] * m[9]) - m[1] * (m[4] * m[10] - m[6] * m[8]) + m[2] * (m[4] * m[9] - m[5] * m[8]);
            if (det < 0) sx = -sx;
            var r = new double[9];
            for (int k = 0; k < 3; k++) { r[k] = m[k] / sx; r[3 + k] = m[4 + k] / sy; r[6 + k] = m[8 + k] / sz; }
            Placements.Add(new LevelPlacement(mesh, m[12], m[13], m[14], QuatOfMatrix(r), sx, sy, sz, true));
        }
        return true;
    }

    static double Len(double[] m, int row) => Math.Sqrt(m[row] * m[row] + m[row + 1] * m[row + 1] + m[row + 2] * m[row + 2]);

    /// <summary>Unreal's FRotator (degrees) -> FQuat.</summary>
    public static (double x, double y, double z, double w) QuatOfRotator(double pitch, double yaw, double roll)
    {
        const double H = Math.PI / 360;
        double sp = Math.Sin(pitch * H), cp = Math.Cos(pitch * H), sy = Math.Sin(yaw * H), cy = Math.Cos(yaw * H);
        double sr = Math.Sin(roll * H), cr = Math.Cos(roll * H);
        return (cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy);
    }

    /// <summary>Unreal's FQuat(FMatrix) for a rotation matrix (rows = the turned X, Y, Z axes), m[row * 3 + col].</summary>
    public static (double x, double y, double z, double w) QuatOfMatrix(double[] m)
    {
        double M(int r, int c) => m[r * 3 + c];
        double tr = M(0, 0) + M(1, 1) + M(2, 2);
        if (tr > 0)
        {
            double inv = 1 / Math.Sqrt(tr + 1), s = 0.5 * inv;
            return ((M(1, 2) - M(2, 1)) * s, (M(2, 0) - M(0, 2)) * s, (M(0, 1) - M(1, 0)) * s, 0.5 / inv);
        }
        int i = 0;
        if (M(1, 1) > M(0, 0)) i = 1;
        if (M(2, 2) > M(i, i)) i = 2;
        int[] next = { 1, 2, 0 };
        int j = next[i], k = next[j];
        double s2 = M(i, i) - M(j, j) - M(k, k) + 1, inv2 = 1 / Math.Sqrt(s2), h = 0.5 * inv2;
        var q = new double[4];
        q[i] = 0.5 / inv2;
        q[3] = (M(j, k) - M(k, j)) * h;
        q[j] = (M(i, j) + M(j, i)) * h;
        q[k] = (M(i, k) + M(k, i)) * h;
        return (q[0], q[1], q[2], q[3]);
    }
}
