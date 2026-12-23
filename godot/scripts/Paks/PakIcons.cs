using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// Pictures of pak models for the prefab menu and hotbar. A picture made before is a PNG in the pak's cache folder, read in
/// the background (never the model itself: that made the menu's first opening stand still for seconds). A missing one is
/// rendered (seen from the front-left above, like the built-in icons) in one of a few small off-screen viewports, its
/// shape read in the background and dropped after the picture.
/// </summary>
public partial class PakIcons : Node
{
    static PakIcons _instance;
    static readonly Dictionary<string, Texture2D> _done = new();
    static readonly HashSet<string> _asked = new();                  // waiting for its PNG or its rendering
    static readonly Queue<Prefab> _todo = new();                     // to render
    static readonly ConcurrentQueue<(int Round, Prefab P, Image Img)> _read = new();   // PNGs read in the background (null: none there)
    static int _round;                                               // Clear() starts a new round: older results are dropped
    /// <summary>A picture became ready: icons redraw.</summary>
    public static event Action Rendered;
    /// <summary>Pictures still to come (tests and probes wait for 0).</summary>
    public static int Pending => _asked.Count;

    /// <summary>One off-screen viewport and the model it is taking a picture of.</summary>
    sealed class Booth
    {
        public SubViewport Vp; public Camera3D Cam; public MeshInstance3D Mesh;
        public Prefab P; public Task<PakLibrary.Prepared> Shape; public int Wait;
    }
    readonly List<Booth> _booths = new();
    const int Booths = 6;

    static string FileOf(PakInfo pak, PakModel model) =>
        Path.Combine(ProjectSettings.GlobalizePath(PakLibrary.CacheDir), pak.CacheKey, model.Asset.Trim('/').Replace('/', '_') + ".png");

    /// <summary>The model's picture, or null while it is on its way (or the shape can't be read).</summary>
    public static Texture2D Get(Prefab p)
    {
        if (_done.TryGetValue(p.Id, out var t)) return t;
        if (_asked.Contains(p.Id)) return null;
        var (pak, model) = PakLibrary.Find(p.Id);
        if (pak == null || !model.Readable) return null;
        _asked.Add(p.Id);
        string file = FileOf(pak, model);
        int round = _round;
        Task.Run(() =>
        {
            Image img = null;
            try
            {
                if (File.Exists(file) && Image.LoadFromFile(file) is { } i && !i.IsEmpty()) { i.GenerateMipmaps(); img = i; }
            }
            catch (Exception) { img = null; }   // unreadable: rendered again
            _read.Enqueue((round, p, img));
        });
        if (_instance == null && Engine.GetMainLoop() is SceneTree tree)
        {
            _instance = new PakIcons { Name = "PakIcons" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, _instance);
        }
        return null;
    }

    /// <summary>Forget the pictures (a pak was checked again).</summary>
    public static void Clear()
    {
        _done.Clear(); _asked.Clear(); _todo.Clear(); _round++;
        if (_instance != null) foreach (var b in _instance._booths) { b.P = null; b.Shape = null; b.Mesh.Mesh = null; }
    }

    public override void _Ready()
    {
        for (int i = 0; i < Booths; i++)
        {
            var vp = new SubViewport { Size = new Vector2I(256, 256), TransparentBg = true, OwnWorld3D = true,
                                       RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Msaa4X };
            AddChild(vp);
            var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, BackgroundColor = new Color(0, 0, 0, 0),
                                              AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.78f, 0.82f),
                                              AmbientLightEnergy = 0.7f, TonemapMode = Godot.Environment.ToneMapper.Filmic };
            vp.AddChild(new WorldEnvironment { Environment = env });
            vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -35, 0), LightEnergy = 1.3f });
            vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20, 150, 0), LightEnergy = 0.35f });
            var b = new Booth { Vp = vp, Cam = new Camera3D { Fov = 30 }, Mesh = new MeshInstance3D() };
            vp.AddChild(b.Cam); vp.AddChild(b.Mesh);
            _booths.Add(b);
        }
    }

    public override void _Process(double delta)
    {
        bool news = false;
        ulong until = Time.GetTicksUsec() + 4000;   // at most about 4 ms a frame for pictures that were read
        while (Time.GetTicksUsec() < until && _read.TryDequeue(out var r))
        {
            if (r.Round != _round) continue;   // cleared since
            if (r.Img == null) { _todo.Enqueue(r.P); continue; }
            _done[r.P.Id] = ImageTexture.CreateFromImage(r.Img);
            _asked.Remove(r.P.Id);
            news = true;
        }
        foreach (var b in _booths) news |= Work(b);
        if (news) Rendered?.Invoke();
    }

    /// <summary>One step of a booth: take the picture, set the next model up, or fetch the next one. True: a picture is ready.</summary>
    bool Work(Booth b)
    {
        if (b.P != null && b.Shape == null)
        {   // in front of the camera: a few frames, then the picture
            if (--b.Wait > 0) return false;
            var img = b.Vp.GetTexture().GetImage();
            var p = b.P;
            b.P = null; b.Mesh.Mesh = null;
            b.Vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _asked.Remove(p.Id);
            var (pak, model) = PakLibrary.Find(p.Id);
            if (img == null || img.IsEmpty() || pak == null) return false;
            string file = FileOf(pak, model);
            var png = (Image)img.Duplicate();
            Task.Run(() => { try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); png.SavePng(file); } catch (Exception e) { GD.PrintErr($"[paks] picture: {e.Message}"); } });
            img.GenerateMipmaps();
            _done[p.Id] = ImageTexture.CreateFromImage(img);
            return true;
        }
        if (b.P != null && b.Shape.IsCompleted)
        {
            var shape = b.Shape.IsCompletedSuccessfully ? b.Shape.Result : null;
            b.Shape = null;
            if (shape == null) { _asked.Remove(b.P.Id); b.P = null; }
            else SetUp(b, shape.Build());
        }
        if (b.P == null && _todo.Count > 0)
        {
            b.P = _todo.Dequeue();
            b.Shape = PakLibrary.PrepareAsync(b.P.Id);
        }
        return false;
    }

    static void SetUp(Booth b, ArrayMesh mesh)
    {
        b.Mesh.Mesh = mesh;
        var box = mesh.GetAabb();
        // the same view as the built-in icons: front-left above, the box's corners fitted into the picture
        var dirv = new Vector3(1f, 0.75f, -0.85f).Normalized();
        var fwd = -dirv; var right = fwd.Cross(Vector3.Up).Normalized(); var up = right.Cross(fwd);
        float t = Mathf.Tan(Mathf.DegToRad(b.Cam.Fov / 2)), d = 0;
        for (int i = 0; i < 8; i++)
        {
            var q = box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0) - box.GetCenter();
            d = Mathf.Max(d, q.Dot(dirv) + Mathf.Max(Mathf.Abs(q.Dot(right)), Mathf.Abs(q.Dot(up))) / t);
        }
        d = Mathf.Max(d * 1.06f, 0.05f);
        b.Cam.LookAtFromPosition(box.GetCenter() + dirv * d, box.GetCenter());
        b.Cam.Near = Mathf.Max(0.005f, d / 1000); b.Cam.Far = d * 4 + 10;
        b.Vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        b.Wait = 3;
    }
}
