using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Snowwie, the snowman (PO 2026-12-18, after the YouTuber's avatar): three snow balls, a black top hat with a purple band,
/// coal eyes, mouth and buttons, a carrot nose, a red scarf with green stripes, twig arms, and the game's shovel in his
/// right hand. Built from the game's basic shapes (sphere, cylinder, cone, cube) with tinted materials, so it needs no
/// asset of its own; the shovel is the game's own mesh. One list feeds the editor model and the export.
/// All in uu in the object's own Unreal axes (X = where he looks, Y = to his right, as Unreal has it, Z = up) from the pivot (between his
/// feet), for the default size; other sizes scale it per axis.
/// </summary>
public static class Snowman
{
    public enum Shape { Sphere, Cylinder, Cone, Cube, Shovel }

    /// <summary>One part: shape, centre, its axes (the basic shape's X / Y / Z; cylinders and cones run along Z),
    /// size along those axes (uu) and colour (sRGB).</summary>
    public record struct Part(Shape Shape, Vector3 Centre, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Size, Color Color);

    public const string Id = "snowman";
    public static readonly Vector3 DefaultSize = new(145, 210, 226);   // was 90 x 170 x 232 before he got the picture proportions

    /// <summary>The game's shovel (BP_Interaction_Shovel's mesh): 20 x 6 x 134 uu, its origin 17 uu above the blade's tip.</summary>
    public const string ShovelMesh = "/Script/Engine.StaticMesh'/Game/Construction_VOL2/Meshes/SM_Shovel_01.SM_Shovel_01'";
    static readonly Vector3 ShovelBox = new(20, 6, 134);
    const float ShovelOriginUp = 17;

    public static readonly Color Snow = new(0.93f, 0.95f, 0.98f), Coal = new(0.06f, 0.06f, 0.07f), Carrot = new(0.98f, 0.46f, 0.08f),
        Scarf = new(0.80f, 0.10f, 0.10f), Stripe = new(0.12f, 0.55f, 0.25f), Band = new(0.45f, 0.22f, 0.70f), Twig = new(0.38f, 0.24f, 0.12f),
        ShovelWood = new(0.55f, 0.40f, 0.25f), ShovelSteel = new(0.45f, 0.47f, 0.50f);

    static readonly Vector3 UX = new(1, 0, 0), UY = new(0, 1, 0), UZ = new(0, 0, 1);

    static Part Upright(Shape s, Vector3 c, Vector3 size, Color col) => new(s, c, UX, UY, UZ, size, col);

    /// <summary>A part whose long axis (Z) runs along `dir`.</summary>
    static Part Along(Shape s, Vector3 c, Vector3 dir, float len, float thick, Color col)
    {
        var z = dir.Normalized();
        var x = (Mathf.Abs(z.Z) < 0.95f ? UZ : UX).Cross(z).Normalized();
        var y = z.Cross(x);
        return new Part(s, c, x, y, z, new Vector3(thick, thick, len), col);
    }

    static Part Ball(Vector3 c, float d, Color col) => Upright(Shape.Sphere, c, new Vector3(d, d, d), col);

    static List<Part> _parts;

    /// <summary>The parts at the default size.</summary>
    static List<Part> Base()
    {
        if (_parts != null) return _parts;
        // measured on the 900 px profile picture (1 px = 0.262 uu): squat snow balls, round seen from above but lower than wide, a big round
        // head, a tall top hat leaning a little to the viewer's left
        var bottom = new Vector3(0, 0, 41); var bottomHalf = new Vector3(71.5f, 71.5f, 42);
        var middle = new Vector3(0, 0, 90); var middleHalf = new Vector3(52.5f, 52.5f, 38);
        var head = new Vector3(0, 0, 152); const float R = 37;
        var hatUp = new Vector3(0, 0.12f, 1).Normalized();
        var brim = new Vector3(0, 0, 181);   // pulled down over the top of his head, as in the picture
        var l = new List<Part>
        {
            Upright(Shape.Sphere, bottom, bottomHalf * 2, Snow),
            Upright(Shape.Sphere, middle, middleHalf * 2, Snow),
            Ball(head, R * 2, Snow),
            // hat: wide brim, tall crown, purple band at its foot
            Along(Shape.Cylinder, brim, hatUp, 4, 88, Coal),
            Along(Shape.Cylinder, brim + hatUp * 23, hatUp, 42, 52, Coal),
            Along(Shape.Cylinder, brim + hatUp * 6, hatUp, 8, 53.5f, Band),
            // scarf: a red ring with two green stripes round the neck
            Upright(Shape.Cylinder, new Vector3(0, 0, 121), new Vector3(68, 68, 14), Scarf),
            Upright(Shape.Cylinder, new Vector3(0, 0, 117.5f), new Vector3(68.6f, 68.6f, 2.5f), Stripe),
            Upright(Shape.Cylinder, new Vector3(0, 0, 124.5f), new Vector3(68.6f, 68.6f, 2.5f), Stripe),
        };
        // how far forward the body's snow reaches at (y, z): the front of whichever ball is in front there
        float Front(float y, float z)
        {
            float F(Vector3 c, Vector3 h) { float q = 1 - (y / h.Y) * (y / h.Y) - ((z - c.Z) / h.Z) * ((z - c.Z) / h.Z); return q > 0 ? h.X * Mathf.Sqrt(q) : 0; }
            return Mathf.Max(F(bottom, bottomHalf), F(middle, middleHalf));
        }
        // three coal buttons down the middle ball, a little to the viewer's left as in the picture
        foreach (float z in new[] { 106f, 89f, 72f })
            l.Add(Ball(new Vector3(Front(10, z) - 1, 10, z), 10, Coal));
        // the face, drawn on the picture's head and scaled onto this one (y as seen from the front: + = the viewer's
        // right): small round coal eyes close together high up, a carrot nose sticking straight out, and a lopsided grin
        // (a wavy line that runs into an open mouth with one tooth, its far corner curling up)
        {
            const float K = R / 25.6f;   // the face was laid out on a head of radius 25.6 centred at z 168
            Vector3 On(float y, float z, float lift = 0)
            {
                float yy = y * K, zz = (z - 168) * K;
                return head + new Vector3(Mathf.Sqrt(Mathf.Max(0, R * R - yy * yy - zz * zz)), -yy, zz) * (1 + lift / R);
            }
            Vector3 Om(float y, float z, float lift = 0) => On(y, z + 2, lift);
            Part Stuck(Shape shape, Vector3 at, Vector3 size, Color col)
            {
                var nz = (at - head).Normalized(); var nx = UZ.Cross(nz).Normalized(); var ny = nz.Cross(nx);
                return new Part(shape, at, nx, ny, nz, size * K, col);
            }
            l.Add(Stuck(Shape.Sphere, On(-9.5f, 183, -0.8f), new Vector3(5, 6.5f, 3.5f), Coal));
            l.Add(Stuck(Shape.Sphere, On(-2.5f, 183, -0.8f), new Vector3(5, 6.5f, 3.5f), Coal));
            var noseDir = new Vector3(1, 0.08f, 0.04f).Normalized();
            l.Add(Along(Shape.Cone, On(-5.5f, 173.5f, -3) + noseDir * 21, noseDir, 42, 11, Carrot));
            void Chain((float, float)[] pts)
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    var p0 = Om(pts[i].Item1, pts[i].Item2, 0.3f);
                    l.Add(Stuck(Shape.Sphere, p0, new Vector3(1.6f, 1.6f, 1f), Coal));
                    if (i + 1 == pts.Length) break;
                    var p1 = Om(pts[i + 1].Item1, pts[i + 1].Item2, 0.3f);
                    l.Add(Along(Shape.Cylinder, (p0 + p1) / 2, p1 - p0, (p1 - p0).Length(), 1.6f * K, Coal));
                }
            }
            Chain(new[] { (-16.5f, 165.8f), (-14.5f, 163.6f), (-12f, 162.4f), (-9.5f, 163.4f), (-7f, 162.6f), (-4.5f, 161.4f), (-2f, 162.4f), (0.5f, 162.6f), (3f, 161.6f) });
            // the open mouth: a black triangle, its wide edge along the line's end and its point down, set into the
            // snow so its edges don't stand off the head; one white tooth hangs from its upper edge
            {
                var at = Om(7.4f, 158.9f, -1.1f);
                var nz = (at - head).Normalized(); var nx = UZ.Cross(nz).Normalized(); var ny = nz.Cross(nx);
                l.Add(new Part(Shape.Cone, at, nx, nz, -ny, new Vector3(10.5f, 2.8f, 8f) * K, Coal));
            }
            l.Add(Stuck(Shape.Cube, Om(5.6f, 161.2f, 0.7f), new Vector3(2.2f, 2.4f, 0.8f), Snow));
            Chain(new[] { (10.8f, 162.6f), (12.6f, 163.8f), (14f, 165.6f), (14.8f, 167.8f) });
        }
        // the scarf's long end hangs from the ring down his front on the viewer's right, lying on the snow, red with green
        // stripes, ending in a fringe on the bottom ball
        {
            const float Y = -17, W = 12, T = 3.5f;
            var pts = new List<Vector3> { new(31, Y, 117) };
            for (float z = 110; z >= 40; z -= 7) pts.Add(new Vector3(Front(Y, z) + T / 2 + 0.3f, Y, z));
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var d = pts[i + 1] - pts[i];
                l.Add(Along(Shape.Cube, (pts[i] + pts[i + 1]) / 2, d, d.Length() + 1.5f, T, Scarf) with { Size = new Vector3(W, T, d.Length() + 1.5f) });
                if (i % 2 == 1)
                    l.Add(Along(Shape.Cube, pts[i] + d * 0.5f, d, 2.5f, T + 0.6f, Stripe) with { Size = new Vector3(W + 0.6f, T + 0.6f, 2.5f) });
            }
            var end = pts[^1];
            foreach (float y in new[] { -4.5f, -1.5f, 1.5f, 4.5f })
                l.Add(Upright(Shape.Cube, end + new Vector3(0.5f, y, -5), new Vector3(2.5f, 2, 9), Scarf));
        }
        // the game's shovel in his -Y hand (the viewer's right), lifted high with the blade up as if he waves with it
        var bladeUp = new Vector3(0.08f, -0.3f, 0.95f).Normalized();
        var hand = new Vector3(6, -92, 134);                      // a point on the handle's axis, where he holds it
        {
            // the blade faces forward (its flat side to where he looks), so it shows from the front
            var sz = -bladeUp; var sx = sz.Cross(UX).Normalized(); var sy = sz.Cross(sx);
            l.Add(new Part(Shape.Shovel, hand + bladeUp * 80, sx, sy, sz, ShovelBox, ShovelWood));
        }
        // twig arms as in the picture: crooked branches that taper from the body out, with forks and side twigs; the +Y
        // one ends in a fork pointing up and a twig pointing out, the -Y one closes round the shovel's handle
        void Branch(float thick0, float thick1, params Vector3[] pts)
        {
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                float t = thick0 + (thick1 - thick0) * i / Mathf.Max(1, pts.Length - 2);
                var d = pts[i + 1] - pts[i];
                l.Add(Along(Shape.Cylinder, (pts[i] + pts[i + 1]) / 2, d, d.Length(), t, Twig));
                if (i > 0) l.Add(Ball(pts[i], t * 1.05f, Twig));   // a knot at each bend, so the twig has no gaps
            }
        }
        // his +Y arm (the viewer's left)
        Branch(5, 3.6f, new(0, 46, 104), new(1, 62, 106), new(2, 78, 109), new(3, 90, 117), new(3, 95, 130), new(4, 97, 146));
        Branch(3.4f, 2.2f, new(3, 90, 117), new(3, 102, 120), new(3, 112, 119), new(3, 120, 124));
        Branch(2.6f, 2, new(3, 95, 130), new(3, 101, 137), new(3, 104, 145));
        Branch(2.8f, 2, new(2, 78, 109), new(2, 84, 102), new(2, 87, 95));
        Branch(2.6f, 2, new(1, 62, 106), new(1, 65, 114));
        // his -Y arm, up to the shovel
        Branch(5, 4, new(0, -46, 104), new(1, -62, 106), new(3, -76, 111), new(5, -86, 121), hand + new Vector3(-1, 3.5f, -1));
        Branch(2.8f, 2, new(3, -76, 111), new(3, -88, 106), new(3, -97, 107));
        Branch(2.6f, 2, new(1, -62, 106), new(1, -66, 116), new(1, -65, 122));
        {
            var tip = hand + new Vector3(-1, 3.5f, -1);
            var dir = (tip - new Vector3(5, -86, 121)).Normalized();
            var across = bladeUp.Cross(dir).Normalized();
            foreach (var f in new[] { across + dir * 0.5f, -across + dir * 0.5f })
                l.Add(Along(Shape.Cylinder, tip + f.Normalized() * 5, f, 10, 2.6f, Twig));
            l.Add(Along(Shape.Cylinder, tip + across * 2.5f - bladeUp * 6, bladeUp, 11, 2.4f, Twig));
        }
        return _parts = l;
    }

    /// <summary>The parts for an object of `size` (each scaled per axis from the default size).</summary>
    public static List<Part> Of(Vector3 size)
    {
        var k = new Vector3(size.X / DefaultSize.X, size.Y / DefaultSize.Y, size.Z / DefaultSize.Z);
        if (k.IsEqualApprox(Vector3.One)) return Base();
        var list = new List<Part>();
        foreach (var p in Base())
        {
            // a part's size along its own axes, scaled by how much each axis stretches in the object's frame
            float S(Vector3 axis) => new Vector3(axis.X * k.X, axis.Y * k.Y, axis.Z * k.Z).Length();
            list.Add(p with { Centre = p.Centre * k, Size = new Vector3(p.Size.X * S(p.X), p.Size.Y * S(p.Y), p.Size.Z * S(p.Z)) });
        }
        return list;
    }

    /// <summary>The shovel's editor look: a wooden handle with a T grip and a steel blade (the export uses the game's mesh).
    /// Parts in the shovel's own frame (Z up its handle, origin = the mesh origin, 17 uu above the blade tip).</summary>
    public static IEnumerable<Part> ShovelLook(Vector3 size)
    {
        float kz = size.Z / ShovelBox.Z, kx = size.X / ShovelBox.X;
        yield return Upright(Shape.Cylinder, new Vector3(0, 0, 55 * kz), new Vector3(4 * kx, 4 * kx, 105 * kz), ShovelWood);
        yield return Upright(Shape.Cube, new Vector3(0, 0, 111 * kz), new Vector3(14 * kx, 3.5f * kx, 3.5f * kz), ShovelWood);
        yield return Upright(Shape.Cube, new Vector3(0, 0, -2 * kz), new Vector3(20 * kx, 2 * kx, 30 * kz), ShovelSteel);
    }
}
