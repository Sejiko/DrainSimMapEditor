using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Draws the placed objects (lookalike shapes in their material's colour), gives each a collider on its own physics layer
/// for picking, outlines the selection, and shows the "ghost" of the prefab in hand.
/// </summary>
public partial class ObjectLayer : Node3D
{
    /// <summary>Physics layer of placed objects (layer 1 = ground and dirt).</summary>
    public const uint PickLayer = 1u << 1;
    /// <summary>What the walker (F) bumps into: every piece's collider, for stairs a slope over the steps instead of their box.</summary>
    public const uint WalkLayer = 1u << 2;


    public readonly List<PlacedObject> Objects = new();
    public readonly HashSet<PlacedObject> Selected = new();
    /// <summary>One drawn object: its node, the look it was built for, its pick colliders and meshes (for the glow).</summary>
    sealed class Entry
    {
        public Node3D Node; public string Key; public Rid[] Bodies; public uint[] Layers; public GeometryInstance3D[] Geometry; public int Glow; public bool Ghosted;
        public Vector3 BuiltSize;   // the size the node was built at (ResizeLive stretches it to the object's size)
    }
    readonly Dictionary<PlacedObject, Entry> _nodes = new();
    readonly Dictionary<Rid, PlacedObject> _byBody = new();
    Node3D _ghost;

    /// <summary>While a scale drag runs: an object whose size alone changed is stretched (its node scaled), not built
    /// again; every drag step reloaded the whole model. The drag's end rebuilds it at its new size.</summary>
    public bool ResizeLive;

    /// <summary>Everything Build reads apart from the position and turn: objects with the same key look the same.</summary>
    static string LookKey(PlacedObject o) => LookKey(o, o.Size);
    static string LookKey(PlacedObject o, Vector3 size) =>
        $"{o.PrefabId}|{size}|{o.Material}|{o.Text}|{o.BlocksWater}|{BoxMarkers}|{(o.Settings == null ? "" : string.Join(",", o.Settings.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)))}";

    /// <summary>Goes up whenever objects, their look, the selection or the hover may have changed: what is drawn from
    /// them (midpoint dots) is built again only then.</summary>
    public int Version { get; private set; }
    /// <summary>Goes up when objects were added, removed, moved or resized (not on hover or selection): what is worked
    /// out from their shapes (the water blockers, a pool's overflow) is worked out again only then.</summary>
    public int ShapeVersion { get; private set; }

    /// <summary>Bring the drawn objects in line with Objects: unchanged ones are only moved, nodes of removed objects are
    /// reused for new objects that look the same (undo restores copies), and only the rest is built. A full rebuild of every
    /// model on each click was slow on maps with many models.</summary>
    public void Rebuild()
    {
        Version++; ShapeVersion++;
        var live = new HashSet<PlacedObject>(Objects);
        Selected.RemoveWhere(o => !live.Contains(o) && o is not TerrainProxy);   // dirt / water boxes are not in Objects
        var spare = new Dictionary<string, Stack<Entry>>();
        void Spare(PlacedObject o, Entry e)
        {
            _nodes.Remove(o);
            foreach (var r in e.Bodies) _byBody.Remove(r);
            if (!spare.TryGetValue(e.Key, out var st)) spare[e.Key] = st = new Stack<Entry>();
            st.Push(e);
        }
        foreach (var (o, e) in _nodes.ToList())
            if (!live.Contains(o) || e.Key != LookKey(o)) Spare(o, e);
        Paks.PakLibrary.Preload(Objects.Where(o => Paks.PakLibrary.IsPakId(o.PrefabId) && !_nodes.ContainsKey(o)).Select(o => o.PrefabId));
        foreach (var o in Objects)
        {
            if (_nodes.TryGetValue(o, out var e)) { e.Node.Transform = o.GodotTransform(); continue; }
            if (spare.TryGetValue(LookKey(o), out var st) && st.Count > 0)
            {
                e = st.Pop();
                e.Node.Transform = o.GodotTransform();
                _nodes[o] = e;
                foreach (var r in e.Bodies) _byBody[r] = o;
            }
            else Add(o);
        }
        foreach (var st in spare.Values) foreach (var e in st) e.Node.QueueFree();
        foreach (var k in _partBoxes.Keys.Where(k => !live.Contains(k)).ToList()) _partBoxes.Remove(k);
        foreach (var o in Objects) { ApplyGlow(o); ApplyHidden(o); }
    }

    static readonly StringName LayersMeta = "layers_shown";
    /// <summary>Hidden objects: only a faint see-through shape with a light outline (so you still see where they are), no
    /// shadow, and their colliders off (picking and the ground ray pass through).</summary>
    void ApplyHidden(PlacedObject o)
    {
        if (!_nodes.TryGetValue(o, out var e)) return;
        if (e.Ghosted != o.Hidden)
        {
            e.Ghosted = o.Hidden;
            foreach (var g in e.Geometry)
            {
                if (!IsInstanceValid(g)) continue;
                g.Transparency = o.Hidden ? 0.97f : 0f;
                g.CastShadow = o.Hidden ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
                // out of pictures too: the ghost shows only in the editor's own view
                if (o.Hidden) { g.SetMeta(LayersMeta, g.Layers); g.Layers = DirtAreas.EditorOnlyLayer; }
                else if (g.HasMeta(LayersMeta)) { g.Layers = g.GetMeta(LayersMeta).AsUInt32(); g.RemoveMeta(LayersMeta); }
            }
            for (int i = 0; i < e.Bodies.Length; i++) PhysicsServer3D.BodySetCollisionLayer(e.Bodies[i], o.Hidden ? 0 : e.Layers[i]);
        }
        ApplyGlow(o);
    }

    /// <summary>Refresh one object after it moved or changed (rebuilt only when its look changed).</summary>
    public void Refresh(PlacedObject o)
    {
        Version++;
        if (_nodes.ContainsKey(o)) ShapeVersion++;   // a placed object (a dirt / water box being dragged is none)
        if (_nodes.TryGetValue(o, out var e))
        {
            if (Objects.Contains(o) && (e.Key == LookKey(o) || ResizeLive && e.Key == LookKey(o, e.BuiltSize)))
            { Show(o, e); ApplyGlow(o); ApplyHidden(o); return; }
            _nodes.Remove(o);
            foreach (var r in e.Bodies) _byBody.Remove(r);
            e.Node.QueueFree();
        }
        if (Objects.Contains(o)) { Add(o); ApplyGlow(o); ApplyHidden(o); }
    }

    void Add(PlacedObject o)
    {
        var node = Build(o, ghost: false, false);
        AddChild(node);
        var bodies = node.FindChildren("*", "StaticBody3D", true, false).Cast<StaticBody3D>().ToList();
        var e = new Entry
        {
            Node = node, Key = LookKey(o), BuiltSize = o.Size,
            Bodies = bodies.Select(b => b.GetRid()).ToArray(), Layers = bodies.Select(b => b.CollisionLayer).ToArray(),
            Geometry = node.FindChildren("*", nameof(GeometryInstance3D), true, false).Cast<GeometryInstance3D>().Where(g => !g.HasMeta(WaterMark)).ToArray(),
        };
        _nodes[o] = e;
        foreach (var r in e.Bodies) _byBody[r] = o;
    }

    /// <summary>Tests: the node drawing an object (null when it has none).</summary>
    public Node3D NodeOf(PlacedObject o) => _nodes.TryGetValue(o, out var e) ? e.Node : null;

    int _intersectionsVersion = -1;

    /// <summary>Move an object's visuals without rebuilding (its colliders are children and follow).</summary>
    /// <summary>`drawnOff`: drawn that far (Unreal) from where it is, while it glides there.</summary>
    public void UpdateTransform(PlacedObject o, Vector3 drawnOff = default)
    {
        Version++;
        if (_nodes.TryGetValue(o, out var e)) { ShapeVersion++; Show(o, e); if (drawnOff != default) e.Node.Position += new Vector3(drawnOff.X, drawnOff.Z, drawnOff.Y) / 100; }
    }

    /// <summary>Something about the objects' shapes changed that Refresh / Rebuild did not see (a setting such as
    /// "Blocks water"): what is worked out from the shapes is worked out again.</summary>
    public void ShapeChanged() { Version++; ShapeVersion++; }

    void Show(PlacedObject o, Entry e)
    {
        var t = o.GodotTransform();
        if (o.Size != e.BuiltSize && e.BuiltSize.X > 0 && e.BuiltSize.Y > 0 && e.BuiltSize.Z > 0)
        {   // stretched (ResizeLive): the node's own axes are Unreal X, Z, Y
            var r = new Vector3(o.Size.X / e.BuiltSize.X, o.Size.Z / e.BuiltSize.Z, o.Size.Y / e.BuiltSize.Y);
            t.Basis *= Basis.FromScale(r);
        }
        e.Node.Transform = t;
    }

    /// <summary>The object of a collider, locked ones included (E opens a locked object's settings, read only).</summary>
    public PlacedObject AnyObjectOf(Rid body) => _byBody.TryGetValue(body, out var o) ? o : null;
    public PlacedObject ObjectOf(Rid body) => _byBody.TryGetValue(body, out var o) && !o.Hidden && !o.Locked ? o : null;

    public Rid[] BodiesOf(IEnumerable<PlacedObject> objects) =>
        objects.Where(_nodes.ContainsKey).SelectMany(o => _nodes[o].Bodies).ToArray();

    public void SetSelection(IEnumerable<PlacedObject> objects)
    {
        Version++;
        var before = Selected.ToList();
        Selected.Clear();
        foreach (var o in objects) Selected.Add(o);
        foreach (var o in before.Concat(Selected).Distinct().ToList()) ApplyGlow(o);
    }

    /// <summary>Selection / hover: a glowing green outline around the object (a grown back-face shell drawn over its own
    /// materials, no rebuild). Hover: thinner and dimmer. A tint over the whole object was hard to see on light pieces.</summary>
    static readonly Material[] GlowOverlays = { null, Outline(0.018f, new Color(0.35f, 0.85f, 0.45f)), Outline(0.035f, new Color(0.45f, 1.6f, 0.55f)),
                                                    Outline(0.015f, new Color(0.75f, 0.78f, 0.8f)) };
    /// <summary>The shell grows along the direction from the mesh's own origin (a smooth function of the position), not
    /// along the normals: boxes have split normals at their edges, and growing along those opened gaps at every corner.</summary>
    static ShaderMaterial Outline(float width, Color c)
    {
        var m = new ShaderMaterial { Shader = _outlineShader ??= new Shader { Code = @"
shader_type spatial;
render_mode unshaded, cull_front, depth_draw_opaque;
uniform vec3 ink;   // above 1 in green: the editor's glow picks it up
uniform float width = 0.03;
void vertex() {
    float scale = max(length(MODEL_MATRIX[0].xyz), 1e-4);   // metres in the world, whatever the model's scale
    vec3 dir = length(VERTEX) > 1e-5 ? normalize(VERTEX) : NORMAL;
    VERTEX += dir * width / scale;   // continuous in the position: no gaps at hard edges
}
void fragment() { if ((CAMERA_VISIBLE_LAYERS & 2u) == 0u) discard; ALBEDO = ink.rgb; }   // not in pictures: DirtAreas.EditorOnlyLayer
" } };
        m.SetShaderParameter("ink", new Vector3(c.R, c.G, c.B));
        m.SetShaderParameter("width", width);
        return m;
    }
    static Shader _outlineShader;

    /// <summary>Selection / hover on box parts (walls, floors, blocks): the outline drawn on the box's own edges, about 2.5 px
    /// wide, on its visible faces only. The grown shell stuck out 2-4 cm past the piece, so two flush walls looked offset
    /// where they meet (product owner's test map).</summary>
    static readonly Material[] EdgeOverlays = { null, Edges(new Color(1f, 0.5f, 0.05f), 5f), Edges(new Color(1.6f, 0.85f, 0.15f), 7f),
                                                    Edges(new Color(0.75f, 0.78f, 0.8f), 3f) };
    static ShaderMaterial Edges(Color c, float px)
    {
        var m = new ShaderMaterial { Shader = _edgeShader ??= new Shader { Code = @"
shader_type spatial;
render_mode unshaded, depth_draw_never, depth_test_disabled, cull_back, blend_mix;
instance uniform vec3 half_size = vec3(0.5);   // the BoxMesh's half size (m), set per part
uniform vec3 ink;
uniform float px = 2.5;
// boxes the selection cuts into (world -> box rows, half sizes in m): their crossing is drawn in yellow
uniform int oth_n = 0;
uniform vec4 oth_r0[16]; uniform vec4 oth_r1[16]; uniform vec4 oth_r2[16]; uniform vec3 oth_half[16];
// boxes touching or cutting into the outlined ones (same layout): an edge whose face lies against one, or inside one, is
// not drawn (two flush walls showed a line where they meet)
uniform int nb_n = 0;
uniform vec4 nb_r0[24]; uniform vec4 nb_r1[24]; uniform vec4 nb_r2[24]; uniform vec3 nb_half[24];
// 1: that neighbour is outlined too (selected with this one): only against those is an edge a seam left out (PO: the
// border of a selected wall stopped where an unselected wall stood against it)
uniform float nb_own[24];
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
varying vec3 lp;
void vertex() {
    lp = VERTEX;
    // drawn slightly towards the camera (0.4 % of the distance, at least 5 mm): no z-fighting with a block it is flush
    // with or cuts into
    vec4 v = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
    v.xyz *= 1.0 - max(0.004, 0.005 / max(length(v.xyz), 0.01));
    POSITION = PROJECTION_MATRIX * v;
}
float nb_sd(vec3 wp) {   // signed distance (m) to the nearest neighbour box, below 0 inside it
    float sd = 1e9;
    for (int i = 0; i < nb_n; i++) {
        vec4 h = vec4(wp, 1.0);
        vec3 q = abs(vec3(dot(nb_r0[i], h), dot(nb_r1[i], h), dot(nb_r2[i], h))) - nb_half[i];
        sd = min(sd, length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0));
    }
    return sd;
}
float box_sd(int i, vec3 wp) {
    vec4 h = vec4(wp, 1.0);
    vec3 q = abs(vec3(dot(nb_r0[i], h), dot(nb_r1[i], h), dot(nb_r2[i], h))) - nb_half[i];
    return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
}
// seen through: the point lies inside a neighbour and what hides it is that neighbour's own surface (not another block
// in front of it)
bool through_neighbour(vec3 wp, vec3 hider) {
    for (int i = 0; i < nb_n; i++)
        if (box_sd(i, wp) < -0.003 && box_sd(i, hider) < 0.02) return true;
    return false;
}
bool in_neighbour(vec3 wp) {
    for (int i = 0; i < nb_n; i++) {
        vec4 h = vec4(wp, 1.0);
        vec3 q = abs(vec3(dot(nb_r0[i], h), dot(nb_r1[i], h), dot(nb_r2[i], h))) - nb_half[i];
        if (max(q.x, max(q.y, q.z)) < -0.003) return true;   // over 3 mm inside: a gap up to 7 mm still counts as touching
    }
    return false;
}
bool in_own_neighbour(vec3 wp) {
    for (int i = 0; i < nb_n; i++) {
        if (nb_own[i] < 0.5) continue;
        vec4 h = vec4(wp, 1.0);
        vec3 q = abs(vec3(dot(nb_r0[i], h), dot(nb_r1[i], h), dot(nb_r2[i], h))) - nb_half[i];
        if (max(q.x, max(q.y, q.z)) < -0.003) return true;
    }
    return false;
}
int smallest(vec3 d) { return d.x <= d.y && d.x <= d.z ? 0 : d.y <= d.z ? 1 : 2; }
void intersections(vec3 wp, vec3 wn, float own_edge, float pxm, inout vec3 col, inout float alpha) {
    for (int i = 0; i < oth_n; i++) {
        vec4 h = vec4(wp, 1.0);
        vec3 p = vec3(dot(oth_r0[i], h), dot(oth_r1[i], h), dot(oth_r2[i], h));
        vec3 q = abs(p) - oth_half[i];
        float sd = length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
        float dist = abs(sd);
        // the face lies in a face of the other block (same height tops): only the overlap's outline, not the whole patch
        // (a filled patch z-fights)
        int fa2 = q.x >= q.y && q.x >= q.z ? 0 : q.y >= q.z ? 1 : 2;
        vec3 ax = vec3(oth_r0[i][fa2], oth_r1[i][fa2], oth_r2[i][fa2]);
        vec3 q2 = q; q2[fa2] = -1e9;
        float s2 = max(q2.x, max(q2.y, q2.z));   // signed: inside the other block's face outline below 0
        // metres per pixel from the signed distances: smooth across the line (the gradient of abs() cancels out between
        // the pixels on either side, and the line's middle came out as dark dots)
        float g1 = max(length(vec2(dFdx(sd), dFdy(sd))), 1e-6), g2 = max(length(vec2(dFdx(s2), dFdy(s2))), 1e-6);
        float dpx = dist / g1;
        if (abs(dot(ax, wn)) > 0.999) dpx = max(dpx, min(abs(s2) / g2, own_edge / g1));
        // in pixels across the line (the distance's own screen gradient): the same width at any angle and distance (pxm,
        // the pixel size along the face, made them wide at grazing views)
        float hw = px * 0.5;   // both sides of the crossing: px pixels in all
        float a = 1.0 - smoothstep(hw - 0.5, hw + 0.5, dpx);
        if (a > alpha || a > 0.0) {
            float rim = smoothstep(hw * 0.5, hw * 0.8, dpx);
            col = mix(vec3(1.0), vec3(0.08), rim);   // white (was yellow)
            alpha = max(alpha, a);
        }
    }
}
// One edge of this face (the face across it is on axis ea): its line's cover a, width w (m), distance e (m) and whether
// the face across draws the other half. Both edges of a face are worked out and the stronger kept (PO: next to a seam
// between two selected pieces the nearest edge was the seam, left out, and the long edge beside it had a gap; on a
// narrow face each edge only got half the face).
void edge_line(int ea, int fa, vec3 d, vec3 ddx, vec3 ddy, float pxm, mat4 model, mat4 view, mat4 proj, mat4 invproj,
               out float a, out float w, out float e, out bool seen) {
    e = d[ea];
    float pxe = max(length(vec2(ddx[ea], ddy[ea])), 1e-5);   // metres per pixel across this edge
    vec3 q = lp; q[ea] = sign(lp[ea]) * half_size[ea]; q[fa] -= sign(lp[fa]) * min(pxm * 3.0, half_size[fa]);
    vec3 nrm = vec3(0.0); nrm[ea] = sign(lp[ea]);
    vec4 qv = view * model * vec4(q, 1.0);
    vec3 nv = normalize((view * model * vec4(nrm, 0.0)).xyz);
    vec3 ep = lp; ep[ea] = sign(lp[ea]) * half_size[ea]; ep[fa] = sign(lp[fa]) * half_size[fa];
    vec3 wep = (model * vec4(ep, 1.0)).xyz;
    float edge_sd = nb_n > 0 ? nb_sd(wep) : 1e9;
    seen = dot(nv, -qv.xyz) > 0.0;
    if (seen && edge_sd >= -0.012) {
        vec4 cp = proj * qv; vec2 uv = cp.xy / cp.w * 0.5 + 0.5;
        float raw = texture(depth_tex, uv).r;
        vec4 vp = invproj * vec4(uv * 2.0 - 1.0, raw, 1.0);
        float sceneZ = vp.z / vp.w;
        seen = sceneZ <= qv.z + max(0.02, pxm * 4.0);   // nothing in front of the point across the edge
    }
    w = px * pxe * (seen ? 0.5 : 1.0);   // px pixels wide everywhere
    a = 1.0 - smoothstep(w - pxe * 0.5, w + pxe * 0.5, e);
    if (a > 0.0 && nb_n > 0) {
        // 1 cm outside each of the edge's two faces: inside another outlined piece there, the edge is a seam between them
        vec3 nf = vec3(0.0); nf[fa] = sign(lp[fa]);
        vec3 ne = vec3(0.0); ne[ea] = sign(lp[ea]);
        vec3 wnf = normalize((model * vec4(nf, 0.0)).xyz), wne = normalize((model * vec4(ne, 0.0)).xyz);
        if ((in_own_neighbour(wep + (wne - wnf) * 0.01) || in_own_neighbour(wep + (wnf - wne) * 0.01)) && edge_sd > -0.012) a = 0.0;
    }
}
void fragment() {
    if ((CAMERA_VISIBLE_LAYERS & 2u) == 0u) discard;   // not in pictures (UX round 6): DirtAreas.EditorOnlyLayer
    vec3 d = half_size - abs(lp);
    int fa = smallest(d);                            // this face's axis
    int k1 = fa == 0 ? 1 : 0, k2 = fa == 2 ? 1 : 2;  // the axes of the faces across its edges
    vec3 ddx = dFdx(lp), ddy = dFdy(lp);
    float pxm = max(length(abs(ddx) + abs(ddy)) * 0.7071, 1e-5);   // metres per pixel here
    float a1, w1, e1; bool s1; float a2, w2, e2; bool s2;
    edge_line(k1, fa, d, ddx, ddy, pxm, MODEL_MATRIX, VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, a1, w1, e1, s1);
    edge_line(k2, fa, d, ddx, ddy, pxm, MODEL_MATRIX, VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, a2, w2, e2, s2);
    bool first = a1 >= a2;
    float a = first ? a1 : a2, w = first ? w1 : w2, e = first ? e1 : e2; bool seen = first ? s1 : s2;
    vec3 yc = vec3(0.0); float ya = 0.0;
    if (oth_n > 0) { vec3 on = vec3(0.0); on[fa] = sign(lp[fa]);
        intersections((MODEL_MATRIX * vec4(lp, 1.0)).xyz, normalize((MODEL_MATRIX * vec4(on, 0.0)).xyz), min(e1, e2), pxm, yc, ya); }
    if (a <= 0.0 && ya <= 0.0) discard;
    // own depth test (the line sits a little in front of its face, like the old 0.4 % pull): hidden lines are dropped,
    // except the box's own edges inside a block it reaches into: those show through that block, fainter (
    // the part of a wall inside another block had no outline)
    float xray = 1.0;
    {
        float raw = texture(depth_tex, SCREEN_UV).r;
        vec4 svp = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
        float sceneZ = svp.z / svp.w;
        if (sceneZ > VERTEX.z + max(0.02, -VERTEX.z * 0.006)) {
            vec3 hider = (INV_VIEW_MATRIX * vec4(svp.xyz / svp.w, 1.0)).xyz;
            if (a > 0.0 && nb_n > 0 && through_neighbour((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, hider)) { xray = 0.6; ya = 0.0; }
            else discard;
        }
    }
    // high contrast: a bright core with a dark rim (readable on light and dark walls)
    float rim = seen ? smoothstep(w * 0.45, w * 0.75, e) : smoothstep(w * 0.55, w * 0.8, e) + (1.0 - smoothstep(w * 0.0, w * 0.2, e)) * 0.0;
    ALBEDO = ya > 0.0 ? yc : mix(xray < 1.0 ? vec3(1.0) : ink, vec3(0.02, 0.08, 0.03), rim);   // seen through a block: white
    ALPHA = max(a, ya) * xray;
}
" } };
        m.SetShaderParameter("ink", new Vector3(c.R, c.G, c.B));
        m.SetShaderParameter("px", px);
        return m;
    }
    static Shader _edgeShader;

    /// <summary>An object's box parts in the world (AABB, transform, half size), kept until it moves or is rebuilt: the
    /// crossing and seam scans read every object's parts on each change of the selection or hover and while dragging,
    /// ~9 ms a frame through the engine on a map with 382 objects (PO: dragging walls lagged).</summary>
    readonly Dictionary<PlacedObject, (int Sig, List<(Aabb Box, Transform3D T, Vector3 Half)> Parts)> _partBoxes = new();
    List<(Aabb Box, Transform3D T, Vector3 Half)> PartBoxes(PlacedObject o, Entry e)
    {
        int sig = System.HashCode.Combine(o.Position, o.Size, o.Yaw, o.Pitch, o.Roll, e.Node.GetHashCode(), e.Geometry.Length, e.BuiltSize);
        if (_partBoxes.TryGetValue(o, out var c) && c.Sig == sig) return c.Parts;
        var parts = new List<(Aabb, Transform3D, Vector3)>();
        foreach (var g in e.Geometry)
            if (g is MeshInstance3D { Mesh: BoxMesh bm } mi && IsInstanceValid(mi) && mi.IsVisibleInTree())
            {
                var t = mi.GlobalTransform;
                parts.Add((t * mi.GetAabb(), t, bm.Size / 2 * t.Basis.Scale));
            }
        _partBoxes[o] = (sig, parts);
        return parts;
    }
    static void AddBox(Transform3D t, Vector3 half, List<Vector4> r0, List<Vector4> r1, List<Vector4> r2, List<Vector3> hs)
    {
        var inv = new Transform3D(t.Basis.Orthonormalized(), t.Origin).AffineInverse();
        r0.Add(new Vector4(inv.Basis.Row0.X, inv.Basis.Row0.Y, inv.Basis.Row0.Z, inv.Origin.X));
        r1.Add(new Vector4(inv.Basis.Row1.X, inv.Basis.Row1.Y, inv.Basis.Row1.Z, inv.Origin.Y));
        r2.Add(new Vector4(inv.Basis.Row2.X, inv.Basis.Row2.Y, inv.Basis.Row2.Z, inv.Origin.Z));
        hs.Add(half);
    }

    /// <summary>White crossing lines (were yellow): the box parts of unselected objects the selection really cuts into (overlap over 2 cm
    /// on every axis, so flush neighbours don't count). Called every frame while something is selected.</summary>
    public void UpdateIntersections()
    {
        // worked out again only when objects, selection or hover changed (it uploaded the arrays every frame)
        if (_intersectionsVersion == Version) return;
        _intersectionsVersion = Version;
        Neighbours((ShaderMaterial)EdgeOverlays[2], Selected);
        Neighbours((ShaderMaterial)EdgeOverlays[1], _hover != null && !Selected.Contains(_hover) ? new[] { _hover } : System.Array.Empty<PlacedObject>());
        var mat = (ShaderMaterial)EdgeOverlays[2];
        var sel = new List<Aabb>();
        foreach (var o in Selected) if (_nodes.TryGetValue(o, out var e)) foreach (var p in PartBoxes(o, e)) sel.Add(p.Box);
        var r0 = new List<Vector4>(); var r1 = new List<Vector4>(); var r2 = new List<Vector4>(); var hs = new List<Vector3>();
        if (sel.Count > 0)
        {
            var all = sel[0]; foreach (var b in sel) all = all.Merge(b);
            foreach (var (o, e) in _nodes)
            {
                if (r0.Count >= 16) break;
                if (Selected.Contains(o) || o.Hidden) continue;
                foreach (var p in PartBoxes(o, e))
                {
                    if (r0.Count >= 16 || !all.Intersects(p.Box)) continue;
                    bool cuts = sel.Any(s => { var i = s.Intersection(p.Box); return i.Size.X > 0.02f && i.Size.Y > 0.02f && i.Size.Z > 0.02f; });
                    if (cuts) AddBox(p.T, p.Half, r0, r1, r2, hs);
                }
            }
        }
        IntersectionCount = r0.Count;
        while (r0.Count < 16) { r0.Add(Vector4.Zero); r1.Add(Vector4.Zero); r2.Add(Vector4.Zero); hs.Add(Vector3.Zero); }
        mat.SetShaderParameter("oth_n", IntersectionCount);
        mat.SetShaderParameter("oth_r0", r0.ToArray()); mat.SetShaderParameter("oth_r1", r1.ToArray());
        mat.SetShaderParameter("oth_r2", r2.ToArray()); mat.SetShaderParameter("oth_half", hs.ToArray());
    }
    public int IntersectionCount { get; private set; }
    /// <summary>Tests: boxes the selection's outline hides its seams against.</summary>
    public int NeighbourCount { get; private set; }

    /// <summary>The box parts (of any object, the outlined ones too) touching or cutting into the outlined objects' boxes
    /// (within 1 cm), for the outline shader: it leaves out edges that lie against or inside one of them.</summary>
    readonly HashSet<ShaderMaterial> _sentNone = new();
    void Neighbours(ShaderMaterial mat, IEnumerable<PlacedObject> outlined)
    {
        var own = new List<Aabb>();
        foreach (var o in outlined) if (_nodes.TryGetValue(o, out var e)) foreach (var p in PartBoxes(o, e)) own.Add(p.Box.Grow(0.01f));
        var r0 = new List<Vector4>(); var r1 = new List<Vector4>(); var r2 = new List<Vector4>(); var hs = new List<Vector3>();
        var mine = new List<float>();
        var outlinedSet = outlined as ICollection<PlacedObject> ?? outlined.ToList();
        if (own.Count > 0)
        {
            var all = own[0]; foreach (var b in own) all = all.Merge(b);
            foreach (var (o, e) in _nodes)
            {
                if (r0.Count >= 24) break;
                if (o.Hidden) continue;
                float isOwn = outlinedSet.Contains(o) ? 1 : 0;
                foreach (var p in PartBoxes(o, e))
                {
                    if (r0.Count >= 24 || !all.Intersects(p.Box) || !own.Any(b => b.Intersects(p.Box))) continue;
                    AddBox(p.T, p.Half, r0, r1, r2, hs); mine.Add(isOwn);
                }
            }
        }
        int n = r0.Count;
        if (mat == EdgeOverlays[2]) NeighbourCount = n;
        if (n == 0 && _sentNone.Contains(mat)) return;   // nothing near, nothing to send
        if (n == 0) _sentNone.Add(mat); else _sentNone.Remove(mat);
        while (r0.Count < 24) { r0.Add(Vector4.Zero); r1.Add(Vector4.Zero); r2.Add(Vector4.Zero); hs.Add(Vector3.Zero); mine.Add(0); }
        mat.SetShaderParameter("nb_n", n); mat.SetShaderParameter("nb_own", mine.ToArray());
        mat.SetShaderParameter("nb_r0", r0.ToArray()); mat.SetShaderParameter("nb_r1", r1.ToArray());
        mat.SetShaderParameter("nb_r2", r2.ToArray()); mat.SetShaderParameter("nb_half", hs.ToArray());
    }

    void ApplyGlow(PlacedObject o)
    {
        if (!_nodes.TryGetValue(o, out var e)) return;
        int glow = Selected.Contains(o) ? 2 : o == _hover || _preview.Contains(o) ? 1 : o.Hidden || o.Locked ? 3 : 0;   // 3: hidden or locked, faint grey
        if (glow == e.Glow) return;
        e.Glow = glow;
        foreach (var g in e.Geometry)
        {
            if (!IsInstanceValid(g)) continue;
            if (g is MeshInstance3D { Mesh: BoxMesh bm })
            {   // a box part: the outline on its own edges
                g.SetInstanceShaderParameter("half_size", bm.Size / 2);
                g.MaterialOverlay = EdgeOverlays[glow];
            }
            else g.MaterialOverlay = GlowOverlays[glow];
        }
    }

    // ---------------------------------------------------------------- ghost
    public void ShowGhost(PlacedObject o, bool ok) => ShowGhosts(o == null ? null : new[] { o }, ok);

    /// <summary>Several see-through copies at once (zoop: a row of building pieces). Rebuilt only when its look changes (prefab, size, material, settings, placeable); otherwise only moved.
    /// Rebuilding on every mouse move loaded a whole model per frame (slow with the street lamps).</summary>
    public void ShowGhosts(IReadOnlyList<PlacedObject> list, bool ok)
    {
        string key = list == null || list.Count == 0 ? null
            : ok + "|" + string.Join(";", list.Select(o => $"{o.PrefabId},{o.Size},{o.Material},{(o.Settings == null ? "" : string.Join(",", o.Settings.Select(kv => kv.Key + "=" + kv.Value)))}"));
        if (key != null && key == _ghostKey && IsInstanceValid(_ghost) && _ghost.GetChildCount() == list.Count)
        {
            for (int i = 0; i < list.Count; i++) ((Node3D)_ghost.GetChild(i)).Transform = list[i].GodotTransform();
            return;
        }
        _ghost?.QueueFree();
        _ghost = null;
        _ghostKey = key;
        if (key == null) return;
        _ghost = new Node3D { Name = "Ghosts" };
        foreach (var o in list) _ghost.AddChild(Build(o, ghost: true, false, ok));
        AddChild(_ghost);
    }
    string _ghostKey;

    // ---------------------------------------------------------------- hover
    PlacedObject _hover;
    readonly HashSet<PlacedObject> _preview = new();
    /// <summary>Box select: the objects the box would take, lit like the hover while sweeping (PO: nothing showed until
    /// the button was let go).</summary>
    public void SetPreview(IEnumerable<PlacedObject> objects)
    {
        var next = objects?.ToHashSet() ?? new HashSet<PlacedObject>();
        if (next.SetEquals(_preview)) return;
        var changed = _preview.Concat(next).Distinct().ToList();
        _preview.Clear(); _preview.UnionWith(next);
        Version++;
        foreach (var o in changed) ApplyGlow(o);
    }
    public IReadOnlyCollection<PlacedObject> Preview => _preview;
    public PlacedObject Hovered => _hover;
    /// <summary>Tests: does the object's node show the hover or selection glow?</summary>
    public bool Glows(PlacedObject o) => _nodes.TryGetValue(o, out var e) && e.Glow is 1 or 2;
    /// <summary>Light glow on the object a tool would act on (under the crosshair).</summary>
    public void SetHover(PlacedObject o)
    {
        if (o == _hover) return;
        var old = _hover; _hover = o;
        if (old != o) Version++;
        if (old != null) ApplyGlow(old);
        if (o != null) ApplyGlow(o);
    }

    // ---------------------------------------------------------------- visuals
    /// <summary>The object's look alone, for the icon renderer.</summary>
    public Node3D BuildLook(PlacedObject o) => Build(o, false, false);

    /// <summary>Materials shared by all objects that use them (built once per colour and state).</summary>
    static readonly Dictionary<string, StandardMaterial3D> _mats = new();
    static readonly Dictionary<Snowman.Shape, Mesh> SnowmanMeshes = new();

    static StandardMaterial3D Shared(string key, System.Func<StandardMaterial3D> make)
    {
        if (!_mats.TryGetValue(key, out var m)) _mats[key] = m = make();
        return m;
    }

    Node3D Build(PlacedObject o, bool ghost, bool selected, bool ok = true)
    {
        var p = o.Prefab;
        var root = new Node3D { Name = p?.Id ?? "object" };
        root.Transform = o.GodotTransform();
        if (p == null) return root;
        var size = o.GodotSize;   // x = length, y = height, z = width (m)
        Color color = p.Kind == PrefabKind.Mesh ? Prefabs.Material(o.Material).Color : Prefabs.ColorOf(p);
        StandardMaterial3D Mat(Color c) => Shared($"mat|{c}|{ghost}|{ok}", () =>
        {
            var m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.85f };
            if (ghost)
            {
                m.AlbedoColor = (ok ? c : Ui.UiTheme.Error) with { A = 0.45f };
                m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                m.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            }
            return m;
        });
        var mat = Mat(color);
        if (p.Kind == PrefabKind.Mesh && !ghost && PaintMaterials.Make(o.Material, color) is StandardMaterial3D painted)
            mat = painted;   // the paint material's texture (or metal)
        var dark = Mat(color.Darkened(0.35f));
        // models stand on the pivot (game objects, spawns) or are centred on it (basic shapes)
        var off = o.ScaledOffset;
        var c0 = new Vector3(off.X / 100, off.Z / 100, off.Y / 100);   // model centre in Godot local axes
        float bottom = c0.Y - size.Y / 2;
        // everything is drawn around the box centre horizontally: a node shifted to the measured centre
        var shift = new Node3D { Name = "Model", Position = new Vector3(c0.X, 0, c0.Z) };
        root.AddChild(shift);
        c0 = new Vector3(0, c0.Y, 0);
        Node3D target = shift;

        void Part(Mesh mesh, Vector3 at, StandardMaterial3D m = null, Vector3? rot = null, bool editorOnly = false)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = m ?? mat, Position = at };
            if (rot.HasValue) mi.RotationDegrees = rot.Value;
            if (ghost || editorOnly) mi.Layers = DirtAreas.EditorOnlyLayer;
            target.AddChild(mi);
        }
        void Collider(Shape3D shape, Vector3 at, uint layers = PickLayer | WalkLayer)
        {
            if (ghost) return;
            var body = new StaticBody3D { CollisionLayer = layers, CollisionMask = 0, Position = at };
            body.AddChild(new CollisionShape3D { Shape = shape });
            shift.AddChild(body);
        }
        CylinderMesh Cyl(float r, float h, float top = -1) => new() { TopRadius = top < 0 ? r : top, BottomRadius = r, Height = h, RadialSegments = 24 };

        if (p.Id == "ladder")   // the dirt balls on its +Y face (each with a small dirt blocker core in the export)
        {
            float r = Prefabs.ClimbBallR / 100, outC = (Prefabs.ClimbOut - Prefabs.ClimbBallR) / 100, face = size.Z / 2;
            var soil = Mat(Prefabs.Material("soil").Color);
            foreach (var (across, top) in LadderBalls(o.Size.Z))
                Part(new SphereMesh { Radius = r, Height = 2 * r }, c0 + new Vector3(across / 100, -size.Y / 2 + top / 100 - r, face + outC), soil);
        }
        void SpawnPad()
        {   // the concrete spawn pad the export puts under the player (SceneExporter.SpawnPadSize/Thick, top 5 cm above the feet)
            float pad = (float)SceneExporter.SpawnPadSize / 100, padT = (float)SceneExporter.SpawnPadThick / 100;
            Part(new BoxMesh { Size = new Vector3(pad, padT, pad) }, new Vector3(0, bottom + 0.05f - padT / 2, 0), Mat(new Color(0.62f, 0.62f, 0.60f)));
        }
        bool asset = false, slabbed = false;
        if (Slabs.IsSlabbed(p.Id))
        {   // hollow pieces of wall slabs: the same slabs as the export, each with its own collider (aim inside to add dirt)
            slabbed = asset = true;
            static Vector3 G(Vector3 u) => new(u.X, u.Z, u.Y);
            var slabMat = p.Kind == PrefabKind.Mesh || ghost ? mat : PaintMaterials.Make("concrete", Prefabs.Material("concrete").Color) ?? mat;   // the funnel: concrete
            foreach (var sl in Slabs.Of(p.Id, o.Size))
            {
                var b = new Basis(G(sl.X), G(sl.Z), G(sl.Y));
                var gs = new Vector3(sl.Size.X, sl.Size.Z, sl.Size.Y) / 100;
                var at = G(sl.Centre) / 100;   // pivot-relative (these pieces have no sideways centre offset)
                var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = gs }, MaterialOverride = slabMat, Transform = new Transform3D(b, at) };
                if (ghost) mi.Layers = DirtAreas.EditorOnlyLayer;
                shift.AddChild(mi);
                if (!ghost)
                {
                    var body = new StaticBody3D { CollisionLayer = PickLayer | WalkLayer, CollisionMask = 0, Transform = new Transform3D(b, at) };
                    body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = gs } });
                    shift.AddChild(body);
                }
            }
            if (p.Id == "spillway") Part(Cyl(Mathf.Min(size.X, size.Z) * 0.18f, 0.02f), new Vector3(0, 0.01f, 0), dark);   // the drain in the throat
        }
        if (p.Id == Snowman.Id)
        {   // Snowwie: the same parts as the export (basic shapes, the shovel drawn as handle and blade), one box to pick him
            asset = true;
            static Vector3 G(Vector3 u) => new(u.X, u.Z, u.Y);
            Mesh MeshOf(Snowman.Shape s) => SnowmanMeshes.TryGetValue(s, out var m) ? m : SnowmanMeshes[s] = s switch
            {
                Snowman.Shape.Sphere => new SphereMesh { Radius = 0.5f, Height = 1, RadialSegments = 24, Rings = 12 },
                Snowman.Shape.Cylinder => new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 20 },
                Snowman.Shape.Cone => new CylinderMesh { TopRadius = 0.005f, BottomRadius = 0.5f, Height = 1, RadialSegments = 16 },
                _ => new BoxMesh { Size = Vector3.One },
            };
            void Draw(Snowman.Part sp, Transform3D frame)
            {
                var b = new Basis(G(sp.X) * sp.Size.X / 100, G(sp.Z) * sp.Size.Z / 100, G(sp.Y) * sp.Size.Y / 100);
                var mi = new MeshInstance3D { Mesh = MeshOf(sp.Shape), MaterialOverride = Mat(sp.Color), Transform = frame * new Transform3D(b, G(sp.Centre) / 100) };
                if (ghost) mi.Layers = DirtAreas.EditorOnlyLayer;
                shift.AddChild(mi);
            }
            foreach (var sp in Snowman.Of(o.Size))
            {
                if (sp.Shape != Snowman.Shape.Shovel) { Draw(sp, Transform3D.Identity); continue; }
                var frame = new Transform3D(new Basis(G(sp.X), G(sp.Z), G(sp.Y)), G(sp.Centre) / 100);
                foreach (var part in Snowman.ShovelLook(sp.Size)) Draw(part, frame);
            }
            Collider(new BoxShape3D { Size = size }, c0);
        }
        if (p.Kind == PrefabKind.Pak && Paks.PakLibrary.GodotMesh(p.Id) is ArrayMesh pakMesh)
        {   // a pak model: its own shape around its own origin (the pivot), stretched with the object's size
            asset = true;
            var k = new Vector3(o.Size.X / p.Size.X, o.Size.Z / p.Size.Z, o.Size.Y / p.Size.Y);
            var sOff = o.ScaledOffset;
            var mi = new MeshInstance3D { Mesh = pakMesh, Scale = k, Position = new Vector3(-sOff.X / 100, 0, -sOff.Y / 100) };
            if (ghost) { mi.MaterialOverride = mat; mi.Layers = DirtAreas.EditorOnlyLayer; mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; }
            shift.AddChild(mi);
        }
        if (!slabbed && !asset && p.Kind is PrefabKind.Game or PrefabKind.PlayerStart && AssetModels.Fitted(p.Id, size, bottom) is Node3D model)
        {   // a downloaded stand-in model (assets/models) instead of the drawn shape; in hand (ghost) half see-through, red
            // where it cannot be placed
            if (ghost)
            {
                var red = ok ? null : Shared("ghost-red", () => new StandardMaterial3D { AlbedoColor = Ui.UiTheme.Error with { A = 0.5f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                                                               ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
                foreach (var g in model.FindChildren("*", nameof(GeometryInstance3D), true, false).Cast<GeometryInstance3D>())
                {
                    g.Transparency = 0.45f; g.Layers = DirtAreas.EditorOnlyLayer; g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    g.MaterialOverlay = red;
                }
            }
            target.AddChild(model); asset = true;
            if (p.Kind == PrefabKind.PlayerStart) SpawnPad();
        }
        if (!asset && !(p.Kind == PrefabKind.Game && DetailModel(p.Id, size, c0, bottom, Mat, mat, dark, Part, Cyl)))
        switch (p.Shape)
        {
            case PrefabShape.Box:
                Part(new BoxMesh { Size = size }, c0);
                break;
            case PrefabShape.Cylinder:
                Part(Cyl(size.X / 2, size.Y), c0);
                break;
            case PrefabShape.Sphere:
                Part(new SphereMesh { Radius = size.X / 2, Height = size.Y }, c0);
                break;
            case PrefabShape.Cone:
                Part(Cyl(size.X / 2, size.Y, 0.02f), c0);
                if (p.Kind != PrefabKind.Mesh) Part(Cyl(size.X / 2 * 1.1f, 0.03f), new Vector3(0, bottom + 0.015f, 0), dark);   // traffic cone's foot
                break;
            case PrefabShape.Pipe:   // lying along its length (local x)
                float pr = Mathf.Min(size.Y, size.Z) / 2;
                Part(Cyl(pr, size.X), new Vector3(0, bottom + pr, 0), null, new Vector3(0, 0, 90));
                Part(Cyl(pr * 0.7f, size.X * 1.002f), new Vector3(0, bottom + pr, 0), dark, new Vector3(0, 0, 90));
                break;
            case PrefabShape.Tree:
                Part(Cyl(size.X * 0.05f, size.Y * 0.5f), new Vector3(0, bottom + size.Y * 0.25f, 0), Mat(new Color(0.40f, 0.30f, 0.20f)));
                Part(new SphereMesh { Radius = size.X / 2, Height = size.Y * 0.65f }, new Vector3(0, bottom + size.Y * 0.66f, 0));
                break;
            case PrefabShape.Fir:
                Part(Cyl(size.X * 0.05f, size.Y * 0.25f), new Vector3(0, bottom + size.Y * 0.125f, 0), Mat(new Color(0.38f, 0.28f, 0.18f)));
                Part(Cyl(size.X / 2, size.Y * 0.85f, 0.05f), new Vector3(0, bottom + size.Y * 0.575f, 0));
                break;
            case PrefabShape.Steps:
                for (int k = 0; k < 6; k++)
                {
                    float h = size.Y * (k + 1) / 6, l = size.X / 6;
                    Part(new BoxMesh { Size = new Vector3(l, h, size.Z) }, new Vector3(-size.X / 2 + l * (k + 0.5f), bottom + h / 2, 0));
                }
                break;
            case PrefabShape.Lamp:   // pole on the pivot, an arm out to the far side of the box, the light at its end
            {
                var pivot = new Vector3(-shift.Position.X, 0, -shift.Position.Z);
                float top = bottom + size.Y, r = 0.07f;
                var glass = Mat(new Color(1f, 0.95f, 0.7f));
                if (bottom < 0.5f) Part(Cyl(r, top - Mathf.Max(bottom, 0)), new Vector3(pivot.X, (top + Mathf.Max(bottom, 0)) / 2, pivot.Z), dark);
                else Part(Cyl(0.015f, bottom), new Vector3(pivot.X, bottom / 2, pivot.Z), dark, editorOnly: true);   // hangs: guide to the ground
                var far = new Vector3(Mathf.Abs(pivot.X) > 0.3f ? -Mathf.Sign(pivot.X) * (size.X / 2 - 0.15f) : pivot.X, 0,
                                      Mathf.Abs(pivot.Z) > 0.3f ? -Mathf.Sign(pivot.Z) * (size.Z / 2 - 0.15f) : pivot.Z);
                var arm = new Vector3(far.X - pivot.X, 0, far.Z - pivot.Z);
                if (arm.Length() > 0.3f)
                {
                    var armMid = new Vector3((pivot.X + far.X) / 2, top - 0.08f, (pivot.Z + far.Z) / 2);
                    Part(new BoxMesh { Size = new Vector3(Mathf.Abs(arm.X) + 0.1f, 0.1f, Mathf.Abs(arm.Z) + 0.1f) }, armMid, dark);
                    Part(new BoxMesh { Size = new Vector3(0.45f, 0.14f, 0.45f) }, new Vector3(far.X, top - 0.2f, far.Z), glass);
                }
                else   // a lantern on top of the post
                    Part(new BoxMesh { Size = new Vector3(0.3f, Mathf.Min(0.45f, size.Y * 0.2f), 0.3f) }, new Vector3(pivot.X, top - Mathf.Min(0.45f, size.Y * 0.2f) / 2 - 0.05f, pivot.Z), glass);
                break;
            }
            case PrefabShape.Spot:   // a lamp housing on the surface (local x = out of it) and its beam (editor only)
            {
                Part(new BoxMesh { Size = size }, c0, dark);
                Part(Cyl(size.Y * 0.4f, 0.02f), new Vector3(size.X / 2 + 0.011f, c0.Y, 0) + c0 with { Y = 0 }, Mat(new Color(1f, 0.95f, 0.7f)), new Vector3(0, 0, 90));
                var beam = Shared("beam", () => new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0.93f, 0.6f, 0.18f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                });
                Part(Cyl(0.6f, 1.6f, 0.08f), new Vector3(size.X / 2 + 0.8f, c0.Y, 0) + c0 with { Y = 0 }, beam, new Vector3(0, 0, 90), editorOnly: true);
                break;
            }
            case PrefabShape.Plate:  // a square that lies on the surface (local x = out of the surface), with an arrow showing the spray
            {
                Part(new BoxMesh { Size = size }, c0);
                var am = Mat(new Color(0.4f, 0.8f, 1f));
                Part(Cyl(0.02f, 0.4f), new Vector3(size.X + 0.2f, c0.Y, 0), am, new Vector3(0, 0, 90), editorOnly: true);
                Part(Cyl(0.07f, 0.14f, 0.005f), new Vector3(size.X + 0.45f, c0.Y, 0), am, new Vector3(0, 0, -90), editorOnly: true);
                break;
            }
            case PrefabShape.Zone:   // invisible in game: a see-through box with solid edges
            {
                // the goal box stands where it is placed (PO: it floated by its Raise); the export lifts the game's measuring
                // box by Raise, shown as a frame inside the box: the water is measured from there up
                float goalRaise = o.Settings != null && o.Settings.TryGetValue("Raise", out var raise) ? (float)(raise / 100) : 0;
                var zm = Shared($"zone|{color}|{ghost}", () => new StandardMaterial3D
                {
                    AlbedoColor = color with { A = ghost ? 0.15f : 0.22f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                });
                Part(new BoxMesh { Size = size }, c0, zm, null, editorOnly: true);
                if (p.Id == "water_sink")
                {   // the drained area: round patches inside the box, on its floor (exported one drain each)
                    foreach (var (at2, d) in Slabs.DrainCircles(o.Size))
                    {
                        var disc = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = d / 200, BottomRadius = d / 200, Height = 0.02f, RadialSegments = 48 },
                            MaterialOverride = Mat(color.Darkened(0.3f) with { A = 0.6f }), Position = c0 + new Vector3(at2.X / 100, -size.Y / 2 + 0.02f, at2.Y / 100),
                            Layers = DirtAreas.EditorOnlyLayer };
                        if (disc.MaterialOverride is StandardMaterial3D dm) dm.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                        target.AddChild(disc);
                    }
                }
                var em = Mat(color with { A = 1 });
                float e = 0.03f;
                for (int sx = -1; sx <= 1; sx += 2) for (int sz = -1; sz <= 1; sz += 2)   // the 12 edges
                {
                    Part(new BoxMesh { Size = new Vector3(e, size.Y, e) }, c0 + new Vector3(sx * size.X / 2, 0, sz * size.Z / 2), em, null, editorOnly: true);
                    Part(new BoxMesh { Size = new Vector3(size.X, e, e) }, c0 + new Vector3(0, sx * size.Y / 2, sz * size.Z / 2), em, null, editorOnly: true);
                    Part(new BoxMesh { Size = new Vector3(e, e, size.Z) }, c0 + new Vector3(sx * size.X / 2, sz * size.Y / 2, 0), em, null, editorOnly: true);
                }
                if (p.Kind == PrefabKind.Goal && Mathf.Abs(goalRaise) > 0.005f && Mathf.Abs(goalRaise) < size.Y)
                {
                    float fy = c0.Y - size.Y / 2 + goalRaise;
                    var fm = Mat(color.Lightened(0.3f) with { A = 1 });
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        Part(new BoxMesh { Size = new Vector3(size.X, e, e) }, new Vector3(c0.X, fy, c0.Z + sd * size.Z / 2), fm, null, editorOnly: true);
                        Part(new BoxMesh { Size = new Vector3(e, e, size.Z) }, new Vector3(c0.X + sd * size.X / 2, fy, c0.Z), fm, null, editorOnly: true);
                    }
                }
                if (p.Id == "climb_rungs")   // the dirt balls the export makes, staggered left and right, outer side at the helper's front
                    foreach (var (h, across, width) in RungLayout(o.Size.Y, o.Size.Z))
                    {
                        float rr = width / 2;
                        Part(new SphereMesh { Radius = rr / 100, Height = 2 * rr / 100 }, c0 + new Vector3((o.Size.X / 2 - rr) / 100, (h - o.Size.Z / 2 - rr) / 100, across / 100), em, null, editorOnly: true);
                    }
                if (p.Id == "nav_link")   // the hose crossing's target, 1 m along Y
                    Part(new BoxMesh { Size = size }, c0 + new Vector3(0, 0, 1), zm, null, editorOnly: true);
                if (ZoneSymbols.Get(p.Id) is { } sign)   // what the helper does (blockers: what they stop, crossed out), facing the camera
                {
                    float side = Mathf.Clamp(Mathf.Min(size.Y, Mathf.Max(size.X, size.Z)) * 0.6f, 0.5f, 1.6f);
                    target.AddChild(new Sprite3D
                    {
                        Texture = sign, PixelSize = side / sign.GetWidth(), Position = c0, Shaded = false,
                        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
                        Modulate = ghost ? new Color(1, 1, 1, 0.6f) : Colors.White, Layers = DirtAreas.EditorOnlyLayer,
                    });
                }
                break;
            }
            case PrefabShape.Glow:   // lights and water sources: see-through, no shadow
                var g = Shared($"glow|{color}|{ghost}", () => new StandardMaterial3D
                {
                    AlbedoColor = color with { A = ghost ? 0.3f : 0.55f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                });
                if (p.Id == "point_light")   // the bulb (its pivot on the surface, local x out of it) and a dark mount plate on the surface
                {
                    Part(new SphereMesh { Radius = size.X / 2, Height = size.Y }, c0, g);
                    var mount = Mat(new Color(0.22f, 0.23f, 0.25f));
                    Part(Cyl(size.X * 0.3f, 0.02f), c0 - new Vector3(size.X / 2, 0, 0), mount, new Vector3(0, 0, 90));
                    Part(Cyl(0.015f, size.X * 0.3f), c0 - new Vector3(size.X * 0.35f, 0, 0), mount, new Vector3(0, 0, 90));
                }
                else if (p.Id == "flood_inflow")   // acts on a circle in game (tested): a flat disc
                    Part(Cyl(size.X / 2, Mathf.Max(size.Y * 0.2f, 0.1f)), c0, g);
                else if (p.Id == "water_source") AddStream(target, o, p, size, c0, ghost);
                else
                    Part(size.X == size.Z ? new SphereMesh { Radius = size.X / 2, Height = size.Y } : new BoxMesh { Size = size }, c0, g);
                break;
            case PrefabShape.Capsule:   // player start: a person-sized capsule, with a nose showing the facing
                Part(new CapsuleMesh { Radius = size.X / 2, Height = size.Y }, c0);
                Part(new BoxMesh { Size = new Vector3(0.12f, 0.12f, 0.25f) }, new Vector3(0, size.Y * 0.85f, size.Z / 2), dark);   // nose turned 90 deg right (owner review)
                SpawnPad();
                break;
            case PrefabShape.Truck:     // truck spawn: a cargo van (the game's preview), cab at the front (+X), and the floor it keeps free
            {
                bool alongY = size.Z > size.X;   // the game's van is long along Unreal Y
                float len = Mathf.Max(size.X, size.Z), ht = size.Y, wid = Mathf.Min(size.X, size.Z);
                target = new Node3D { Position = new Vector3(0, bottom, 0), RotationDegrees = new Vector3(0, alongY ? -90 : 0, 0) };
                shift.AddChild(target);
                var body = Mat(color); var glass = Mat(new Color(0.55f, 0.70f, 0.80f)); var tyre = Mat(new Color(0.07f, 0.07f, 0.07f));
                var trim = Mat(new Color(0.15f, 0.15f, 0.16f)); var lamp = Mat(new Color(1f, 0.95f, 0.75f));
                float floor = 0.42f;
                Part(new BoxMesh { Size = new Vector3(len * 0.98f, 0.18f, wid * 0.92f) }, new Vector3(0, floor - 0.05f, 0), trim);              // chassis
                Part(new BoxMesh { Size = new Vector3(len * 0.72f, ht - floor, wid) }, new Vector3(-len * 0.14f, floor + (ht - floor) / 2, 0), body); // cargo box
                Part(new BoxMesh { Size = new Vector3(len * 0.26f, (ht - floor) * 0.86f, wid * 0.98f) }, new Vector3(len * 0.36f, floor + (ht - floor) * 0.43f, 0), body); // cab
                Part(new BoxMesh { Size = new Vector3(0.04f, (ht - floor) * 0.34f, wid * 0.86f) }, new Vector3(len * 0.49f, floor + (ht - floor) * 0.64f, 0), glass); // windscreen
                foreach (float sz in new[] { -1f, 1f })
                {
                    Part(new BoxMesh { Size = new Vector3(len * 0.16f, (ht - floor) * 0.22f, 0.02f) }, new Vector3(len * 0.38f, floor + (ht - floor) * 0.64f, sz * wid * 0.5f), glass); // side window
                    Part(new BoxMesh { Size = new Vector3(0.08f, 0.16f, 0.1f) }, new Vector3(len * 0.45f, floor + (ht - floor) * 0.6f, sz * (wid * 0.5f + 0.08f)), trim); // mirror
                    Part(new BoxMesh { Size = new Vector3(0.04f, 0.12f, 0.25f) }, new Vector3(len * 0.495f, floor + 0.35f, sz * wid * 0.34f), lamp); // headlight
                }
                Part(new BoxMesh { Size = new Vector3(0.06f, 0.25f, wid * 0.96f) }, new Vector3(len * 0.5f, floor + 0.12f, 0), trim);   // bumper
                foreach (float wx in new[] { -len * 0.3f, len * 0.3f })
                foreach (float wz in new[] { -wid * 0.42f, wid * 0.42f })
                {
                    Part(Cyl(0.36f, 0.26f), new Vector3(wx, 0.36f, wz), tyre, new Vector3(90, 0, 0));
                    Part(Cyl(0.18f, 0.28f), new Vector3(wx, 0.36f, wz), Mat(new Color(0.6f, 0.6f, 0.62f)), new Vector3(90, 0, 0));
                }
                var free = Shared($"free|{color}", () => new StandardMaterial3D
                {
                    AlbedoColor = color with { A = 0.3f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                });
                target = root;   // the vehicle area: 6 m (Unreal X) x 15 m (Unreal Y) centred on the spawn point, as the game's editor shows it
                Part(new PlaneMesh { Size = new Vector2((float)(SceneExporter.VehicleAreaX / 100), (float)(SceneExporter.VehicleAreaY / 100)) }, new Vector3((float)((SceneExporter.VehicleAreaMinX + SceneExporter.VehicleAreaMaxX) / 200), 0.04f,
                     (float)((SceneExporter.VehicleAreaMinY + SceneExporter.VehicleAreaMaxY) / 200)), free, null, editorOnly: true);
                target = shift;
                break;
            }
        }
        if (o.Settings != null && (o.Settings.GetValueOrDefault("VelocityX") != 0 || o.Settings.GetValueOrDefault("VelocityY") != 0))
        {   // spout: an arrow along the push (own X / Y), longer for more speed
            var dir = new Vector3((float)o.Settings.GetValueOrDefault("VelocityX"), 0, (float)o.Settings.GetValueOrDefault("VelocityY"));
            float len = Mathf.Clamp(dir.Length() / 100f, 0.5f, 6f);
            var arrow = new Node3D { Position = c0, Basis = Basis.LookingAt(dir.Normalized(), Vector3.Up) };
            var am = Mat(new Color(0.4f, 0.8f, 1f));
            var shaft = new MeshInstance3D { Mesh = Cyl(0.04f, len), MaterialOverride = am, Position = new Vector3(0, 0, -len / 2), RotationDegrees = new Vector3(90, 0, 0), Layers = DirtAreas.EditorOnlyLayer };
            var head = new MeshInstance3D { Mesh = Cyl(0.15f, 0.35f, 0.01f), MaterialOverride = am, Position = new Vector3(0, 0, -len - 0.15f), RotationDegrees = new Vector3(-90, 0, 0), Layers = DirtAreas.EditorOnlyLayer };
            arrow.AddChild(shaft); arrow.AddChild(head);
            target.AddChild(arrow);
        }
        if (p.Hangs && p.Id != "water_source")   // where it hangs above: a thin line down to the aimed surface
        {
            float drop = p.Lift / 100f;
            Part(Cyl(0.015f, drop), new Vector3(0, -drop / 2, 0), Mat(color with { A = 1 }), null, editorOnly: true);
            Part(Cyl(0.15f, 0.02f), new Vector3(0, -drop + 0.01f, 0), Mat(color with { A = 1 }), null, editorOnly: true);
        }
        if (p.Id == CrumblingWall.Id && CrumblingWall.Hollow(o.Size)) AddCracks(target, size, c0);
        if (BoxMarkers && !ghost && p.Kind == PrefabKind.Game) AddBoxMarkers(target, p, size, c0);
        if (!ghost && p.Kind == PrefabKind.Mesh)
        {   // water passes: the whole piece, or the part above a door or window
            if (!o.BlocksWater) AddWaterMark(target, size, new Transform3D(Basis.Identity, c0));
            else if (Slabs.IsOpening(p.Id) && Slabs.Of(p.Id, o.Size) is { Count: > 2 } parts)
                AddWaterMark(target, new Vector3(parts[2].Size.X, parts[2].Size.Z, parts[2].Size.Y) / 100, new Transform3D(Basis.Identity, c0 + new Vector3(parts[2].Centre.X, parts[2].Centre.Z, parts[2].Centre.Y) / 100));
        }
        if (!slabbed) Collider(new BoxShape3D { Size = new Vector3(Mathf.Max(size.X, 0.2f), Mathf.Max(size.Y, 0.2f), Mathf.Max(size.Z, 0.2f)) }, c0, p.Shape == PrefabShape.Steps ? PickLayer : PickLayer | WalkLayer);
        if (p.Shape == PrefabShape.Steps)   // walked up like the steps are drawn: low at -X, high at +X
        {
            var h = size / 2;
            Collider(new ConvexPolygonShape3D { Points = new Vector3[] { new(-h.X, -h.Y, -h.Z), new(-h.X, -h.Y, h.Z), new(h.X, -h.Y, -h.Z), new(h.X, -h.Y, h.Z), new(h.X, h.Y, -h.Z), new(h.X, h.Y, h.Z) } }, c0, WalkLayer);
        }
        return root;
    }

    /// <summary>How thick a water source's stream is drawn (m).</summary>
    public static float StreamRadius(PlacedObject o, Prefab p)
    {
        var set = o.Settings ?? p.Settings;
        return set?.GetValueOrDefault("Mode") is 1 ? 0.3f : Mathf.Clamp(0.05f * Mathf.Pow((float)System.Math.Abs(set?.GetValueOrDefault("Intensity") ?? 2) / 0.5f, 0.72f), 0.03f, 0.9f);
    }

    /// <summary>What a water source does, drawn in the editor (playtest 2): the water falling from it to the ground, as wide
    /// as it is strong, with arrows the way it runs (up where it takes water away). A changed setting draws it again.</summary>
    static void AddStream(Node3D target, PlacedObject o, Prefab p, Vector3 size, Vector3 c0, bool ghost)
    {
        var set = o.Settings ?? p.Settings;
        double much = set?.GetValueOrDefault("Intensity") ?? 2;
        bool holds = set?.GetValueOrDefault("Mode") is 1, takes = much < 0 && !holds;
        float drop = p.Lift / 100f, r = StreamRadius(o, p);
        var tint = takes ? new Color(0.25f, 0.4f, 0.75f) : new Color(0.4f, 0.78f, 1f);
        StandardMaterial3D See(string id, float a) => Shared($"stream|{id}|{takes}|{ghost}", () => new StandardMaterial3D
            { AlbedoColor = tint with { A = ghost ? a * 0.6f : a }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
        void Add(Mesh m, Vector3 at, Material mat, Vector3 turn = default) =>
            target.AddChild(new MeshInstance3D { Mesh = m, Position = at, RotationDegrees = turn, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer });
        static Mesh Cyl(float r, float h, float top = -1) => new CylinderMesh { BottomRadius = r, TopRadius = top < 0 ? r : top, Height = h, RadialSegments = 20 };
        Add(new BoxMesh { Size = size }, c0, See("box", 0.16f));            // the area it pours over
        Add(Cyl(r, drop), new Vector3(0, -drop / 2, 0), See("water", 0.6f));
        Add(Cyl(r * 1.6f + 0.25f, 0.04f), new Vector3(0, -drop + 0.03f, 0), See("foot", 0.5f));   // where it lands
        var arrow = See("arrow", 0.95f);
        foreach (float at in new[] { 0.3f, 0.6f })
            Add(Cyl(r + 0.16f, 0.32f, 0.01f), new Vector3(0, -drop * at, 0), arrow, new Vector3(takes ? 0 : 180, 0, 0));
    }

    /// <summary>F2: thin see-through walls on the sides of each game object's box (editor only), coloured by purpose, to check
    /// a model's size, turn and front against the game's box. Colours: see MarkerLegend.</summary>
    public static bool BoxMarkers;
    public static readonly (string Name, Color Color)[] MarkerLegend =
    {
        ("Front (+X, the way the game object faces)", new Color(0.20f, 0.85f, 0.30f)),
        ("Back (-X)", new Color(0.90f, 0.20f, 0.20f)),
        ("Right side (+Y)", new Color(0.20f, 0.45f, 0.95f)),
        ("Left side (-Y)", new Color(0.95f, 0.85f, 0.20f)),
        ("Wall side (wall-mounted objects)", new Color(0.70f, 0.30f, 0.90f)),
        ("Bottom (where it stands)", new Color(0.55f, 0.55f, 0.55f)),
    };

    const string WaterMark = "water_mark";
    /// <summary>Tests: how many parts of an object are marked as letting water through.</summary>
    public int WaterMarks(PlacedObject o) => NodeOf(o)?.FindChildren("*", nameof(MeshInstance3D), true, false).Count(n => n.HasMeta(WaterMark)) ?? 0;

    /// <summary>A piece the water passes through ("Blocks water" off): thin dashed light blue edges, only near by, in the editor alone
    /// (not in pictures). The user wants it subtle.</summary>
    static void AddWaterMark(Node3D target, Vector3 size, Transform3D at)
    {
        const float Dash = 0.10f;
        var h = size / 2 + Vector3.One * 0.004f;   // just outside the faces
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Lines);
        void Edge(Vector3 a, Vector3 b)
        {   // starts and ends with a dash, so that the corners are drawn
            float len = a.DistanceTo(b); int n = Mathf.Max(1, Mathf.RoundToInt((len / Dash + 1) / 2)) * 2 - 1;
            for (int i = 0; i < n; i += 2) { st.AddVertex(a.Lerp(b, i / (float)n)); st.AddVertex(a.Lerp(b, (i + 1) / (float)n)); }
        }
        foreach (int i in new[] { -1, 1 })
        foreach (int j in new[] { -1, 1 })
        {
            Edge(new(-h.X, i * h.Y, j * h.Z), new(h.X, i * h.Y, j * h.Z));
            Edge(new(i * h.X, -h.Y, j * h.Z), new(i * h.X, h.Y, j * h.Z));
            Edge(new(i * h.X, j * h.Y, -h.Z), new(i * h.X, j * h.Y, h.Z));
        }
        var mi = new MeshInstance3D
        {
            Mesh = st.Commit(), Transform = at, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 40, MaterialOverride = Shared("watermark", () => new()
            {
                AlbedoColor = new Color(0.45f, 0.8f, 1f, 0.6f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            }),
        };
        mi.SetMeta(WaterMark, true);
        target.AddChild(mi);
    }

    /// <summary>Cracks on both faces of a crumbling dam wall, one per 2 m, in the editor alone: in the game it looks like any wall.</summary>
    static void AddCracks(Node3D target, Vector3 size, Vector3 at)
    {
        bool alongX = size.X >= size.Z; float len = alongX ? size.X : size.Z, thick = alongX ? size.Z : size.X, high = size.Y;
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 At(Vector2 p, float side) { float o = side * (thick / 2 + 0.006f); return alongX ? new(p.X, p.Y, o) : new(o, p.Y, p.X); }
        void Strip(Vector2 a, Vector2 b, float wa, float wb)
        {
            var n = (b - a).Normalized().Orthogonal();
            foreach (int side in new[] { -1, 1 })
                foreach (var v in new[] { a - n * wa, a + n * wa, b + n * wb, a - n * wa, b + n * wb, b - n * wb }) st.AddVertex(At(v, side));
        }
        int count = Mathf.Clamp(Mathf.RoundToInt(len / 2), 1, 30); float w = Mathf.Min(0.035f, high * 0.02f), step = high / 7, sway = Mathf.Min(0.22f, len * 0.1f);
        for (int c = 0; c < count; c++)
        {
            float x = (c + 0.5f) * len / count - len / 2; var from = new Vector2(x, high / 2);
            for (int i = 1; i <= 6; i++)
            {
                var to = new Vector2(x + sway * ((i * 5 + c * 3) % 7 / 3f - 1), high / 2 - step * i);
                Strip(from, to, w * (7 - i) / 6, w * (6 - i) / 6 + 0.002f);
                if (i % 2 == 0) Strip(from, from + new Vector2((i + c) % 4 < 2 ? sway * 1.6f : -sway * 1.6f, -step * 0.7f), w * 0.6f, 0.002f);   // a side crack
                from = to;
            }
        }
        target.AddChild(new MeshInstance3D
        {
            Mesh = st.Commit(), Position = at, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = Shared("cracks", () => new() { AlbedoColor = new Color(0.08f, 0.07f, 0.06f), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
        });
    }

    static void AddBoxMarkers(Node3D target, Prefab p, Vector3 size, Vector3 c0)
    {
        const float T = 0.01f;   // 1 cm thin
        StandardMaterial3D M(Color c) => Shared($"marker|{c}", () => new()
        {
            AlbedoColor = c with { A = 0.28f }, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        void Wall(Vector3 sz, Vector3 at, int legend)
        {
            var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = sz }, MaterialOverride = M(MarkerLegend[legend].Color), Position = at,
                Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "BoxMarker" };
            target.AddChild(mi);
        }
        // Godot local: x = Unreal X (front +), z = Unreal Y (right +)
        int wallSide = !p.WallMount ? 0 : p.MountBackPlusY ? 1 : -1;   // which Y face goes against the wall
        Wall(new Vector3(T, size.Y, size.Z), c0 + new Vector3(size.X / 2, 0, 0), 0);
        Wall(new Vector3(T, size.Y, size.Z), c0 - new Vector3(size.X / 2, 0, 0), 1);
        Wall(new Vector3(size.X, size.Y, T), c0 + new Vector3(0, 0, size.Z / 2), wallSide == 1 ? 4 : 2);
        Wall(new Vector3(size.X, size.Y, T), c0 - new Vector3(0, 0, size.Z / 2), wallSide == -1 ? 4 : 3);
        Wall(new Vector3(size.X, T, size.Z), c0 - new Vector3(0, size.Y / 2, 0), 5);
    }

    /// <summary>Climb rungs: the heights (uu above the zone's bottom) of the ledges' tops: RungFirst, then every RungStep, and one at the top.</summary>
    public static System.Collections.Generic.List<float> RungHeights(float height)
    {
        var list = new System.Collections.Generic.List<float>();
        for (float h = Prefabs.RungFirst; h < height - 30; h += Prefabs.RungStep) list.Add(h);
        list.Add(height);
        return list;
    }

    /// <summary>Ladder: the dirt balls on its +Y face as (across along X, top height above the bottom), uu.</summary>
    public static System.Collections.Generic.List<(float Across, float Top)> LadderBalls(float height)
    {
        var list = new System.Collections.Generic.List<(float, float)>();
        int k = 0;
        for (float h = Prefabs.ClimbFirst; h <= height + 0.5f; h += Prefabs.ClimbStep) list.Add(((k++ % 2 == 0 ? -1 : 1) * Prefabs.ClimbHalf, h));
        return list;
    }

    /// <summary>
    /// Climb rungs: the ledges alternate between the left and the right edge of the helper, so the ledge
    /// above the one the player stands on is beside the player's head, not over it (the player is 1.8 m tall and climbs at
    /// most about 1.6 m). Each ledge: top height, centre across the helper (uu along its Y), width.
    /// </summary>
    public static System.Collections.Generic.List<(float Height, float Across, float Width)> RungLayout(float width, float height)
    {
        float w = Mathf.Min(Prefabs.RungWidth, width / 2);   // ball diameter; balls at the edges (170 wide: centres 1.1 m apart, like the ladder)
        float across = width / 2 - w / 2;
        var list = new System.Collections.Generic.List<(float, float, float)>();
        int k = 0;
        foreach (float h in RungHeights(height)) list.Add((h, (k++ % 2 == 0 ? -1 : 1) * across, w));
        return list;
    }
}
