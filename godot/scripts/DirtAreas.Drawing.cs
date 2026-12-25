using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Drawing the dirt: previews, and only the areas a change can reach.</summary>
public partial class DirtAreas
{
    Area? _previewShown;

    /// <summary>The preview's corners (metres, Godot; tests).</summary>
    public Vector3[] PreviewPoints => _preview.Mesh is ArrayMesh { } m ? m.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array() : Array.Empty<Vector3>();
    /// <summary>Outline of the area being dragged, on top of everything already there; rebuilt only when the area changes (not every frame).</summary>
    public void ShowPreview(Area? a)
    {
        _preview.Visible = a.HasValue;
        if (a == _previewShown && a.HasValue) return;
        _previewShown = a;
        if (!a.HasValue) return;
        // playtest 3: on other dirt it starts on that dirt, beside it on the ground
        bool onDirt = a.Value is { Flat: true, Solid: true } && HighestUnderUu(a.Value, Areas.Count).OnDirt;
        _preview.Mesh = BuildMesh(a.Value, (x, y) => NewTopUu(a.Value, x, y), onDirt ? 0.02f : 0.15f, bottomUu: onDirt ? SurfaceUu : null);
    }

    MeshInstance3D _spherePreview;
    /// <summary>See-through ball where a dirt sphere would go.</summary>
    public void ShowSpherePreview(Sphere? sp)
    {
        if (_spherePreview == null)
        {
            _spherePreview = new MeshInstance3D { Name = "SpherePreview", MaterialOverride = _brushPreviewMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_spherePreview);
        }
        _spherePreview.Visible = sp.HasValue;
        if (!sp.HasValue) return;
        float rr = (float)(sp.Value.R * GameUnits.Voxel / 100);
        // one unit ball, scaled (a new mesh at every size made resizing stutter)
        _spherePreview.Mesh ??= new SphereMesh { Radius = 1, Height = 2 };
        _spherePreview.Scale = Vector3.One * rr;
        _spherePreview.Position = WorldCoords.FromUnreal(sp.Value.X * GameUnits.Voxel, sp.Value.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Value.Z));
    }

    MeshInstance3D _blobPreview, _blobRing;
    StandardMaterial3D _blobMat, _ringMat;
    /// <summary>Blob preview with depth: a lit, see-through ball that the ground hides where it is buried, and a bright ring
    /// where it meets the surface (drawn on top), so "on top" and "sunk in halfway" read at a glance. surfaceZ: voxel z.</summary>
    public void ShowBlobPreview(Sphere? sp, double surfaceZ = 0)
    {
        if (_blobPreview == null)
        {
            _blobMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.9f, 0.6f, 0.3f, 0.7f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.6f, RimEnabled = true, Rim = 0.6f,
            };
            _ringMat = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.9f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true };
            _blobPreview = new MeshInstance3D { Name = "BlobPreview", MaterialOverride = _blobMat, Layers = EditorOnlyLayer, Visible = false };
            _blobRing = new MeshInstance3D { Name = "BlobRing", MaterialOverride = _ringMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_blobPreview); AddChild(_blobRing);
        }
        _blobPreview.Visible = sp.HasValue;
        _blobRing.Visible = false;
        if (!sp.HasValue) return;
        var s = sp.Value;
        float rr = (float)(s.R * GameUnits.Voxel / 100);
        _blobPreview.Mesh ??= new SphereMesh { Radius = 1, Height = 2 };
        _blobPreview.Scale = Vector3.One * rr;
        _blobPreview.Position = WorldCoords.FromUnreal(s.X * GameUnits.Voxel, s.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(s.Z));
        double d = s.Z - surfaceZ;   // centre over the surface (voxels)
        if (Math.Abs(d) >= s.R) return;
        float ringR = (float)(Math.Sqrt(s.R * s.R - d * d) * GameUnits.Voxel / 100);
        float w = Math.Max(0.025f, rr * 0.04f);
        if (_blobRing.Mesh is not TorusMesh tm || Math.Abs(tm.OuterRadius - (ringR + w)) > 0.001f)
            _blobRing.Mesh = new TorusMesh { InnerRadius = Math.Max(0.001f, ringR - w), OuterRadius = ringR + w, Rings = 48, RingSegments = 8 };
        _blobRing.Position = WorldCoords.FromUnreal(s.X * GameUnits.Voxel, s.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(surfaceZ) + 1);
        _blobRing.Visible = true;
    }

    /// <summary>Drop the kept meshes (the ground under them changed: a base world swap); the next Rebuild makes all anew.</summary>
    public void ClearCache()
    {
        foreach (var b in _built) if (b != null) foreach (var n in b.Nodes) n.QueueFree();
        _built.Clear();
    }

    /// <summary>Goes up on every rebuild of the dirt (every change ends in one): what is worked out from the dirt (a
    /// pool's floor and overflow, the aim) is worked out again.</summary>
    public int Version { get; private set; }

    /// <summary>Rebuild all meshes and colliders (after a change or when the landscape changed).</summary>
    public void Rebuild()
    {
        Version++;
        ClearTops();
        foreach (var m in _meshes) m.QueueFree();
        _meshes.Clear();
        RebuildAreas();
        foreach (var sp in Spheres) if (sp.Stroke == 0) AddSphereNode(sp);
        foreach (var g in Spheres.Where(s => s.Stroke > 0).GroupBy(s => s.Stroke))
        {   // a brush stroke: one smooth tube (with round ends) to look at, a capsule collider per segment to aim at and stand on
            var list = g.ToList();
            var m = new MeshInstance3D { Mesh = _tubes.TryGetValue(string.Join(";", list), out var tube) ? tube : BuildTube(list), MaterialOverride = _dirtMat };
            _tubesNext[string.Join(";", list)] = (ArrayMesh)m.Mesh;
            AddChild(m); _meshes.Add(m);
            for (int i = 0; i < list.Count; i++)
            {
                var a = SpherePos(list[Math.Max(0, i - 1)]); var b = SpherePos(list[i]);
                float rr = (float)(Math.Max(list[Math.Max(0, i - 1)].R, list[i].R) * GameUnits.Voxel / 100), len = a.DistanceTo(b);
                var body = new StaticBody3D { Position = (a + b) / 2 };
                Shape3D shape = len < 0.01f ? new SphereShape3D { Radius = rr } : new CapsuleShape3D { Radius = rr, Height = len + 2 * rr };
                var cs = new CollisionShape3D { Shape = shape };
                if (len >= 0.01f) cs.Basis = new Basis(new Quaternion(Vector3.Up, (b - a) / len));   // the capsule's axis along the segment
                body.AddChild(cs);
                AddChild(body); _meshes.Add(body);
            }
        }
        (_tubes, _tubesNext) = (_tubesNext, _tubes);
        _tubesNext.Clear();
    }
    /// <summary>The areas as last drawn, in order: the area, a hash of its tops, a hash of its look (tops and the seams to
    /// the dirt around it), and its mesh and collider.</summary>
    sealed record Built(Area A, int TopHash, int LookHash, Node3D[] Nodes);
    List<Built> _built = new();
    (double Raise, bool Flat) _builtFor;
    /// <summary>Area i's drawn mesh bounds (tests).</summary>
    public Aabb? AreaMeshBounds(int i) => i < _built.Count && _built[i]?.Nodes[0] is MeshInstance3D m && m.Mesh != null ? m.Mesh.GetAabb() : null;
    /// <summary>Areas drawn again by the last rebuild (tests).</summary>
    public int LastRebuiltAreas;

    /// <summary>Only the areas a change can reach are worked out again (PO: "nothing to compute" while editing; one more
    /// area on a map of 3000 redid all 3000, ~100 ms): the added and removed ones, then every area within a column of
    /// them, and on from each whose own top moved (dirt stacked on it, a flat top over it). The rest keep their mesh.</summary>
    void RebuildAreas()
    {
        if (_builtFor != (RaiseUu, Superflat)) { ClearCache(); _builtFor = (RaiseUu, Superflat); }
        int n = Areas.Count;
        var next = new Built[n];
        var old = new Dictionary<Area, Queue<Built>>();
        foreach (var b in _built) if (b != null) { if (!old.TryGetValue(b.A, out var q)) old[b.A] = q = new Queue<Built>(); q.Enqueue(b); }
        var dirty = new List<(int X0, int Y0, int X1, int Y1)>();
        for (int i = 0; i < n; i++)
            if (old.TryGetValue(Areas[i], out var q) && q.Count > 0) next[i] = q.Dequeue();
            else dirty.Add((Areas[i].X0, Areas[i].Y0, Areas[i].X1, Areas[i].Y1));
        foreach (var q in old.Values) foreach (var b in q) { dirty.Add((b.A.X0, b.A.Y0, b.A.X1, b.A.Y1)); foreach (var nd in b.Nodes) nd.QueueFree(); }
        int rebuilt = 0;
        for (int k = 0; k < dirty.Count; k++)
        {
            var d = dirty[k];
            for (int i = 0; i < n; i++)
            {
                var area = Areas[i];
                if (area.X1 < d.X0 - 1 || area.X0 > d.X1 + 1 || area.Y1 < d.Y0 - 1 || area.Y0 > d.Y1 + 1) continue;   // seams look one column out
                var (th, lh) = Hashes(i);
                var had = next[i];
                if (had == null || had.LookHash != lh)
                {
                    if (had != null) foreach (var nd in had.Nodes) nd.QueueFree();
                    int index = i;
                    var mesh = area.Map != null ? BuildHill(index) : BuildMesh(area, (x, y) => TopUu(index, x, y), 0, smooth: !area.Column);
                    var m = new MeshInstance3D { Mesh = mesh, MaterialOverride = area.Column ? _columnMat : _dirtMat };
                    var body = new StaticBody3D { Name = "DirtCollision" };
                    body.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
                    AddChild(m); AddChild(body);
                    next[i] = new Built(area, th, lh, new Node3D[] { m, body });
                    rebuilt++;
                }
                if (had != null && had.TopHash != th) dirty.Add((area.X0, area.Y0, area.X1, area.Y1));   // its top moved: on from it
            }
        }
        _built = next.ToList();
        LastRebuiltAreas = rebuilt;
    }

    (int Top, int Look) Hashes(int index)
    {
        var area = Areas[index];
        var top = new HashCode();
        for (int x = area.X0; x <= area.X1; x++) for (int y = area.Y0; y <= area.Y1; y++) top.Add(TopUu(index, x, y));
        int th = top.ToHashCode();
        var look = new HashCode(); look.Add(th);
        if (!area.Column)
        {   // its seams follow the dirt around it
            for (int x = area.X0 - 1; x <= area.X1 + 1; x++) { look.Add(DirtTopUu(x, area.Y0 - 1)); look.Add(DirtTopUu(x, area.Y1 + 1)); }
            for (int y = area.Y0; y <= area.Y1; y++) { look.Add(DirtTopUu(area.X0 - 1, y)); look.Add(DirtTopUu(area.X1 + 1, y)); }
        }
        return (th, look.ToHashCode());
    }
    Dictionary<string, ArrayMesh> _tubes = new(), _tubesNext = new();

    static Vector3 SpherePos(Sphere sp) => WorldCoords.FromUnreal(sp.X * GameUnits.Voxel, sp.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Z));

    /// <summary>A tube through sphere centres (Godot metres): rings of 20 around each centre, turned along the path
    /// (parallel transport, so it does not twist), closed with half balls at both ends.</summary>
    static ArrayMesh BuildTube(IReadOnlyList<Sphere> path)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int Seg = 20;
        var pts = path.Select(SpherePos).ToList();
        var rad = path.Select(s => (float)(s.R * GameUnits.Voxel / 100)).ToList();
        if (pts.Count == 1) { pts.Add(pts[0] + Vector3.Up * 0.001f); rad.Add(rad[0]); }
        var rings = new List<Vector3[]>();
        var normals = new List<Vector3[]>();
        Vector3 prevN = Vector3.Zero;
        for (int i = 0; i < pts.Count; i++)
        {
            var tdir = (pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]).Normalized();
            if (tdir.LengthSquared() < 1e-6f) tdir = Vector3.Up;
            var n = i == 0 ? (Mathf.Abs(tdir.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up).Cross(tdir).Normalized()
                           : (prevN - tdir * prevN.Dot(tdir)).Normalized();
            if (n.LengthSquared() < 1e-6f) n = tdir.Cross(Vector3.Right).Normalized();
            prevN = n;
            var b = tdir.Cross(n).Normalized();
            var ring = new Vector3[Seg]; var nr = new Vector3[Seg];
            for (int k = 0; k < Seg; k++)
            {
                float a = k * Mathf.Tau / Seg;
                var d = n * Mathf.Cos(a) + b * Mathf.Sin(a);
                ring[k] = pts[i] + d * rad[i]; nr[k] = d;
            }
            rings.Add(ring); normals.Add(nr);
        }
        void V(Vector3 p, Vector3 nn) { st.SetNormal(nn); st.AddVertex(p); }
        for (int i = 0; i + 1 < rings.Count; i++)
            for (int k = 0; k < Seg; k++)
            {
                int k2 = (k + 1) % Seg;
                V(rings[i][k], normals[i][k]); V(rings[i + 1][k], normals[i + 1][k]); V(rings[i + 1][k2], normals[i + 1][k2]);
                V(rings[i][k], normals[i][k]); V(rings[i + 1][k2], normals[i + 1][k2]); V(rings[i][k2], normals[i][k2]);
            }
        // round ends: a ball at each end
        foreach (var (c, r) in new[] { (pts[0], rad[0]), (pts[^1], rad[^1]) })
        {
            const int Lat = 10, Lon = 20;
            for (int la = 0; la < Lat; la++)
            for (int lo = 0; lo < Lon; lo++)
            {
                Vector3 P(int a, int o)
                {
                    float th = Mathf.Pi * a / Lat, ph = Mathf.Tau * o / Lon;
                    return new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                }
                var p00 = P(la, lo); var p01 = P(la, lo + 1); var p10 = P(la + 1, lo); var p11 = P(la + 1, lo + 1);
                V(c + p00 * r, p00); V(c + p10 * r, p10); V(c + p11 * r, p11);
                V(c + p00 * r, p00); V(c + p11 * r, p11); V(c + p01 * r, p01);
            }
        }
        return st.Commit();
    }

    MeshInstance3D _strokePreview;
    /// <summary>See-through tube along the path a brush stroke is recording (null hides it).</summary>
    public void ShowStrokePreview(IReadOnlyList<Sphere> path)
    {
        if (_strokePreview == null)
        {
            _strokePreview = new MeshInstance3D { Name = "StrokePreview", MaterialOverride = _brushPreviewMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_strokePreview);
        }
        _strokePreview.Visible = path != null && path.Count > 0;
        if (_strokePreview.Visible) _strokePreview.Mesh = BuildTube(path);
    }

    void AddSphereNode(Sphere sp)
    {
        float rr = (float)(sp.R * GameUnits.Voxel / 100);
        var pos = WorldCoords.FromUnreal(sp.X * GameUnits.Voxel, sp.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Z));
        var m = new MeshInstance3D { Mesh = new SphereMesh { Radius = rr, Height = 2 * rr }, MaterialOverride = _dirtMat, Position = pos };
        AddChild(m); _meshes.Add(m);
        var body = new StaticBody3D { Position = pos };
        body.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = rr } });
        AddChild(body); _meshes.Add(body);
    }
}
