using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The meshes of areas and hills, and the outline of a piece of dirt.</summary>
public partial class DirtAreas
{
    /// <summary>The edges of a piece of dirt as it is seen (uu, Unreal): around its top, and where its sides end below: on the
    /// ground, on earlier dirt under it, or on dirt beside it. `parts`: the numbers of its areas (a Fill has several).</summary>
    public List<(Vector3 A, Vector3 B)> OutlineOf(IReadOnlyList<int> parts)
    {
        var lines = new List<(Vector3, Vector3)>();
        EnsureBlocks();
        var ps = parts.Select(i => Areas[i]).ToList(); int first = parts.Min(); bool hill = ps.Count == 1 && ps[0].Map != null, floats = hill && ps[0].Map.Floats;
        int PartAt(int x, int y) { for (int k = ps.Count - 1; k >= 0; k--) if (ps[k].Covers(x, y)) return parts[k]; return -1; }
        double RimUu(int i, int x, int y) => UndersideUu(i, x, y) is var u && double.IsNaN(u) ? Own(i, x, y) : (Own(i, x, y) + u) / 2;
        // a piece's own top in one of its columns (not that of dirt drawn over it later)
        double Own(int i, int x, int y) => Areas[i].Flat ? FlatTopUu(i) : Areas[i].Solid ? OwnTopUu(Areas[i], x, y) : TopUu(i, x, y);
        double CornerTop(int i, int x, int y, int vx, int vy)
        {   // columns a few cm apart are drawn as a slope: their common corner
            double own = Own(i, x, y), sum = 0; int n = 0;
            for (int qx = vx - 1; qx <= vx; qx++) for (int qy = vy - 1; qy <= vy; qy++)
                if (PartAt(qx, qy) is int p and >= 0 && (floats ? RimUu(p, qx, qy) : Own(p, qx, qy)) is double t && (hill || Math.Abs(t - own) <= SmoothSeamUu)) { sum += t; n++; }
            return sum / n;
        }
        double CornerGround(int vx, int vy) => (GroundUu(vx - 1, vy - 1) + GroundUu(vx, vy - 1) + GroundUu(vx - 1, vy) + GroundUu(vx, vy)) / 4;
        double Foot(int x, int y, int ox, int oy, int vx, int vy)
        {   // the dirt under the piece's side or right beside it; bare: the ground at the corner itself
            double u = UnderUu(first, x, y), g = CornerGround(vx, vy); if (u > GroundUu(x, y) + 0.5) g = Math.Max(g, u);
            foreach (double t in ColumnTops(ox, oy).Top) g = Math.Max(g, t);
            return g;
        }
        // one straight side: the columns u0..u1 along it, all inside the piece with none of it beside them
        void Side(bool alongX, int line, int inside, int outside, int u0, int u1)
        {
            float C(int v) => v * (float)GameUnits.Voxel;
            Vector3 P(double u, double z) => alongX ? new Vector3((float)(u * GameUnits.Voxel), C(line), (float)z) : new Vector3(C(line), (float)(u * GameUnits.Voxel), (float)z);
            var top = new List<Vector3>(); var foot = new List<Vector3>();
            for (int u = u0; u <= u1; u++)
            {
                int x = alongX ? u : inside, y = alongX ? inside : u, i = PartAt(x, y), ox = alongX ? u : outside, oy = alongX ? outside : u;
                for (int e = 0; e < 2; e++)
                {
                    int vx = alongX ? u + e : line, vy = alongX ? line : u + e;
                    double t = CornerTop(i, x, y, vx, vy);
                    top.Add(P(u + e, t)); foot.Add(P(u + e, Math.Min(t, Foot(x, y, ox, oy, vx, vy))));
                }
            }
            if (!hill) foreach (int e in new[] { 0, top.Count - 1 })   // two sides share a corner: one line (the longer one)
            {
                int k = lines.FindIndex(l => l.Item1.X == l.Item2.X && l.Item1.Y == l.Item2.Y && l.Item1.X == top[e].X && l.Item1.Y == top[e].Y && Mathf.Abs(l.Item2.Z - top[e].Z) < 3);
                if (k < 0) lines.Add((foot[e], top[e])); else if (foot[e].Z < lines[k].Item1.Z) lines[k] = (foot[e], top[e]);
            }
            foreach (var l in floats ? new[] { top } : new[] { top, foot })   // (top and underside meet at the rim)
            {   // one line as far as it is straight (to 3 cm); steps stay steps
                int from = 0;
                while (from < l.Count - 1)
                {
                    int to = from + 1;
                    while (to + 1 < l.Count && Straight(l, from, to + 1, alongX)) to++;
                    lines.Add((l[from], l[to])); from = to;
                }
            }
        }
        static bool Straight(List<Vector3> l, int a, int b, bool alongX)
        {
            float U(Vector3 v) => alongX ? v.X : v.Y; float len = U(l[b]) - U(l[a]);
            if (len < 1) return true;   // straight up a step
            for (int i = a; i <= b; i++) if (Mathf.Abs(l[i].Z - Mathf.Lerp(l[a].Z, l[b].Z, (U(l[i]) - U(l[a])) / len)) > 3) return false;
            return true;
        }
        void Sides(bool alongX)
        {
            // every area's two long edges in this direction; where another part of the piece lies beside it there is no edge
            var done = new HashSet<(int, int, int)>();
            foreach (var a in ps)
                foreach (int s in new[] { -1, 1 })
                {
                    int inside = alongX ? s < 0 ? a.Y0 : a.Y1 : s < 0 ? a.X0 : a.X1, outside = inside + s, line = s < 0 ? inside : inside + 1;
                    int from = alongX ? a.X0 : a.Y0, to = alongX ? a.X1 : a.Y1;
                    bool Edge(int u) => (alongX ? PartAt(u, inside) >= 0 && PartAt(u, outside) < 0 : PartAt(inside, u) >= 0 && PartAt(outside, u) < 0);
                    for (int u = from; u <= to; u++)
                    {
                        if (!Edge(u)) continue;
                        int lo = u, hi = u; while (Edge(lo - 1)) lo--; while (Edge(hi + 1)) hi++;   // across to the next area of the piece in the same line
                        if (done.Add((line, s, lo))) Side(alongX, line, inside, outside, lo, hi);
                        u = hi;
                    }
                }
        }
        if (!hill) { Sides(true); Sides(false); }
        else
        {   // a hill: along every stretch of its rim, no upright line at each of its many corners
            var a = ps[0];
            foreach (bool alongX in new[] { true, false })
                for (int line = alongX ? a.Y0 : a.X0; line <= (alongX ? a.Y1 : a.X1); line++)
                    foreach (int s in new[] { -1, 1 })
                    {
                        bool Edge(int u) => alongX ? a.Covers(u, line) && !a.Covers(u, line + s) : a.Covers(line, u) && !a.Covers(line + s, u);
                        int end = alongX ? a.X1 : a.Y1;
                        for (int u = alongX ? a.X0 : a.Y0; u <= end; u++)
                        {
                            if (!Edge(u)) continue;
                            int hi = u; while (hi < end && Edge(hi + 1)) hi++;
                            Side(alongX, s < 0 ? line : line + 1, line, line + s, u, hi); u = hi;
                        }
                    }
        }
        return lines.Where(l => l.Item1.DistanceSquaredTo(l.Item2) > 1).ToList();
    }

