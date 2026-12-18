using System;
using System.Collections.Generic;
using System.IO;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// Pictures of pak models for the prefab menu and hotbar: rendered on first use (seen from the front-left above, like the
/// built-in icons) in a small off-screen viewport, one per frame, and kept as PNG in the pak's cache folder.
/// </summary>
public partial class PakIcons : Node
{
    static PakIcons _instance;
    static readonly Dictionary<string, Texture2D> _done = new();
    static readonly Queue<Prefab> _todo = new();
    static readonly HashSet<string> _queued = new();
    /// <summary>A picture became ready: icons redraw.</summary>
    public static event Action Rendered;

    SubViewport _vp;
    Camera3D _cam;
    MeshInstance3D _mesh;
    Prefab _current;
    int _wait;

    static string FileOf(Prefab p)
    {
        var (pak, model) = PakLibrary.Find(p.Id);
        if (pak == null) return null;
        return Path.Combine(ProjectSettings.GlobalizePath(PakLibrary.CacheDir), pak.CacheKey, model.Asset.Trim('/').Replace('/', '_') + ".png");
    }

    /// <summary>The model's picture, or null while it is being rendered (or the shape can't be read).</summary>
    public static Texture2D Get(Prefab p)
    {
        if (_done.TryGetValue(p.Id, out var t)) return t;
        string file = FileOf(p);
        if (file == null || PakLibrary.GodotMesh(p.Id) == null) return null;
        if (File.Exists(file) && Image.LoadFromFile(file) is Image img && !img.IsEmpty())
        {
            img.GenerateMipmaps();
            return _done[p.Id] = ImageTexture.CreateFromImage(img);
        }
        if (_queued.Add(p.Id)) _todo.Enqueue(p);
        if (_instance == null && Engine.GetMainLoop() is SceneTree tree)
        {
            _instance = new PakIcons { Name = "PakIcons" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, _instance);
        }
        return null;
    }

    /// <summary>Forget the pictures (a pak was checked again).</summary>
    public static void Clear() { _done.Clear(); _queued.Clear(); _todo.Clear(); }

    public override void _Ready()
    {
        _vp = new SubViewport { Size = new Vector2I(256, 256), TransparentBg = true, OwnWorld3D = true,
                                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Msaa4X };
        AddChild(_vp);
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, BackgroundColor = new Color(0, 0, 0, 0),
                                          AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.78f, 0.82f),
                                          AmbientLightEnergy = 0.7f, TonemapMode = Godot.Environment.ToneMapper.Filmic };
        _vp.AddChild(new WorldEnvironment { Environment = env });
        _vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -35, 0), LightEnergy = 1.3f });
        _vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20, 150, 0), LightEnergy = 0.35f });
        _cam = new Camera3D { Fov = 30 };
        _vp.AddChild(_cam);
        _mesh = new MeshInstance3D();
        _vp.AddChild(_mesh);
    }

    public override void _Process(double delta)
    {
        if (_current != null)
        {
            if (--_wait > 0) return;
            var img = _vp.GetTexture().GetImage();
            string file = FileOf(_current);
            if (file != null && img != null && !img.IsEmpty())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                img.SavePng(file);
                img.GenerateMipmaps();
                _done[_current.Id] = ImageTexture.CreateFromImage(img);
                Rendered?.Invoke();
            }
            _current = null;
            _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        }
        if (_todo.Count == 0) return;
        var p = _todo.Dequeue();
        var mesh = PakLibrary.GodotMesh(p.Id);
        if (mesh == null) return;
        _mesh.Mesh = mesh;
        var box = mesh.GetAabb();
        // the same view as the built-in icons: front-left above, the box's corners fitted into the picture
        var dirv = new Vector3(1f, 0.75f, -0.85f).Normalized();
        var fwd = -dirv; var right = fwd.Cross(Vector3.Up).Normalized(); var up = right.Cross(fwd);
        float t = Mathf.Tan(Mathf.DegToRad(_cam.Fov / 2)), d = 0;
        for (int i = 0; i < 8; i++)
        {
            var q = box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0) - box.GetCenter();
            d = Mathf.Max(d, q.Dot(dirv) + Mathf.Max(Mathf.Abs(q.Dot(right)), Mathf.Abs(q.Dot(up))) / t);
        }
        d = Mathf.Max(d * 1.06f, 0.05f);
        _cam.LookAtFromPosition(box.GetCenter() + dirv * d, box.GetCenter());
        _cam.Near = Mathf.Max(0.005f, d / 1000); _cam.Far = d * 4 + 10;
        _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        _current = p;
        _wait = 3;
    }
}
