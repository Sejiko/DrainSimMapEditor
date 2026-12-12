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
            if (p.IsDirt || p.Kind == PrefabKind.WaterFill) continue;
            GD.Print($"[icons] {p.Id}");
            var o = PlacedObject.Create(p, Vector3.Zero);
            var look = _objects.BuildLook(o);
            look.Transform = Transform3D.Identity;
            foreach (var b in look.FindChildren("*", nameof(StaticBody3D), true, false)) b.QueueFree();
            vp.AddChild(look);
            for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);   // skeleton poses, instances
            var box = Bounds(look);
            if (box.Size.LengthSquared() < 1e-6f) { vp.RemoveChild(look); look.Free(); continue; }
            // seen from the front-left above (the game's front is +X in Godot local, its left is -Z)
            var dirv = new Vector3(1f, 0.75f, -0.85f).Normalized();
            float r = box.Size.Length() / 2;
            cam.LookAtFromPosition(box.GetCenter() + dirv * (r / Mathf.Sin(Mathf.DegToRad(cam.Fov / 2)) * 1.02f), box.GetCenter());
            cam.Near = 0.01f; cam.Far = r * 20 + 10;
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
