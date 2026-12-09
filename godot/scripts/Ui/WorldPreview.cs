using System;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// Popup with a live 3D view of a base world (its own world, so it never touches the editor): drag to orbit,
/// wheel to zoom. The blue frame marks the play area (the default dirt square).
/// </summary>
public partial class WorldPreview : Control
{
    readonly BaseWorlds.Info _world;
    readonly Action _onUse;
    Camera3D _cam;
    float _yaw = Mathf.DegToRad(225), _pitch = Mathf.DegToRad(-30), _dist = 560;
    Vector3 _target;
    bool _dragging;
    SubViewport _vp;

    public WorldPreview(BaseWorlds.Info world, Action onUse)
    {
        _world = world;
        _onUse = onUse;
        Fill(this);
        Theme = UiTheme.Shared;
        MouseFilter = MouseFilterEnum.Stop;
        AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.75f } }));

        var center = Fill(new CenterContainer());
        AddChild(center);
        var panel = new PanelContainer();
        center.AddChild(panel);
        var box = VBox(10);
        panel.AddChild(box);

        var head = HBox(12);
        var titles = VBox(2);
        titles.AddChild(Lbl(world.Name, "HeaderMedium"));
        titles.AddChild(Lbl(world.Note + (world.HasTrees ? "  Trees are not drawn in the editor yet." : ""), "Muted"));
        head.AddChild(titles);
        head.AddChild(Spacer());
        head.AddChild(Btn("Close", Close, "FlatButton"));
        box.AddChild(head);

        var container = new SubViewportContainer { Stretch = true, CustomMinimumSize = new Vector2(1120, 630), MouseFilter = MouseFilterEnum.Stop };
        _vp = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X, HandleInputLocally = false };
        container.AddChild(_vp);
        box.AddChild(container);
        container.GuiInput += OnViewInput;

        var foot = HBox(12);
        foot.AddChild(Lbl("Drag to turn   ·   Wheel to zoom   ·   Blue frame: the play area (153.6 m square)", "Muted"));
        foot.AddChild(Spacer());
        if (onUse != null) foot.AddChild(Btn("Use this world", () => { _onUse(); Close(); }, "AccentButton", 180));
        box.AddChild(foot);
    }

    /// <summary>The landscape needs to be in the tree before it loads, so the world is built here.</summary>
    public override void _Ready()
    {
        var world = _world;
        // the world: sky, sun, landscape, the play area frame
        EditorScreen.AddSkyAndSun(_vp);
        var land = new Landscape { Name = "Landscape" };
        _vp.AddChild(land);
        land.Load(world.Level);
        double groundUu = land.HeightAtUnreal(0, 0) is double h ? Math.Max(h, Formats.GameUnits.DefaultSurfaceZ) : Formats.GameUnits.DefaultSurfaceZ;
        _target = new Vector3(0, (float)(groundUu / 100), 0);
        _vp.AddChild(PlayAreaFrame(world.Level == 0 ? (float)(Formats.GameUnits.DefaultSurfaceZ / 100) : null, land));
        if (world.Level == 0)
        {
            float half = (float)(Formats.GameUnits.HalfWorld / 100);
            _vp.AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(2 * half, 2 * half) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.40f, 0.30f, 0.21f), Roughness = 1 },
                Position = new Vector3(0, (float)(Formats.GameUnits.DefaultSurfaceZ / 100), 0),
            });
            _dist = 200;
        }
        _cam = new Camera3D { Fov = 70, Far = 4000, Near = 0.5f, KeepAspect = Camera3D.KeepAspectEnum.Width };
        _vp.AddChild(_cam);
        UpdateCamera();

    }

    /// <summary>Blue line around the default dirt square, following the ground.</summary>
    static MeshInstance3D PlayAreaFrame(float? flatY, Landscape land)
    {
        double half = Formats.GameUnits.HalfWorld;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Lines);
        const int n = 64;
        Vector3 P(double x, double y)
        {
            double z = flatY.HasValue ? flatY.Value * 100 : Math.Max(land.HeightAtUnreal(x, y) ?? Formats.GameUnits.DefaultSurfaceZ, Formats.GameUnits.DefaultSurfaceZ);
            return new Vector3((float)(x / 100), (float)(z / 100) + 0.6f, (float)(y / 100));
        }
        var corners = new[] { (-half, -half), (half, -half), (half, half), (-half, half) };
        for (int c = 0; c < 4; c++)
        {
            var (x0, y0) = corners[c]; var (x1, y1) = corners[(c + 1) % 4];
            for (int i = 0; i < n; i++)
            {
                double t0 = (double)i / n, t1 = (double)(i + 1) / n;
                st.AddVertex(P(x0 + (x1 - x0) * t0, y0 + (y1 - y0) * t0));
                st.AddVertex(P(x0 + (x1 - x0) * t1, y0 + (y1 - y0) * t1));
            }
        }
        return new MeshInstance3D
        {
            Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = UiTheme.Accent, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
    }

    void OnViewInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left) _dragging = mb.Pressed;
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) _dist = Mathf.Max(40, _dist / 1.15f);
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) _dist = Mathf.Min(1200, _dist * 1.15f);
            UpdateCamera();
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            _yaw -= mm.Relative.X * 0.006f;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * 0.006f, Mathf.DegToRad(-85), Mathf.DegToRad(-3));
            UpdateCamera();
        }
    }

    void UpdateCamera()
    {
        var dir = new Vector3(Mathf.Sin(_yaw) * Mathf.Cos(_pitch), Mathf.Sin(-_pitch), Mathf.Cos(_yaw) * Mathf.Cos(_pitch));
        _cam.Position = _target + dir * _dist;
        _cam.LookAt(_target, Vector3.Up);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { Close(); GetViewport().SetInputAsHandled(); }
    }

    void Close() => QueueFree();
}
