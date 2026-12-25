using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Downloaded stand-in models (assets/models/&lt;prefab id&gt;/, list and credits in manifest.json / REFERENCE.md). A prefab's
/// model (or several, see Look.Parts) is drawn instead of the editor's drawn shape: loaded through Godot's importer,
/// turned to match the game's object, scaled into the prefab's box, standing on its bottom. How each model is turned,
/// fitted and recoloured comes from the product owner's per-model reviews (Looks).
/// </summary>
public static partial class AssetModels
{
    static Dictionary<string, List<string>> _files;
    static readonly Dictionary<string, PackedScene> _scenes = new();
    static readonly Dictionary<(string, string), Aabb> _bounds = new();
    /// <summary>Prepared models (Strip, Keep, Clip, Cut, Morph, Recolor done), never in the tree; each use duplicates one.</summary>
    static readonly Dictionary<(string, string), Node3D> _prepared = new();

    /// <summary>At the end of the program: the prepared models are in no scene tree, so nothing else frees them. The released
    /// program crashed or hung while closing when a level with a model had been open ("double free or corruption").</summary>
    public static void Release()
    {
        foreach (var n in _prepared.Values) if (GodotObject.IsInstanceValid(n)) n.Free();
        _prepared.Clear(); _scenes.Clear(); _morphed.Clear(); _recolored.Clear(); _cut.Clear(); _clipped.Clear();
    }

    /// <summary>The model files of a prefab in manifest order (null entries: not downloaded), or null.</summary>
    static List<string> FilesFor(string id)
    {
        if (_files == null)
        {
            _files = new();
            // read through Godot's resource system, not System.IO: in an exported build the imported models are inside the .pck
            const string dir = "res://assets/models";
            string man = dir + "/manifest.json";
            if (!FileAccess.FileExists(man)) return null;
            var models = Json.ParseString(FileAccess.GetFileAsString(man)).AsGodotDictionary()["models"].AsGodotDictionary();
            foreach (var (key, list) in models)
            {
                string folder = $"{dir}/{(string)key}";
                string[] inFolder = ResourceLoader.ListDirectory(folder) ?? System.Array.Empty<string>();
                string[] glbs = inFolder.Where(f => f.EndsWith(".glb")).Select(f => $"{folder}/{f}").ToArray();
                var files = new List<string>();
                foreach (var v in list.AsGodotArray())
                {
                    string name = new string(((string)v.AsGodotDictionary()["name"]).Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
                    name = (name.Length > 60 ? name[..60] : name).Trim('_');
                    string glb = $"{folder}/{name}.glb", sub = $"{folder}/{name}";
                    string edited = files.Count == 0 ? glbs.FirstOrDefault(f => f.EndsWith("_open_sides.glb")) : null;   // an edited copy wins (Barn 6 cut open)
                    string only = list.AsGodotArray().Count == 1 ? glbs.FirstOrDefault() : null;   // fetch_models.py keeps characters like ² that this spelling drops
                    files.Add(edited ?? (ResourceLoader.Exists(glb) ? glb : FirstGltf(sub) ?? only));
                }
                _files[(string)key] = files;
            }
        }
        return _files.GetValueOrDefault(LookOf(id).ModelOf ?? id);
    }

    /// <summary>The prefab's model(s) fitted into `size` (Godot axes, m): centred, bottom at `bottom`. Null when none.
    /// Loaded through Godot's importer (LODs, compressed textures with mipmaps; one mesh shared by every copy); objects
    /// smaller than 2 m stop drawing beyond 150 m.</summary>
    public static Node3D Fitted(string id, Vector3 size, float bottom)
    {
        if (FilesFor(id) is not List<string> files || files.Count == 0 || files[0] == null) return null;
        var parts = LookOf(id).Parts ?? new[] { new Part(0) };
        var holder = new Node3D { Name = "AssetModel" };
        foreach (var part in parts)
        {
            if (part.Model >= files.Count || files[part.Model] is not string file) continue;
            var region = new Vector3(size.X * (part.X1 - part.X0), size.Y * (part.Y1 - part.Y0), size.Z * (part.Z1 - part.Z0));
            var centre = new Vector3(size.X * ((part.X0 + part.X1) / 2 - 0.5f), 0, size.Z * ((part.Z0 + part.Z1) / 2 - 0.5f));
            if (FitInto(id, file, region, bottom + size.Y * part.Y0, part) is Node3D n)
            {
                n.Position += centre;
                holder.AddChild(n);
            }
        }
        if (holder.GetChildCount() == 0) { holder.Free(); return null; }
        if (Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) < 2f) SetRange(holder, 150f);
        return holder;
    }

    /// <summary>The first .gltf under a res:// folder (models that came as a folder), or null.</summary>
    static string FirstGltf(string folder)
    {
        var entries = ResourceLoader.ListDirectory(folder);
        if (entries == null) return null;
        foreach (var e in entries.Where(e => e.EndsWith(".gltf"))) return $"{folder}/{e}";
        foreach (var e in entries.Where(e => e.EndsWith("/")))
            if (FirstGltf($"{folder}/{e.TrimEnd('/')}") is string f) return f;
        return null;
    }

