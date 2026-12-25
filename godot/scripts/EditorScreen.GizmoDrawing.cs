using Godot;

namespace DrainSimMapEditor;

/// <summary>The strokes the gizmo is drawn with: lines, rings, cones, cubes, balls and the padlock.</summary>
public partial class EditorScreen
{
    /// <summary>A small padlock facing the camera (about 18 px): a body and a shackle, dark outline under light grey.</summary>
    void DrawLock(Vector3 at, float wpp, Vector3 cam)
    {
        var b = _camera.GlobalTransform.Basis;
        var r = b.X.Normalized(); var u = b.Y.Normalized();
        float s = 9 * wpp;
        foreach (var (col, grow) in new[] { (new Color(0.05f, 0.07f, 0.1f, 0.85f), 1.6f * wpp), (new Color(0.9f, 0.92f, 0.95f, 1f), 0f) })
        {
            // body
            var c0 = at - u * s * 0.35f;
            float hw = s * 0.75f + grow, hh = s * 0.55f + grow;
            Tri(c0 - r * hw - u * hh, c0 + r * hw - u * hh, c0 + r * hw + u * hh, col);
            Tri(c0 - r * hw - u * hh, c0 + r * hw + u * hh, c0 - r * hw + u * hh, col);
            // shackle: a half ring over the body
            var sc = c0 + u * s * 0.55f; float sr = s * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                float t0 = Mathf.Pi * i / 8, t1 = Mathf.Pi * (i + 1) / 8;
                Line(sc + (r * Mathf.Cos(t0) + u * Mathf.Sin(t0)) * sr, sc + (r * Mathf.Cos(t1) + u * Mathf.Sin(t1)) * sr, s * 0.28f + grow * 1.2f, col, cam);
            }
            Line(sc + r * sr, sc + r * sr - u * s * 0.3f, s * 0.28f + grow * 1.2f, col, cam);
            Line(sc - r * sr, sc - r * sr - u * s * 0.3f, s * 0.28f + grow * 1.2f, col, cam);
        }
    }

    static (Vector3 U, Vector3 V) Perp(Vector3 axis)
    {
        var a = axis.Normalized();
        var u = Mathf.Abs(a.Z) < 0.9f ? a.Cross(new Vector3(0, 0, 1)).Normalized() : a.Cross(new Vector3(1, 0, 0)).Normalized();
        return (u, a.Cross(u).Normalized());
    }

    /// <summary>A gizmo line with a dark outline under it (readable on bright and selected objects).</summary>
    void OLine(Vector3 a, Vector3 b, float w, Color col, Vector3 cam)
    {
        Line(a, b, w * 1.9f, new Color(0.05f, 0.07f, 0.1f, col.A * 0.75f), cam);
        Line(a, b, w, col, cam);
    }

    void Line(Vector3 a, Vector3 b, float w, Color col, Vector3 cam)
    {
        var side = (b - a).Cross(cam - a).Normalized() * (w / 2);
        Tri(a - side, a + side, b + side, col); Tri(a - side, b + side, b - side, col);
    }

    /// <summary>A closed loop as one camera-facing strip; each corner faces the camera with its neighbours' mean direction.</summary>
    void RingStrip(Vector3[] pts, float w, Color col, Vector3 cam)
    {
        int n = pts.Length;
        var l = new Vector3[n]; var r = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var tan = (pts[(i + 1) % n] - pts[(i + n - 1) % n]).Normalized();
            var side = tan.Cross(cam - pts[i]).Normalized() * (w / 2);
            l[i] = pts[i] - side; r[i] = pts[i] + side;
        }
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Tri(l[i], r[i], r[j], col); Tri(l[i], r[j], l[j], col);
        }
    }

    static readonly Color OutlineColor = new(0.05f, 0.07f, 0.1f);

    /// <summary>An arrow head with a dark outline (a slightly bigger dark cone behind it).</summary>
    void OCone(Vector3 tip, Vector3 dir, float r, float h, Color col, float wpp)
    {
        Cone(tip + dir * 2.5f * wpp, dir, r + 2.5f * wpp, h + 5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Cone(tip, dir, r, h, col);
    }

    /// <summary>A shaded ball facing the camera, with a dark outline (discs: outline, colour, darker lower rim, highlight).</summary>
    void OBall(Vector3 c, float r, Color col, float wpp)
    {
        var right = _camera.GlobalBasis.X; var up = _camera.GlobalBasis.Y;
        void Disc(Vector3 at, float rr, Color cc)
        {
            const int n = 20;
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
                Tri(at, at + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * rr, at + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * rr, cc);
            }
        }
        Disc(c, r + 2.5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Disc(c, r, col.Darkened(0.25f));
        Disc(c + up * r * 0.12f, r * 0.86f, col);
        Disc(c + (up - right) * r * 0.35f, r * 0.28f, col.Lightened(0.45f));
    }

    /// <summary>A handle cube with a dark outline.</summary>
    void OCube(Vector3 c, float h, Color col, float wpp)
    {
        Cube(c, h + 2.5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Cube(c, h, col);
    }

    void Cone(Vector3 tip, Vector3 dir, float r, float h, Color col)
    {
        var u = dir.Cross(Mathf.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
        var v = dir.Cross(u).Normalized();
        var apex = tip + dir * h;
        for (int i = 0; i < 12; i++)
        {
            float a0 = i * Mathf.Tau / 12, a1 = (i + 1) * Mathf.Tau / 12;
            var p0 = tip + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * r;
            var p1 = tip + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * r;
            Tri(p0, p1, apex, col);
            Tri(p0, p1, tip, col.Darkened(0.3f));
        }
    }

    void Cube(Vector3 c, float h, Color col)
    {
        Vector3[] n = { Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward };
        foreach (var f in n)
        {
            var u = f.Cross(Mathf.Abs(f.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized() * h;
            var v = f.Cross(u).Normalized() * h;
            var fc = c + f * h;
            var shade = f == Vector3.Up ? col.Lightened(0.2f) : f == Vector3.Down ? col.Darkened(0.3f) : col;
            Tri(fc - u - v, fc + u - v, fc + u + v, shade); Tri(fc - u - v, fc + u + v, fc - u + v, shade);
        }
    }

    void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        if (_tabSolid) { foreach (var q in new[] { a, b, c }) { _tabMesh.SurfaceSetColor(col); _tabMesh.SurfaceAddVertex(q); } return; }
        if (_inGauge)
        {
            if (!_gaugeOpen) { _gaugeMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles); _gaugeOpen = true; }
            foreach (var q in new[] { a, b, c }) { _gaugeMesh.SurfaceSetColor(col); _gaugeMesh.SurfaceAddVertex(q); }
            col.A *= 0.22f;
        }
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(a);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(b);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(c);
    }
}
