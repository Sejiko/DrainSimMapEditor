using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// `--render-icons dir`: renders every prefab's editor look (the downloaded models with their textures, or the drawn
/// shapes) into a 256 px PNG with a see-through background, seen from the front-left above. The prefab menu and hotbar
/// show these (assets/icons/&lt;id&gt;.png, PrefabIcon) instead of the hand-drawn pictures.
/// </summary>
public partial class EditorScreen
{
    /// <summary>Icons cropped from a screenshot in a map instead (the 7 m x 16 cm storage pipe is a hairline when rendered
    /// whole): left alone here.</summary>
    static readonly string[] TurnedIcons = { "ladder", "utility_box" };
    static readonly string[] DiagonalIcons = { "wrench", "rake", "shovel", "squeegee" };

    static readonly string[] HeadDownIcons = { "rake", "shovel", "squeegee" };

    static readonly string[] FromMapShot = { "storage_pipe" };

    async void RenderIconsAndQuit(string dir)
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print("[icons] start");
        dir = ProjectSettings.GlobalizePath(dir);
        System.IO.Directory.CreateDirectory(dir);
        var vp = new SubViewport { Size = new Vector2I(256, 256), TransparentBg = true, OwnWorld3D = true,
                                   RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
        AddChild(vp);
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, BackgroundColor = new Color(0, 0, 0, 0),
                                          AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.78f, 0.82f),
                                          AmbientLightEnergy = 0.7f, TonemapMode = Godot.Environment.ToneMapper.Filmic };
        vp.AddChild(new WorldEnvironment { Environment = env });
        vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -35, 0), LightEnergy = 1.3f, ShadowEnabled = false });
        vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20, 150, 0), LightEnergy = 0.35f });
        var cam = new Camera3D { Fov = 30 };
        vp.AddChild(cam);
        int n = 0;
        foreach (var p in Prefabs.All)
        {
            if (p.IsDirt || p.Kind == PrefabKind.WaterFill || FromMapShot.Contains(p.Id)) continue;
            GD.Print($"[icons] {p.Id}");
            var o = PlacedObject.Create(p, Vector3.Zero);
            var look = _objects.BuildLook(o);
            look.Transform = Transform3D.Identity;
            if (TurnedIcons.Contains(p.Id)) look.RotateY(Mathf.Pi);   // their front was turned away
            foreach (var b in look.FindChildren("*", nameof(StaticBody3D), true, false)) b.QueueFree();
            vp.AddChild(look);
            PrepareIcon(p.Id, look);
            for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);   // skeleton poses, instances
            var box = Bounds(look);
            if (box.Size.LengthSquared() < 1e-6f) { vp.RemoveChild(look); look.Free(); continue; }
            // seen from the front-left above (the game's front is +X in Godot local, its left is -Z)
            var dirv = (p.Id == "climb_rungs" ? new Vector3(1f, 0.12f, -0.6f) : new Vector3(1f, 0.75f, -0.85f)).Normalized();   // the rungs seen almost level: straight up
            // fit the box's corners into the view (a long thin object fills the picture, not a sphere around it)
            var fwd = -dirv; var right = fwd.Cross(Vector3.Up).Normalized(); var up = right.Cross(fwd);
            float t = Mathf.Tan(Mathf.DegToRad(cam.Fov / 2)), d = 0;
            for (int i = 0; i < 8; i++)
            {
                var q = box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0) - box.GetCenter();
                float depth = q.Dot(dirv);   // towards the camera
                d = Mathf.Max(d, depth + Mathf.Max(Mathf.Abs(q.Dot(right)), Mathf.Abs(q.Dot(up))) / t);
            }
            d *= 1.06f;
            cam.LookAtFromPosition(box.GetCenter() + dirv * d, box.GetCenter());
            cam.Near = 0.01f; cam.Far = d * 4 + 10;
            if (DiagonalIcons.Contains(p.Id))
            {   // long hand tools: roll the view so the tool's length runs to the top right corner, all alike
                var axis = box.Size.X >= box.Size.Y && box.Size.X >= box.Size.Z ? Vector3.Right : box.Size.Y >= box.Size.Z ? Vector3.Up : Vector3.Back;
                var cb = cam.GlobalBasis;
                float ang = Mathf.Atan2(axis.Dot(cb.Y), axis.Dot(cb.X));                  // the length's angle on screen
                float want = Mathf.Pi / 4;
                float turn = Mathf.Wrap(want - ang, -Mathf.Pi / 2, Mathf.Pi / 2);         // either end may point up
                if (HeadDownIcons.Contains(p.Id)) turn += Mathf.Pi;                        // their head came out at the bottom
                cam.RotateObjectLocal(Vector3.Back, -turn);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            RenderingServer.ForceDraw(false); RenderingServer.ForceDraw(false);
            var img = vp.GetTexture().GetImage();
            img.SavePng(System.IO.Path.Combine(dir, p.Id + ".png"));
            vp.RemoveChild(look); look.Free();
            n++;
        }
        GD.Print($"Icons: {n} rendered into {dir}");
        GetTree().Quit();
    }

    /// <summary>Per-icon fixes: the player start shows the worker only (no spawn pad), the truck spawn and spot light
    /// leave out their see-through parts (free floor square, light cone).</summary>
    static void PrepareIcon(string id, Node3D look)
    {
        var meshes = look.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().ToList();
        if (id == "player_start" && look.FindChild("AssetModel", true, false) is Node model)
            foreach (var m in meshes) { if (!model.IsAncestorOf(m)) m.Visible = false; }
        if (id is "truck_spawn" or "spot_light")
            foreach (var m in meshes)
                if (m.MaterialOverride is BaseMaterial3D bm && bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled
                    || m.MaterialOverride is ShaderMaterial) m.Visible = false;
    }

    static Aabb Bounds(Node3D root)
    {
        Aabb box = default; bool any = false;
        foreach (var vi in root.FindChildren("*", nameof(VisualInstance3D), true, false).Cast<VisualInstance3D>())
        {
            if (vi is not GeometryInstance3D gi || !gi.IsVisibleInTree()) continue;
            if ((vi.Layers & DirtAreas.EditorOnlyLayer) != 0 && vi is not MeshInstance3D) continue;
            var a = vi.GlobalTransform * vi.GetAabb();
            box = any ? box.Merge(a) : a; any = true;
        }
        return box;
    }
}
