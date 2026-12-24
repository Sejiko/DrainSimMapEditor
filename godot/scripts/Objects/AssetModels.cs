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
public static class AssetModels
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

    /// <summary>How a model fills its region: Uniform (one scale, fits inside), Stretch (fills every axis), Long (fills
    /// the region's longest side, the rest uniform: the rake's handle reaches both ends), Height (one scale from the
    /// height only: a person in T-pose whose arms would shrink it).</summary>
    enum Fit { Uniform, Stretch, Long, Height }

    /// <summary>One piece of a prefab's look: model `Model` of the manifest entry (0 = first) fitted into a region of the
    /// game's box, given as fractions (x = length, y = height, z = width; Godot local axes), turned `Yaw` degrees more,
    /// or turned as `Orient` says (see AxisMap) instead of the automatic turn.</summary>
    record Part(int Model, float X0 = 0, float X1 = 1, float Y0 = 0, float Y1 = 1, float Z0 = 0, float Z1 = 1, float Yaw = 0, string Orient = null);

    /// <summary>A prefab's look. Parts: several models in regions of the box (default: model 0 filling it). Turn: extra
    /// yaw after the automatic turn. Pre: the model's own turn first (Euler degrees; straightens a model lying at a slant
    /// in its file). Orient: a fixed turn instead of the automatic one (AxisMap). NoTip: never laid down by the automatic
    /// turn. Hide: model nodes left out (name contains). Tint: recolour (replaces the model's colours). Paint: colour for
    /// a model without any. Stack: copies on top up to the box's height. ModelOf: use another prefab's model.</summary>
    record Look(Part[] Parts = null, Fit Fit = Fit.Uniform, float Turn = 0, Vector3? Pre = null, string Orient = null,
                bool NoTip = false, string Hide = null, bool Stand = false, System.Func<Aabb, bool> Keep = null, System.Func<Vector3, bool> Clip = null,
                (System.Func<Aabb, bool> Which, System.Func<Vector3, Aabb, Vector3> To)? Morph = null, Dictionary<string, Color> Recolor = null, bool MirrorTop = false, bool LowPolyDrum = false, float? CutBelowZ = null, Color? Tint = null, Color? Paint = null, bool Stack = false, string ModelOf = null);

    static readonly Color ReviewRed = new(0.85f, 0.18f, 0.15f);

    /// <summary>The per-model reviews (2026-12-11/12). Barns are fitted to the game's own buildings: regions measured from
    /// each barn blueprint's parts (walls, roofs, sheds; barn_markers.py in the dev folder) as fractions of the prefab's box, which
    /// also holds swung-open doors and helpers, checked against the game's level editor.</summary>
    static readonly Dictionary<string, Look> Looks = new()
    {
        // Barn 1: the metal barn along Y (its door end to -Y), the wooden stable as the open shed at the front (+X)
        // and a small one at the +Y end
        ["barn_1"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] {
            new Part(0, X0: 0.139f, X1: 0.671f, Z0: 0.040f, Z1: 0.882f, Orient: "x>-X y>+Y"),
            new Part(1, X0: 0.641f, X1: 1f, Y1: 0.543f, Z0: 0.402f, Z1: 0.618f),
            new Part(1, X0: 0.258f, X1: 0.562f, Y1: 0.535f, Z0: 0.872f, Z1: 1f) }),
        // Barn 2: the side that faced the back (red) faces right (blue); stretched onto the measured walls (the model's low
        // walls under a big roof made it look sunk in when only scaled evenly)
        ["barn_2"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] { new Part(0, X0: 0.027f, X1: 0.973f, Z0: 0.055f, Z1: 0.946f, Yaw: 270) }),
        // Barn 3: the red barn along Y (doors at both Y ends), an open shed at the front (+X) right of the middle and one
        // at the back (-X) flush with the +Y end; each building turned 180; the red barn's decorations (hay, fence) stick
        // out past its ends, so the stretched building stopped short of its region
        ["barn_3"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "Decorations", Parts: new[] {
            new Part(0, X0: 0.249f, X1: 0.745f, Yaw: 180),
            new Part(1, X0: 0.726f, X1: 0.930f, Y1: 0.47f, Z0: 0.430f, Z1: 0.741f, Yaw: 180),
            new Part(1, X0: 0.086f, X1: 0.274f, Y1: 0.47f, Z0: 0.593f, Z1: 1f) }),
        // Barn 4: one barn on the measured walls (side storages to +-X, doors to +-Y); the model stands on a 14 m grass plane
        ["barn_4"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "land_grass", Parts: new[] {
            new Part(0, X0: 0.020f, X1: 0.990f, Z0: 0.052f, Z1: 0.947f, Orient: "x>+X y>+Y") }),
        // Barn 5: three red barns side by side along X, each along Y with its doors to +-Y, turned 180; the middle one taller
        ["barn_5"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "Decorations", Parts: new[] {
            new Part(0, X1: 0.362f, Y1: 0.847f, Z0: 0.074f, Z1: 0.840f, Yaw: 180),
            new Part(0, X0: 0.319f, X1: 0.681f, Z0: 0.074f, Z1: 0.840f, Yaw: 180),
            new Part(0, X0: 0.638f, Y1: 0.847f, Z0: 0.074f, Z1: 0.840f, Yaw: 180) }),
        // Barn 6: walls and roof (its box no longer holds the light blocker); doors to +-Y
        ["barn_6_roof"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] { new Part(0, Z0: 0.016f, Z1: 0.986f, Orient: "x>+X y>+Y") }),
        // the worker: the file's bind pose is a T-pose; arms lowered, the hammer left out, sized by height
        ["player_start"] = new(Fit: Fit.Height, NoTip: true, Stand: true, Turn: 270),   // faces the start's +X, the way the game spawns the player (at 180 it faced +Y: 90° off in game)
        // the town square lamp: the game's is the street light's arm with its head, hung on a wall; the file is a whole street
        // light, so its pole is sliced off below the arm's clamp (12.25 m in the file's units; the pole's top part stays)
        ["townsquare_light"] = new(NoTip: true, CutBelowZ: 1225, Turn: 180),   // faced the wrong way on placement
        ["street_light"] = new(Turn: 180),   // the city street light faced the wrong way too
        // the farm tanks: one of the two tanks of "Elevated Water Tank" each (left: tank 2, right: tank 3), the upright drum
        // laid flat on its stand and made longer, the stands coloured like the game's (green wood, red steel)
        // (the drum replaced by a plain low-poly tank like the game's, grey with a hatch on top; the stand's ladder is cut off)
        ["water_depot_2"] = new(NoTip: true, Keep: a => a.End.X < 0, Morph: (a => a.Size.Y < 0.8f, LayDrum), LowPolyDrum: true,
            Clip: v => !(v.X > -0.86f && v.X < -0.56f && Mathf.Abs(v.Z) < 0.12f && v.Y > 0.6f),
            Recolor: new() { ["WaterTankMetal"] = new Color(0.33f, 0.40f, 0.22f), ["WaterTankCylinder"] = new Color(0.72f, 0.72f, 0.70f) }),
        ["water_depot_3"] = new(NoTip: true, ModelOf: "water_depot_2", Keep: a => a.Position.X > 0, Morph: (a => a.Size.Y < 0.8f, LayDrum), LowPolyDrum: true,
            Clip: v => !(v.X > 1.14f && v.X < 1.44f && Mathf.Abs(v.Z) < 0.12f && v.Y > 0.6f),
            Recolor: new() { ["WaterTankMetal.001"] = new Color(0.62f, 0.18f, 0.14f), ["WaterTankCylinder.001"] = new Color(0.72f, 0.72f, 0.70f) }),
        ["drainsim_street_light"] = new(NoTip: true, Turn: 180),   // its arm pointed the wrong way on placement
        ["water_depot"] = new(NoTip: true),
        ["storage_pipe"] = new(Fit: Fit.Stretch), ["copper_pipe"] = new(Fit: Fit.Stretch),
        ["bulldozer"] = new(Fit: Fit.Stretch), ["flood_lights"] = new(Fit: Fit.Stretch),
        ["rake"] = new(Fit: Fit.Long),
        // on its edge like the game's, the jaw up, the head towards the back (red); 41° about x puts its length along z
        ["wrench"] = new(Pre: new Vector3(41.1f, 0, 0), Orient: "y>-Y z>-X", Tint: ReviewRed),
        ["windmill"] = new(Turn: 90),          // faced right (blue), now front (green)
        ["passenger_van"] = new(Turn: 180),    // faced back (red), now front
        ["hydrant"] = new(Turn: 90),           // its nozzle faced front (green), now left (yellow)
        ["site_light"] = new(Turn: -90),       // the lamps faced left (yellow), now front (green)
        ["construction_light"] = new(Turn: -90, ModelOf: "site_light"),   // the game's looks exactly like the site light
        ["squeegee"] = new(Turn: 180),         // the blade lay on the left (yellow), now right (blue)
        ["fridge"] = new(Turn: 90),            // opened to the right (blue), now front (green; the game's is turned to match, GameYaw)
        ["pallets"] = new(Stack: true),        // one pallet modelled, a stack in the game
        ["bucket"] = new(Paint: new Color(0.30f, 0.55f, 0.85f)),   // no colour in its file: the editor's bucket blue
        ["utility_box"] = new(Tint: ReviewRed), ["hanging_light"] = new(Tint: ReviewRed),
        ["generator"] = new(Tint: new Color(0.9f, 0.25f, 0.2f)), ["generator_small"] = new(Tint: new Color(0.98f, 0.82f, 0.25f)),
        ["inflatable_barrier"] = new(Tint: new Color(1f, 0.55f, 0.15f)),
        // the game's props that look like a model we already have (the others are plain shapes until models are picked)
        ["cedar_large"] = new(ModelOf: "fir_large", Fit: Fit.Stretch), ["cedar_medium"] = new(ModelOf: "fir_large", Fit: Fit.Stretch),
        ["cedar_small"] = new(ModelOf: "fir_large", Fit: Fit.Stretch), ["hedge"] = new(ModelOf: "bush", Fit: Fit.Stretch),
        ["house_plant"] = new(ModelOf: "fern"), ["cargo_van"] = new(ModelOf: "passenger_van", Turn: 180, Fit: Fit.Stretch),
        ["prop_metal_bucket"] = new(ModelOf: "bucket", Tint: new Color(0.62f, 0.65f, 0.70f)),
    };

    static Look LookOf(string id) => Looks.GetValueOrDefault(id) ?? new Look();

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

    /// <summary>Look.Stand: a rigged person from T-pose to standing, both upper arms turned to hang down (slightly out),
    /// and meshes with a hammer material left out.</summary>
    static void StandPose(Node root)
    {
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
            if (mi.Mesh?.ResourceName.Contains("Hammer") == true || mi.Name.ToString().Contains("Hammer")
                || mi.Mesh?.GetSurfaceCount() > 0 && mi.Mesh.SurfaceGetMaterial(0)?.ResourceName.Contains("Hammer") == true) mi.Visible = false;
        foreach (var ap in root.FindChildren("*", nameof(AnimationPlayer), true, false)) { ap.GetParent().RemoveChild(ap); ap.Free(); }   // its RESET / autoplay put the T-pose back
        foreach (var sk in root.FindChildren("*", nameof(Skeleton3D), true, false).Cast<Skeleton3D>())
            sk.TreeEntered += () => LowerArms(sk, root);   // a pose set before the skeleton is in the tree did not stick
    }

    static void LowerArms(Skeleton3D sk, Node root)
    {
        {
            // the model's up and side in skeleton space
            var t = Transform3D.Identity;
            for (Node n = sk; n != null && n != root; n = n.GetParent()) if (n is Node3D n3) t = n3.Transform * t;
            var inv = t.Basis.Inverse();
            for (int b = 0; b < sk.GetBoneCount(); b++)
            {
                string name = sk.GetBoneName(b);
                if (!name.Contains("Upperarm") || name.Contains("Compensation")) continue;
                int fore = sk.FindBone(name.Replace("Upperarm", "Forearm").Replace("_017", "_018").Replace("_036", "_037"));
                if (fore < 0) for (int c = 0; c < sk.GetBoneCount(); c++) if (sk.GetBoneParent(c) == b) { fore = c; break; }
                if (fore < 0) continue;
                var g = sk.GetBoneGlobalPose(b);
                var dir = (sk.GetBoneGlobalPose(fore).Origin - g.Origin).Normalized();
                var down = (inv * Vector3.Down).Normalized();
                var want = (down + (dir - down * dir.Dot(down)).Normalized() * 0.18f).Normalized();
                var q = new Quaternion(dir, want);
                var newG = new Basis(q) * g.Basis;
                int parent = sk.GetBoneParent(b);
                var pg = parent >= 0 ? sk.GetBoneGlobalPose(parent).Basis : Basis.Identity;
                sk.SetBonePoseRotation(b, (pg.Inverse() * newG).Orthonormalized().GetRotationQuaternion());
                if (OS.HasEnvironment("DSME_MODEL_DEBUG")) GD.Print($"[models] stand {name}: arm {dir} -> {want}");
            }
        }
    }

    /// <summary>An upright drum (axis along y, in its mesh's units) laid on its side along x and made 1.8x longer, its
    /// bottom kept where it was.</summary>
    static Vector3 LayDrum(Vector3 v, Aabb a)
    {
        var c = a.GetCenter();
        return new Vector3(c.X + (v.Y - c.Y) * 1.8f, c.Y - (v.X - c.X), v.Z);
    }

    static readonly Dictionary<(Mesh, string), Mesh> _morphed = new();

    /// <summary>Look.Morph: moves the vertices of the meshes whose box passes (unbound from their skeleton: they are
    /// drawn as they are in the file).</summary>
    static void MorphAll(Node root, (System.Func<Aabb, bool> Which, System.Func<Vector3, Aabb, Vector3> To)? morph, string id, bool mirrorTop = false, bool lowPoly = false)
    {
        if (morph is not var (which, to)) return;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
        {   // drawn as in the file, not through the skeleton (the changed mesh has no bone weights)
            mi.Skin = null; mi.Skeleton = new NodePath();
            // the rig's turn and scale lived in the skin's bind pose: place the mesh straight in the model's space
            var chain = Transform3D.Identity;
            for (Node n = mi.GetParent(); n != null && n != root; n = n.GetParent()) if (n is Node3D n3) chain = n3.Transform * chain;
            mi.Transform = chain.AffineInverse();
        }
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().ToList())
        {
            if (mi.Mesh is not ArrayMesh am) continue;
            var box = am.GetAabb();
            if (!which(box)) continue;
            if (lowPoly)
            {   // a plain lying tank where the laid drum would be: round (24 sides), a bit wider and lower, a small hatch on top
                var laid = new Aabb(to(box.Position, box), Vector3.Zero);
                for (int i = 0; i < 8; i++)
                    laid = laid.Expand(to(box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0), box));
                float r = Mathf.Min(laid.Size.Y, laid.Size.Z) / 2 * 1.1f, len = laid.Size.X * 1.4f / 1.8f + 0.016f;   // shorter: fits its platform (+ about 2 cm at each end in game)
                var grey = (Material)PaintMaterials.Make("concrete", new Color(0.70f, 0.71f, 0.70f)) ?? new StandardMaterial3D { AlbedoColor = new Color(0.70f, 0.71f, 0.70f), Roughness = 0.9f };   // the concrete paint's texture
                mi.Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = len, RadialSegments = 24, Rings = 1, Material = grey };
                for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++) mi.SetSurfaceOverrideMaterial(i, null);
                mi.Transform = mi.Transform * new Transform3D(new Basis(Vector3.Back, Mathf.Pi / 2), laid.GetCenter() - new Vector3(0, r * 0.12f, 0));   // axis along x, sitting a bit into its cradle
                var hatch = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r * 0.32f, BottomRadius = r * 0.36f, Height = r * 0.22f, RadialSegments = 24, Rings = 1,
                                                                            Material = PaintMaterials.Make("metal", Colors.Gray) },   // a metal lid
                                                 Transform = new Transform3D(new Basis(Vector3.Back, -Mathf.Pi / 2), new Vector3(r + r * 0.08f, 0, 0)) };   // on top (local +x is up)
                mi.AddChild(hatch);
                continue;
            }
            if (!_morphed.TryGetValue((am, id), out var outMesh))
            {
                var m = new ArrayMesh();
                for (int sIdx = 0; sIdx < am.GetSurfaceCount(); sIdx++)
                {
                    var mdt = new MeshDataTool();
                    if (mdt.CreateFromSurface(am, sIdx) != Error.Ok) continue;
                    var st = new SurfaceTool();
                    st.Begin(Mesh.PrimitiveType.Triangles);
                    float cy = box.GetCenter().Y;
                    for (int f = 0; f < mdt.GetFaceCount(); f++)
                    {
                        int[] vs = { mdt.GetFaceVertex(f, 0), mdt.GetFaceVertex(f, 1), mdt.GetFaceVertex(f, 2) };
                        foreach (int v in vs) { st.SetUV(mdt.GetVertexUV(v)); st.AddVertex(to(mdt.GetVertex(v), box)); }
                        // the open end: the closed top cap (flat triangles at the top) copied onto the bottom, winding reversed
                        if (!mirrorTop || vs.Any(v => mdt.GetVertex(v).Y < box.End.Y - 0.02f)) continue;
                        for (int k = 2; k >= 0; k--)
                        {
                            var p = mdt.GetVertex(vs[k]);
                            st.SetUV(mdt.GetVertexUV(vs[k]));
                            st.AddVertex(to(new Vector3(p.X, 2 * cy - p.Y, p.Z), box));
                        }
                    }
                    st.GenerateNormals();
                    st.SetMaterial(am.SurfaceGetMaterial(sIdx));
                    st.Commit(m);
                }
                _morphed[(am, id)] = outMesh = m;
            }
            mi.Mesh = outMesh;
        }
    }

    static readonly Dictionary<(string, string), Material> _recolored = new();

    /// <summary>Look.Recolor: per prefab colours for the model's materials by name (a copy each, so two prefabs can share a
    /// file with different colours).</summary>
    static void Recolor(Node root, Dictionary<string, Color> colors, string id)
    {
        if (colors == null) return;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
            for (int i = 0; i < (mi.Mesh?.GetSurfaceCount() ?? 0); i++)
                if (mi.Mesh.SurfaceGetMaterial(i) is BaseMaterial3D m && colors.TryGetValue(m.ResourceName, out var col))
                {
                    if (!_recolored.TryGetValue((id, m.ResourceName), out var copy))
                    {
                        var dup = (BaseMaterial3D)m.Duplicate();
                        dup.AlbedoColor = col;
                        _recolored[(id, m.ResourceName)] = copy = dup;
                    }
                    mi.SetSurfaceOverrideMaterial(i, copy);
                }
    }

    static readonly Dictionary<Mesh, Mesh> _cut = new();

    /// <summary>Look.CutBelowZ: slices every triangle at the plane z = h (the mesh's own units) and keeps what is above,
    /// so long triangles (a pole from the ground to the top) keep their upper part.</summary>
    static void CutAll(Node root, float? h)
    {
        if (h is not float z0) return;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().ToList())
        {
            if (mi.Mesh is not ArrayMesh am) continue;
            if (!_cut.TryGetValue(am, out var cut))
            {
                var outMesh = new ArrayMesh();
                for (int sIdx = 0; sIdx < am.GetSurfaceCount(); sIdx++)
                {
                    var mdt = new MeshDataTool();
                    if (am.SurfaceGetPrimitiveType(sIdx) != Mesh.PrimitiveType.Triangles || mdt.CreateFromSurface(am, sIdx) != Error.Ok) continue;
                    var st = new SurfaceTool();
                    st.Begin(Mesh.PrimitiveType.Triangles);
                    int kept = 0;
                    for (int f = 0; f < mdt.GetFaceCount(); f++)
                    {
                        var poly = new List<(Vector3 P, Vector3 N, Vector2 U)>();
                        var tri = new int[] { mdt.GetFaceVertex(f, 0), mdt.GetFaceVertex(f, 1), mdt.GetFaceVertex(f, 2) };
                        for (int k = 0; k < 3; k++)
                        {   // Sutherland-Hodgman against z >= z0
                            int a = tri[k], b = tri[(k + 1) % 3];
                            var (pa, pb) = (mdt.GetVertex(a), mdt.GetVertex(b));
                            bool ina = pa.Z >= z0, inb = pb.Z >= z0;
                            if (ina) poly.Add((pa, mdt.GetVertexNormal(a), mdt.GetVertexUV(a)));
                            if (ina != inb)
                            {
                                float t = (z0 - pa.Z) / (pb.Z - pa.Z);
                                poly.Add((pa.Lerp(pb, t), mdt.GetVertexNormal(a).Lerp(mdt.GetVertexNormal(b), t).Normalized(), mdt.GetVertexUV(a).Lerp(mdt.GetVertexUV(b), t)));
                            }
                        }
                        for (int k = 1; k + 1 < poly.Count; k++)
                            foreach (var q in new[] { poly[0], poly[k], poly[k + 1] }) { st.SetNormal(q.N); st.SetUV(q.U); st.AddVertex(q.P); }
                        if (poly.Count >= 3) kept++;
                    }
                    if (kept == 0) continue;
                    st.SetMaterial(am.SurfaceGetMaterial(sIdx));
                    st.Commit(outMesh);
                }
                cut = outMesh.GetSurfaceCount() > 0 ? outMesh : null;
                _cut[am] = cut;
            }
            if (cut == null) { mi.GetParent().RemoveChild(mi); mi.Free(); }
            else mi.Mesh = cut;
        }
    }

    static readonly Dictionary<Mesh, Mesh> _clipped = new();

    /// <summary>Look.Clip: keeps only the triangles whose three corners pass (in the mesh's own units); a mesh left empty
    /// goes. Clipped meshes are made once and shared.</summary>
    static void ClipAll(Node root, System.Func<Vector3, bool> keep, System.Func<Aabb, bool> skip = null)
    {
        if (keep == null) return;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().ToList())
        {
            if (mi.Mesh is not ArrayMesh am) continue;
            if (skip != null && skip(am.GetAabb())) continue;   // the morphed meshes are left whole
            if (!_clipped.TryGetValue(am, out var cut))
            {
                var outMesh = new ArrayMesh();
                for (int sIdx = 0; sIdx < am.GetSurfaceCount(); sIdx++)
                {
                    var mdt = new MeshDataTool();
                    if (mdt.CreateFromSurface(am, sIdx) != Error.Ok) continue;
                    var st = new SurfaceTool();
                    st.Begin(Mesh.PrimitiveType.Triangles);
                    int kept = 0;
                    for (int f = 0; f < mdt.GetFaceCount(); f++)
                    {
                        int a = mdt.GetFaceVertex(f, 0), b = mdt.GetFaceVertex(f, 1), c = mdt.GetFaceVertex(f, 2);
                        if (!keep(mdt.GetVertex(a)) || !keep(mdt.GetVertex(b)) || !keep(mdt.GetVertex(c))) continue;
                        foreach (int v in new[] { a, b, c })
                        {
                            st.SetNormal(mdt.GetVertexNormal(v));
                            st.SetUV(mdt.GetVertexUV(v));
                            st.AddVertex(mdt.GetVertex(v));
                        }
                        kept++;
                    }
                    if (kept == 0) continue;
                    st.SetMaterial(am.SurfaceGetMaterial(sIdx));
                    st.Commit(outMesh);
                }
                cut = outMesh.GetSurfaceCount() > 0 ? outMesh : null;
                _clipped[am] = cut;
            }
            if (cut == null) { mi.GetParent().RemoveChild(mi); mi.Free(); }
            else mi.Mesh = cut;
        }
    }

    /// <summary>Look.Keep: removes the meshes whose own box (in the file's units) does not pass.</summary>
    static void KeepOnly(Node root, System.Func<Aabb, bool> keep)
    {
        if (keep == null) return;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().ToList())
            if (mi.Mesh == null || !keep(mi.Mesh.GetAabb())) { mi.GetParent().RemoveChild(mi); mi.Free(); }
    }

    /// <summary>Removes the model nodes whose name contains `name` (Look.Hide).</summary>
    static void Strip(Node n, string name)
    {
        if (name == null) return;
        foreach (var ch in n.GetChildren())
        {
            if (ch.Name.ToString().Contains(name)) { n.RemoveChild(ch); ch.Free(); }
            else Strip(ch, name);
        }
    }

    /// <summary>A turn given as where model axes go, e.g. "x>+Y z>-X": the model's x points up, its z to the back (-X);
    /// the third axis follows (right-handed). World axes are Godot local: X front (green), Y up, Z right (+Y in Unreal, blue).</summary>
    static Basis AxisMap(string spec)
    {
        var cols = new Vector3?[3];
        foreach (var part in spec.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
        {
            int from = part[0] - 'x';
            var to = part[3] switch { 'X' => Vector3.Right, 'Y' => Vector3.Up, _ => Vector3.Back };
            cols[from] = part[2] == '-' ? -to : to;
        }
        if (cols[0] == null) cols[0] = cols[1]!.Value.Cross(cols[2]!.Value);
        else if (cols[1] == null) cols[1] = cols[2]!.Value.Cross(cols[0]!.Value);
        else if (cols[2] == null) cols[2] = cols[0]!.Value.Cross(cols[1]!.Value);
        return new Basis(cols[0]!.Value, cols[1]!.Value, cols[2]!.Value);
    }

    /// <summary>Once per model (the meshes and materials are shared by every copy): recolours from the review notes
    /// (Tint), vertex colours where the mesh has them (Polyfork models keep their colours there; Godot's material ignored
    /// them: white pallets, cone, barn), paint colourless models, and tone pure untextured white down so its shading shows.</summary>
    static void FixMaterials(Node n, string id)
    {
        if (n is MeshInstance3D mi && mi.Mesh is ArrayMesh am)
            for (int s = 0; s < am.GetSurfaceCount(); s++)
            {
                if (am.SurfaceGetMaterial(s) is not StandardMaterial3D m) continue;
                bool vc = (am.SurfaceGetFormat(s) & Mesh.ArrayFormat.FormatColor) != 0;
                if (LookOf(id).Tint is Color tint) { m.AlbedoColor = tint; if (vc) m.VertexColorUseAsAlbedo = true; continue; }
                if (vc) m.VertexColorUseAsAlbedo = true;
                else if (m.AlbedoTexture == null && m.AlbedoColor.R > 0.95f && m.AlbedoColor.G > 0.95f && m.AlbedoColor.B > 0.95f)
                    m.AlbedoColor = LookOf(id).Paint ?? new Color(0.86f, 0.86f, 0.84f);
            }
        foreach (var ch in n.GetChildren()) FixMaterials(ch, id);
    }

    static IEnumerable<Vector3> Corners(Aabb a)
    {
        for (int i = 0; i < 8; i++) yield return a.Position + new Vector3((i & 1) != 0 ? a.Size.X : 0, (i & 2) != 0 ? a.Size.Y : 0, (i & 4) != 0 ? a.Size.Z : 0);
    }

    /// <summary>The 90°-step turn whose turned model box best matches the target box's proportions (log-ratio error after
    /// the uniform fit). Upright models stay upright (only turned about the vertical); a model is laid down only when its
    /// height-to-width ratio is more than 3x off the box's (wrench, copper pipe, rake, squeegee: modelled standing, the
    /// game's lie flat). Comparing the error alone tipped the bulldozer, bucket and Barn 6 over.</summary>
    static Basis BestTurn(Vector3 m, Vector3 box, bool allowTip = true)
    {
        float Aspect(Vector3 v) => Mathf.Max(v.Y, 1e-4f) / Mathf.Max(Mathf.Max(v.X, v.Z), 1e-4f);
        bool mayTip = allowTip && Mathf.Abs(Mathf.Log(Aspect(m) / Aspect(box))) > Mathf.Log(3f);
        Basis best = Basis.Identity; float bestErr = float.MaxValue;
        int[][] perms = { new[] { 0, 1, 2 }, new[] { 2, 1, 0 }, new[] { 1, 0, 2 }, new[] { 0, 2, 1 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 } };
        foreach (var pm in perms)
        {
            if (pm[1] != 1 && !mayTip) continue;
            // model axis j ends up along world axis pm[j]
            var cols = new Vector3[3];
            for (int j = 0; j < 3; j++) cols[j] = pm[j] == 0 ? Vector3.Right : pm[j] == 1 ? Vector3.Up : Vector3.Back;
            var bs = new Basis(cols[0], cols[1], cols[2]);
            if (bs.Determinant() < 0)
            {   // a mirror: flip one model axis that ends up lying (its box size is the same either way)
                int j = pm[0] != 1 ? 0 : 2;
                cols[j] = -cols[j];
                bs = new Basis(cols[0], cols[1], cols[2]);
            }
            var t = new Vector3();
            for (int j = 0; j < 3; j++) t[pm[j]] = m[j];
            float k = new[] { box.X / t.X, box.Y / t.Y, box.Z / t.Z }.Min();
            float err = 0;
            for (int i = 0; i < 3; i++) err += Mathf.Abs(Mathf.Log(Mathf.Max(t[i] * k, 1e-4f) / Mathf.Max(box[i], 1e-4f)));
            if (err < bestErr - 1e-4f) { bestErr = err; best = bs; }
        }
        return best;
    }

    static void SetRange(Node n, float end)
    {
        if (n is GeometryInstance3D g) { g.VisibilityRangeEnd = end; g.VisibilityRangeEndMargin = 10; g.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self; }
        foreach (var ch in n.GetChildren()) SetRange(ch, end);
    }

    /// <summary>The model's box under transform `t`: from the meshes' boxes, or from every vertex when `exact` (a model
    /// turned at a slant, whose turned mesh boxes would be too big).</summary>
    static Aabb Bounds(Node n, Transform3D t, bool exact = false)
    {
        var box = new Aabb(); bool any = false;
        void Add(Aabb b) { box = any ? box.Merge(b) : b; any = true; }
        void Walk(Node node, Transform3D tr)
        {
            if (node is Node3D n3) tr = tr * n3.Transform;
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                if (!exact) Add(tr * mi.Mesh.GetAabb());
                else for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    foreach (var v in mi.Mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                        Add(new Aabb(tr * v, Vector3.Zero));
            }
            foreach (var ch in node.GetChildren()) Walk(ch, tr);
        }
        Walk(n, t);
        return box;
    }
}