    /// <summary>A hill as one smooth skin: neighbouring columns share their corners, and the light follows the slope over the whole
    /// piece. Its rim goes straight down to the ground.</summary>
    ArrayMesh BuildHill(int index)
    {
        var a = Areas[index]; int w = a.X1 - a.X0 + 1, h = a.Y1 - a.Y0 + 1; const float V = (float)(GameUnits.Voxel / 100);
        var top = new float[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) top[y * w + x] = a.Covers(a.X0 + x, a.Y0 + y) ? (float)(TopUu(index, a.X0 + x, a.Y0 + y) / 100) : float.NaN;
        var low = new float[w * h]; bool floats = a.Map.Floats;   // its underside; NaN: the ground
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) low[y * w + x] = floats ? (float)(UndersideUu(index, a.X0 + x, a.Y0 + y) / 100) : float.NaN;
        float Top(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? float.NaN : top[y * w + x];
        var at = new int[(w + 1) * (h + 1)]; Array.Fill(at, -1);
        var pos = new List<Vector3>(); var nor = new List<Vector3>(); var idx = new List<int>();
        float CornerZ(int x, int y)
        {
            float sum = 0; int n = 0; bool rim = false, air = floats; float mids = 0;
            for (int q = 0; q < 4; q++)
            {
                int cx = x - (q & 1), cy = y - (q >> 1); float t = Top(cx, cy);
                if (float.IsNaN(t)) { rim = true; continue; }
                float u = low[cy * w + cx]; if (float.IsNaN(u)) air = false; else mids += (t + u) / 2;
                sum += t; n++;
            }
            return n == 0 ? float.NaN : rim && air ? mids / n : sum / n;   // a heap in the air: top and underside meet at its rim
        }
        float LowZ(int x, int y)
        {
            float sum = 0; int n = 0; bool rim = false;
            for (int q = 0; q < 4; q++)
            {
                int cx = x - (q & 1), cy = y - (q >> 1); if (float.IsNaN(Top(cx, cy))) { rim = true; continue; }
                float u = low[cy * w + cx]; if (float.IsNaN(u)) return CornerZ(x, y); sum += u; n++;
            }
            return rim ? CornerZ(x, y) : sum / n;
        }
        int Corner(int x, int y)
        {
            ref int k = ref at[y * (w + 1) + x]; if (k >= 0) return k;
            float z = CornerZ(x, y);
            float D(int dx, int dy)
            {
                float p = CornerZ(x + dx, y + dy), m = CornerZ(x - dx, y - dy);
                return float.IsNaN(p) ? float.IsNaN(m) ? 0 : (z - m) / V : float.IsNaN(m) ? (p - z) / V : (p - m) / (2 * V);
            }
            pos.Add(new Vector3((a.X0 + x) * V, z, (a.Y0 + y) * V)); nor.Add(new Vector3(-D(1, 0), 1, -D(0, 1)).Normalized());
            return k = pos.Count - 1;
        }
        void Side(int ax, int ay, int bx, int by, int cx, int cy, Vector3 n)
        {
            float foot = (float)(GroundUu(a.X0 + cx, a.Y0 + cy) - 30) / 100; int k = pos.Count;
            var pa = new Vector3((a.X0 + ax) * V, CornerZ(ax, ay), (a.Y0 + ay) * V); var pb = new Vector3((a.X0 + bx) * V, CornerZ(bx, by), (a.Y0 + by) * V);
            foreach (var p in new[] { pa with { Y = foot }, pb with { Y = foot }, pb, pa }) { pos.Add(p); nor.Add(n); }
            idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
        }
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            if (float.IsNaN(Top(x, y))) continue;
            int p0 = Corner(x, y), p1 = Corner(x + 1, y), p2 = Corner(x + 1, y + 1), p3 = Corner(x, y + 1);
            // the diagonal that bends less
            if (Mathf.Abs(pos[p0].Y - pos[p2].Y) <= Mathf.Abs(pos[p1].Y - pos[p3].Y)) idx.AddRange(new[] { p0, p1, p2, p0, p2, p3 }); else idx.AddRange(new[] { p0, p1, p3, p1, p2, p3 });
            if (!float.IsNaN(low[y * w + x]))
            {   // the underside; no side at a rim, there it meets the top
                int k = pos.Count;
                foreach (var (cx, cy) in new[] { (x, y), (x, y + 1), (x + 1, y + 1), (x + 1, y) }) { pos.Add(new Vector3((a.X0 + cx) * V, LowZ(cx, cy), (a.Y0 + cy) * V)); nor.Add(Vector3.Down); }
                idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                continue;
            }
            if (float.IsNaN(Top(x, y - 1))) Side(x, y, x + 1, y, x, y, Vector3.Forward);
            if (float.IsNaN(Top(x, y + 1))) Side(x + 1, y + 1, x, y + 1, x, y, Vector3.Back);
            if (float.IsNaN(Top(x - 1, y))) Side(x, y + 1, x, y, x, y, Vector3.Left);
            if (float.IsNaN(Top(x + 1, y))) Side(x + 1, y, x + 1, y + 1, x, y, Vector3.Right);
        }
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray(); arrays[(int)Mesh.ArrayType.Normal] = nor.ToArray(); arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Top surface of an area sampled every few voxels, plus skirts down to the ground.
    /// smooth: a top corner on a seam takes the mean of the dirt tops around it that lie within SmoothSeamUu (blocks
    /// and the placing preview keep straight edges).</summary>
    ArrayMesh BuildMesh(Area a, Func<int, int, double> topUu, float lift, bool smooth = false, Func<int, int, double> bottomUu = null)
    {
        int step = Math.Max(1, Math.Max(a.X1 - a.X0, a.Y1 - a.Y0) / 120);
        var xs = Samples(a.X0, a.X1 + 1, step); var ys = Samples(a.Y0, a.Y1 + 1, step);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(int vx, int vy, bool top)
        {
            int cx = Math.Clamp(vx, a.X0, a.X1), cy = Math.Clamp(vy, a.Y0, a.Y1);
            double z = top ? topUu(cx, cy) : bottomUu?.Invoke(cx, cy) ?? GroundUu(cx, cy) - 30;
            bool seam = vx <= a.X0 || vx >= a.X1 || vy <= a.Y0 || vy >= a.Y1;   // inside, the area's own columns meet
            if (top && smooth && seam)
            {   // the corner between columns vx-1..vx, vy-1..vy
                double own = z, sum = 0; int n = 0;
                for (int qx = vx - 1; qx <= vx; qx++)
                for (int qy = vy - 1; qy <= vy; qy++)
                {
                    double t = qx >= a.X0 && qx <= a.X1 && qy >= a.Y0 && qy <= a.Y1 ? topUu(qx, qy) : DirtTopUu(qx, qy);
                    if (double.IsNaN(t) || Math.Abs(t - own) > SmoothSeamUu) continue;
                    sum += t; n++;
                }
                if (n > 0) z = sum / n;
            }
            return new Vector3(vx * (float)GameUnits.Voxel / 100, (float)(z / 100) + lift, vy * (float)GameUnits.Voxel / 100);
        }
        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)   // p0..p3 clockwise seen from outside
        {
            st.AddVertex(p0); st.AddVertex(p1); st.AddVertex(p2);
            st.AddVertex(p0); st.AddVertex(p2); st.AddVertex(p3);
        }
        for (int i = 0; i < xs.Count - 1; i++)
        for (int j = 0; j < ys.Count - 1; j++)
            Quad(P(xs[i], ys[j], true), P(xs[i + 1], ys[j], true), P(xs[i + 1], ys[j + 1], true), P(xs[i], ys[j + 1], true));
        for (int i = 0; i < xs.Count - 1; i++)
        {
            Quad(P(xs[i], ys[0], false), P(xs[i + 1], ys[0], false), P(xs[i + 1], ys[0], true), P(xs[i], ys[0], true));
            int y = ys[^1];
            Quad(P(xs[i + 1], y, false), P(xs[i], y, false), P(xs[i], y, true), P(xs[i + 1], y, true));
        }
        for (int j = 0; j < ys.Count - 1; j++)
        {
            Quad(P(xs[0], ys[j + 1], false), P(xs[0], ys[j], false), P(xs[0], ys[j], true), P(xs[0], ys[j + 1], true));
            int x = xs[^1];
            Quad(P(x, ys[j], false), P(x, ys[j + 1], false), P(x, ys[j + 1], true), P(x, ys[j], true));
        }
        st.GenerateNormals();
        return st.Commit();
    }

    static List<int> Samples(int from, int to, int step)
    {
        var l = new List<int>();
        for (int v = from; v < to; v += step) l.Add(v);
        l.Add(to);
        return l;
    }
}