    static Node3D FitInto(string id, string file, Vector3 size, float bottom, Part part)
    {
        var look = LookOf(id);
        if (!_scenes.TryGetValue(file, out var packed))
        {
            string res = ProjectSettings.LocalizePath(file);
            packed = ResourceLoader.Exists(res) ? ResourceLoader.Load<PackedScene>(res) : null;
            if (packed != null) { var probe = packed.Instantiate<Node3D>(); FixMaterials(probe, id); probe.Free(); }
            else GD.PrintErr($"[models] not imported: {res} (run the Godot editor or --import once)");
            _scenes[file] = packed;
        }
        if (packed == null) return null;
        // the model's own turn first (Pre: straighten a model that lies at a slant in its file), measured on its vertices
        var pre = look.Pre is Vector3 e ? Basis.FromEuler(e * Mathf.Pi / 180f) : Basis.Identity;
        if (!_bounds.TryGetValue((file, id), out var b))
        {
            var probe = packed.Instantiate<Node3D>();
            Strip(probe, look.Hide); KeepOnly(probe, look.Keep); ClipAll(probe, look.Clip, look.Morph?.Which); CutAll(probe, look.CutBelowZ); MorphAll(probe, look.Morph, id, look.MirrorTop, look.LowPolyDrum);
            b = Bounds(probe, new Transform3D(pre, Vector3.Zero), exact: pre != Basis.Identity);
            probe.Free();
            _bounds[(file, id)] = b;
        }
        if (b.Size.LengthSquared() < 1e-8f) return null;
        var group = new Node3D();
        // the model prepared once per (file, look) and copied: preparing it walks and changes the whole node tree
        if (!_prepared.TryGetValue((file, id), out var proto))
        {
            proto = packed.Instantiate<Node3D>();
            Strip(proto, look.Hide); KeepOnly(proto, look.Keep); ClipAll(proto, look.Clip, look.Morph?.Which); CutAll(proto, look.CutBelowZ); MorphAll(proto, look.Morph, id, look.MirrorTop, look.LowPolyDrum); Recolor(proto, look.Recolor, id);
            _prepared[(file, id)] = proto;
        }
        var copy = (Node3D)proto.Duplicate((int)(Node.DuplicateFlags.Signals | Node.DuplicateFlags.Groups | Node.DuplicateFlags.Scripts));   // not UseInstantiation: that rebuilds from the scene file and brings cut parts back
        if (look.Stand) StandPose(copy);
        // turn it: a fixed turn from the review (Orient), else 90° steps so its proportions match the region; then the
        // review's extra yaw (Turn) and the part's; then scale to fit inside it
        var orient = part.Orient ?? look.Orient;
        var turn = orient != null ? AxisMap(orient) : BestTurn(b.Size, size, !look.NoTip);
        var basis = new Basis(Vector3.Up, Mathf.DegToRad(part.Yaw + look.Turn)) * turn;
        var tb = new Aabb(basis * b.Position, Vector3.Zero);   // the turned box
        foreach (var corner in Corners(b)) tb = tb.Expand(basis * corner);
        var fill = new Vector3(size.X / Mathf.Max(tb.Size.X, 1e-4f), size.Y / Mathf.Max(tb.Size.Y, 1e-4f), size.Z / Mathf.Max(tb.Size.Z, 1e-4f));
        float k = Mathf.Min(fill.X, Mathf.Min(fill.Y, fill.Z));
        var sc = Vector3.One * k;
        if (look.Fit == Fit.Stretch) sc = fill;
        else if (look.Fit == Fit.Height) sc = Vector3.One * fill.Y;
        else if (look.Fit == Fit.Long)
        {
            int a = size.X >= size.Y && size.X >= size.Z ? 0 : size.Z >= size.Y ? 2 : 1;
            sc[a] = fill[a];
        }
        copy.Basis = Basis.FromScale(sc) * basis * pre;
        if (OS.HasEnvironment("DSME_MODEL_DEBUG")) GD.Print($"[models] {id}: model {b.Size}, turned {tb.Size}, box {size}, k {k}, scale {sc}");
        var c = tb.GetCenter();
        copy.Position = new Vector3(-c.X * sc.X, bottom - tb.Position.Y * sc.Y, -c.Z * sc.Z);
        group.AddChild(copy);
        if (look.Stack)
        {
            float h = tb.Size.Y * sc.Y;
            for (int n = 1; h > 1e-3f && (n + 1) * h <= size.Y + 1e-3f; n++)
            {
                var more = packed.Instantiate<Node3D>();
                more.Basis = copy.Basis; more.Position = copy.Position + Vector3.Up * h * n;
                group.AddChild(more);
            }
        }
        return group;
    }
}
