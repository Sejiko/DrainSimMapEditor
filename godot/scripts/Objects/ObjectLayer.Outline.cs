using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>The glow around selected and aimed objects, and the lines where the selection meets its neighbours.</summary>
public partial class ObjectLayer
{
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
}
