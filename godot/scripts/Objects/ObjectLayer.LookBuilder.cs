using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

public partial class ObjectLayer
{
    /// <summary>Builds the node of one piece: its look, and its colliders unless it is a ghost (in hand).</summary>
    sealed class LookBuilder
    {
        public readonly Node3D Root;
        readonly PlacedObject _o;
        readonly Prefab _p;
        readonly bool _ghost, _ok;   // in hand; it can be placed here
        readonly Vector3 _size;      // x = length, y = height, z = width (m)
        readonly Vector3 _c0;        // the box's centre
        readonly float _bottom;
        readonly Color _color;
        readonly StandardMaterial3D _mat, _dark;
        readonly Node3D _shift;
        Node3D _target;              // where Part adds to

        public LookBuilder(PlacedObject o, bool ghost, bool ok)
        {
            _o = o; _p = o.Prefab; _ghost = ghost; _ok = ok;
            Root = new Node3D { Name = _p?.Id ?? "object", Transform = o.GodotTransform() };
            if (_p == null) return;
            _size = o.GodotSize;
            _color = _p.Kind == PrefabKind.Mesh ? Prefabs.Material(o.Material).Color : Prefabs.ColorOf(_p);
            _mat = Mat(_color);
            if (_p.Kind == PrefabKind.Mesh && !ghost && PaintMaterials.Make(o.Material, _color) is StandardMaterial3D painted)
                _mat = painted;   // the paint material's texture (or metal)
            _dark = Mat(_color.Darkened(0.35f));
            // models stand on the pivot (game objects, spawns) or are centred on it (basic shapes)
            var off = o.ScaledOffset;
            var middle = new Vector3(off.X / 100, off.Z / 100, off.Y / 100);   // model centre in Godot local axes
            _bottom = middle.Y - _size.Y / 2;
            // everything is drawn around the box centre horizontally: a node shifted to the measured centre
            _shift = new Node3D { Name = "Model", Position = new Vector3(middle.X, 0, middle.Z) };
            Root.AddChild(_shift);
            _c0 = new Vector3(0, middle.Y, 0);
            _target = _shift;
            Draw();
        }

        void Draw()
        {
            if (_p.Id == "ladder") DrawLadderBalls();
            bool slabbed = Slabs.IsSlabbed(_p.Id);
            if (slabbed) DrawSlabs();
            else if (_p.Id == Snowman.Id) DrawSnowman();
            else if (!DrawPakModel() && !DrawAssetModel() && !(_p.Kind == PrefabKind.Game && DetailModel(_p.Id, _size, _c0, _bottom, Mat, _mat, _dark, Part, Cyl))) DrawShape();
            DrawSpout();
            if (_p.Hangs && _p.Id != "water_source")   // where it hangs above: a thin line down to the aimed surface
            {
                float drop = _p.Lift / 100f;
                Part(Cyl(0.015f, drop), new Vector3(0, -drop / 2, 0), Mat(_color with { A = 1 }), null, editorOnly: true);
                Part(Cyl(0.15f, 0.02f), new Vector3(0, -drop + 0.01f, 0), Mat(_color with { A = 1 }), null, editorOnly: true);
            }
            if (_p.Id == CrumblingWall.Id && CrumblingWall.Hollow(_o.Size)) AddCracks(_target, _size, _c0);
            if (BoxMarkers && !_ghost && _p.Kind == PrefabKind.Game) AddBoxMarkers(_target, _p, _size, _c0);
            if (!_ghost && _p.Kind == PrefabKind.Mesh)
            {   // water passes: the whole piece, or the part above a door or window
                var parts = Slabs.IsSlabbed(_p.Id) ? Slabs.Of(_p.Id, _o.Size) : null;
                bool door = Slabs.IsOpening(_p.Id) && parts is { Count: > 2 };
                if (!_o.BlocksWater || door)
                {
                    if (parts == null) AddWaterTint(_target, _size, _c0);
                    else foreach (var s in _o.BlocksWater ? parts.GetRange(2, 1) : parts.Where(s => s.X.X > 0.99f && s.Z.Z > 0.99f)) AddWaterTint(_target, new Vector3(s.Size.X, s.Size.Z, s.Size.Y) / 100, _c0 + new Vector3(s.Centre.X, s.Centre.Z, s.Centre.Y) / 100);
                }
                if (!_o.BlocksWater) AddWaterMark(_target, _size, new Transform3D(Basis.Identity, _c0));
                else if (door)
                    AddWaterMark(_target, new Vector3(parts[2].Size.X, parts[2].Size.Z, parts[2].Size.Y) / 100, new Transform3D(Basis.Identity, _c0 + new Vector3(parts[2].Centre.X, parts[2].Centre.Z, parts[2].Centre.Y) / 100));
            }
            if (!slabbed) Collider(new BoxShape3D { Size = new Vector3(Mathf.Max(_size.X, 0.2f), Mathf.Max(_size.Y, 0.2f), Mathf.Max(_size.Z, 0.2f)) }, _c0, _p.Shape == PrefabShape.Steps ? PickLayer : PickLayer | WalkLayer);
            if (_p.Shape == PrefabShape.Steps)   // walked up like the steps are drawn: low at -X, high at +X
            {
                var h = _size / 2;
                Collider(new ConvexPolygonShape3D { Points = new Vector3[] { new(-h.X, -h.Y, -h.Z), new(-h.X, -h.Y, h.Z), new(h.X, -h.Y, -h.Z), new(h.X, -h.Y, h.Z), new(h.X, h.Y, -h.Z), new(h.X, h.Y, h.Z) } }, _c0, WalkLayer);
            }
        }

        StandardMaterial3D Mat(Color c) => Shared($"mat|{c}|{_ghost}|{_ok}", () =>
        {
            var m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.85f };
            if (_ghost)
            {
                m.AlbedoColor = (_ok ? c : Ui.UiTheme.Error) with { A = 0.45f };
                m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                m.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            }
            return m;
        });

        void Part(Mesh mesh, Vector3 at, StandardMaterial3D m = null, Vector3? rot = null, bool editorOnly = false)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = m ?? _mat, Position = at };
            if (rot.HasValue) mi.RotationDegrees = rot.Value;
            if (_ghost || editorOnly) mi.Layers = DirtAreas.EditorOnlyLayer;
            _target.AddChild(mi);
        }

        void Collider(Shape3D shape, Vector3 at, uint layers = PickLayer | WalkLayer)
        {
            if (_ghost) return;
            var body = new StaticBody3D { CollisionLayer = layers, CollisionMask = 0, Position = at };
            body.AddChild(new CollisionShape3D { Shape = shape });
            _shift.AddChild(body);
        }

        static CylinderMesh Cyl(float r, float h, float top = -1) => new() { TopRadius = top < 0 ? r : top, BottomRadius = r, Height = h, RadialSegments = 24 };

        /// <summary>A ladder's dirt balls on its +Y face (each with a small dirt blocker core in the export).</summary>
        void DrawLadderBalls()
        {
            float r = Prefabs.ClimbBallR / 100, outC = (Prefabs.ClimbOut - Prefabs.ClimbBallR) / 100, face = _size.Z / 2;
            var soil = Mat(Prefabs.Material("soil").Color);
            foreach (var (across, top) in LadderBalls(_o.Size.Z))
                Part(new SphereMesh { Radius = r, Height = 2 * r }, _c0 + new Vector3(across / 100, -_size.Y / 2 + top / 100 - r, face + outC), soil);
        }

        /// <summary>The concrete spawn pad the export puts under the player (SceneExporter.SpawnPadSize/Thick, top 5 cm above the feet).</summary>
        void SpawnPad()
        {
            float pad = (float)SceneExporter.SpawnPadSize / 100, padT = (float)SceneExporter.SpawnPadThick / 100;
            Part(new BoxMesh { Size = new Vector3(pad, padT, pad) }, new Vector3(0, _bottom + 0.05f - padT / 2, 0), Mat(new Color(0.62f, 0.62f, 0.60f)));
        }

        /// <summary>Hollow pieces of wall slabs: the same slabs as the export, each with its own collider (aim inside to add dirt).</summary>
        void DrawSlabs()
        {
            static Vector3 G(Vector3 u) => new(u.X, u.Z, u.Y);
            var slabMat = _p.Kind == PrefabKind.Mesh || _ghost ? _mat : PaintMaterials.Make("concrete", Prefabs.Material("concrete").Color) ?? _mat;   // the funnel: concrete
            foreach (var sl in Slabs.Of(_p.Id, _o.Size))
            {
                var b = new Basis(G(sl.X), G(sl.Z), G(sl.Y));
                var gs = new Vector3(sl.Size.X, sl.Size.Z, sl.Size.Y) / 100;
                var at = G(sl.Centre) / 100;   // pivot-relative (these pieces have no sideways centre offset)
                var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = gs }, MaterialOverride = slabMat, Transform = new Transform3D(b, at) };
                if (_ghost) mi.Layers = DirtAreas.EditorOnlyLayer;
                _shift.AddChild(mi);
                if (!_ghost)
                {
                    var body = new StaticBody3D { CollisionLayer = PickLayer | WalkLayer, CollisionMask = 0, Transform = new Transform3D(b, at) };
                    body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = gs } });
                    _shift.AddChild(body);
                }
            }
            if (_p.Id == "spillway") Part(Cyl(Mathf.Min(_size.X, _size.Z) * 0.18f, 0.02f), new Vector3(0, 0.01f, 0), _dark);   // the drain in the throat
        }

        /// <summary>Snowwie: the same parts as the export (basic shapes, the shovel drawn as handle and blade), one box to pick him.</summary>
        void DrawSnowman()
        {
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
                if (_ghost) mi.Layers = DirtAreas.EditorOnlyLayer;
                _shift.AddChild(mi);
            }
            foreach (var sp in Snowman.Of(_o.Size))
            {
                if (sp.Shape != Snowman.Shape.Shovel) { Draw(sp, Transform3D.Identity); continue; }
                var frame = new Transform3D(new Basis(G(sp.X), G(sp.Z), G(sp.Y)), G(sp.Centre) / 100);
                foreach (var part in Snowman.ShovelLook(sp.Size)) Draw(part, frame);
            }
            Collider(new BoxShape3D { Size = _size }, _c0);
        }

        /// <summary>A pak model: its own shape around its own origin (the pivot), stretched with the object's size.</summary>
        bool DrawPakModel()
        {
            if (_p.Kind != PrefabKind.Pak || Paks.PakLibrary.GodotMesh(_p.Id) is not ArrayMesh pakMesh) return false;
            var k = new Vector3(_o.Size.X / _p.Size.X, _o.Size.Z / _p.Size.Z, _o.Size.Y / _p.Size.Y);
            var sOff = _o.ScaledOffset;
            var mi = new MeshInstance3D { Mesh = pakMesh, Scale = k, Position = new Vector3(-sOff.X / 100, 0, -sOff.Y / 100) };
            if (_ghost) { mi.MaterialOverride = _mat; mi.Layers = DirtAreas.EditorOnlyLayer; mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; }
            _shift.AddChild(mi);
            return true;
        }

        /// <summary>A downloaded stand-in model (assets/models) instead of the drawn shape; in hand (ghost) half see-through, red where it cannot be placed.</summary>
        bool DrawAssetModel()
        {
            if (_p.Kind is not (PrefabKind.Game or PrefabKind.PlayerStart) || AssetModels.Fitted(_p.Id, _size, _bottom) is not Node3D model) return false;
            if (_ghost)
            {
                var red = _ok ? null : Shared("ghost-red", () => new StandardMaterial3D { AlbedoColor = Ui.UiTheme.Error with { A = 0.5f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                                                               ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
                foreach (var g in model.FindChildren("*", nameof(GeometryInstance3D), true, false).Cast<GeometryInstance3D>())
                {
                    g.Transparency = 0.45f; g.Layers = DirtAreas.EditorOnlyLayer; g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    g.MaterialOverlay = red;
                }
            }
            _target.AddChild(model);
            if (_p.Kind == PrefabKind.PlayerStart) SpawnPad();
            return true;
        }

        void DrawShape()
        {
            switch (_p.Shape)
            {
                case PrefabShape.Box:
                    Part(new BoxMesh { Size = _size }, _c0);
                    break;
                case PrefabShape.Cylinder:
                    Part(Cyl(_size.X / 2, _size.Y), _c0);
                    break;
                case PrefabShape.Sphere:
                    Part(new SphereMesh { Radius = _size.X / 2, Height = _size.Y }, _c0);
                    break;
                case PrefabShape.Cone:
                    Part(Cyl(_size.X / 2, _size.Y, 0.02f), _c0);
                    if (_p.Kind != PrefabKind.Mesh) Part(Cyl(_size.X / 2 * 1.1f, 0.03f), new Vector3(0, _bottom + 0.015f, 0), _dark);   // traffic cone's foot
                    break;
                case PrefabShape.Pipe:   // lying along its length (local x)
                    float pr = Mathf.Min(_size.Y, _size.Z) / 2;
                    Part(Cyl(pr, _size.X), new Vector3(0, _bottom + pr, 0), null, new Vector3(0, 0, 90));
                    Part(Cyl(pr * 0.7f, _size.X * 1.002f), new Vector3(0, _bottom + pr, 0), _dark, new Vector3(0, 0, 90));
                    break;
                case PrefabShape.Tree:
                    Part(Cyl(_size.X * 0.05f, _size.Y * 0.5f), new Vector3(0, _bottom + _size.Y * 0.25f, 0), Mat(new Color(0.40f, 0.30f, 0.20f)));
                    Part(new SphereMesh { Radius = _size.X / 2, Height = _size.Y * 0.65f }, new Vector3(0, _bottom + _size.Y * 0.66f, 0));
                    break;
                case PrefabShape.Fir:
                    Part(Cyl(_size.X * 0.05f, _size.Y * 0.25f), new Vector3(0, _bottom + _size.Y * 0.125f, 0), Mat(new Color(0.38f, 0.28f, 0.18f)));
                    Part(Cyl(_size.X / 2, _size.Y * 0.85f, 0.05f), new Vector3(0, _bottom + _size.Y * 0.575f, 0));
                    break;
                case PrefabShape.Steps:
                    for (int k = 0; k < 6; k++)
                    {
                        float h = _size.Y * (k + 1) / 6, l = _size.X / 6;
                        Part(new BoxMesh { Size = new Vector3(l, h, _size.Z) }, new Vector3(-_size.X / 2 + l * (k + 0.5f), _bottom + h / 2, 0));
                    }
                    break;
                case PrefabShape.Lamp: DrawLamp(); break;
                case PrefabShape.Spot: DrawSpot(); break;
                case PrefabShape.Plate: DrawPlate(); break;
                case PrefabShape.Zone: DrawZone(); break;
                case PrefabShape.Glow: DrawGlow(); break;   // lights and water sources: see-through, no shadow
                case PrefabShape.Capsule:   // player start: a person-sized capsule, with a nose showing the facing
                    Part(new CapsuleMesh { Radius = _size.X / 2, Height = _size.Y }, _c0);
                    Part(new BoxMesh { Size = new Vector3(0.12f, 0.12f, 0.25f) }, new Vector3(0, _size.Y * 0.85f, _size.Z / 2), _dark);   // nose turned 90 deg right (owner review)
                    SpawnPad();
                    break;
                case PrefabShape.Truck: DrawTruck(); break;
            }
        }

        /// <summary>Pole on the pivot, an arm out to the far side of the box, the light at its end.</summary>
        void DrawLamp()
        {
            var pivot = new Vector3(-_shift.Position.X, 0, -_shift.Position.Z);
            float top = _bottom + _size.Y, r = 0.07f;
            var glass = Mat(new Color(1f, 0.95f, 0.7f));
            if (_bottom < 0.5f) Part(Cyl(r, top - Mathf.Max(_bottom, 0)), new Vector3(pivot.X, (top + Mathf.Max(_bottom, 0)) / 2, pivot.Z), _dark);
            else Part(Cyl(0.015f, _bottom), new Vector3(pivot.X, _bottom / 2, pivot.Z), _dark, editorOnly: true);   // hangs: guide to the ground
            var far = new Vector3(Mathf.Abs(pivot.X) > 0.3f ? -Mathf.Sign(pivot.X) * (_size.X / 2 - 0.15f) : pivot.X, 0,
                                  Mathf.Abs(pivot.Z) > 0.3f ? -Mathf.Sign(pivot.Z) * (_size.Z / 2 - 0.15f) : pivot.Z);
            var arm = new Vector3(far.X - pivot.X, 0, far.Z - pivot.Z);
            if (arm.Length() > 0.3f)
            {
                var armMid = new Vector3((pivot.X + far.X) / 2, top - 0.08f, (pivot.Z + far.Z) / 2);
                Part(new BoxMesh { Size = new Vector3(Mathf.Abs(arm.X) + 0.1f, 0.1f, Mathf.Abs(arm.Z) + 0.1f) }, armMid, _dark);
                Part(new BoxMesh { Size = new Vector3(0.45f, 0.14f, 0.45f) }, new Vector3(far.X, top - 0.2f, far.Z), glass);
            }
            else   // a lantern on top of the post
                Part(new BoxMesh { Size = new Vector3(0.3f, Mathf.Min(0.45f, _size.Y * 0.2f), 0.3f) }, new Vector3(pivot.X, top - Mathf.Min(0.45f, _size.Y * 0.2f) / 2 - 0.05f, pivot.Z), glass);
        }

        /// <summary>A lamp housing on the surface (local x = out of it) and its beam (editor only).</summary>
        void DrawSpot()
        {
            Part(new BoxMesh { Size = _size }, _c0, _dark);
            Part(Cyl(_size.Y * 0.4f, 0.02f), new Vector3(_size.X / 2 + 0.011f, _c0.Y, 0) + _c0 with { Y = 0 }, Mat(new Color(1f, 0.95f, 0.7f)), new Vector3(0, 0, 90));
            var beam = Shared("beam", () => new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.93f, 0.6f, 0.18f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            });
            Part(Cyl(0.6f, 1.6f, 0.08f), new Vector3(_size.X / 2 + 0.8f, _c0.Y, 0) + _c0 with { Y = 0 }, beam, new Vector3(0, 0, 90), editorOnly: true);
        }

        /// <summary>A square that lies on the surface (local x = out of the surface), with an arrow showing the spray.</summary>
        void DrawPlate()
        {
            Part(new BoxMesh { Size = _size }, _c0);
            var am = Mat(new Color(0.4f, 0.8f, 1f));
            Part(Cyl(0.02f, 0.4f), new Vector3(_size.X + 0.2f, _c0.Y, 0), am, new Vector3(0, 0, 90), editorOnly: true);
            Part(Cyl(0.07f, 0.14f, 0.005f), new Vector3(_size.X + 0.45f, _c0.Y, 0), am, new Vector3(0, 0, -90), editorOnly: true);
        }

        /// <summary>Invisible in game: a see-through box with solid edges.</summary>
        void DrawZone()
        {
            // the goal box stands where it is placed (PO: it floated by its Raise); the export lifts the game's measuring
            // box by Raise, shown as a frame inside the box: the water is measured from there up
            float goalRaise = _o.Settings != null && _o.Settings.TryGetValue("Raise", out var raise) ? (float)(raise / 100) : 0;
            var zm = Shared($"zone|{_color}|{_ghost}", () => new StandardMaterial3D
            {
                AlbedoColor = _color with { A = _ghost ? 0.15f : 0.22f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            });
            Part(new BoxMesh { Size = _size }, _c0, zm, null, editorOnly: true);
            if (_p.Id == "water_sink")
            {   // the drained area: round patches inside the box, on its floor (exported one drain each)
                foreach (var (at2, d) in Slabs.DrainCircles(_o.Size))
                {
                    var disc = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = d / 200, BottomRadius = d / 200, Height = 0.02f, RadialSegments = 48 },
                        MaterialOverride = Mat(_color.Darkened(0.3f) with { A = 0.6f }), Position = _c0 + new Vector3(at2.X / 100, -_size.Y / 2 + 0.02f, at2.Y / 100),
                        Layers = DirtAreas.EditorOnlyLayer };
                    if (disc.MaterialOverride is StandardMaterial3D dm) dm.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                    _target.AddChild(disc);
                }
            }
            var em = Mat(_color with { A = 1 });
            float e = 0.03f;
            for (int sx = -1; sx <= 1; sx += 2) for (int sz = -1; sz <= 1; sz += 2)   // the 12 edges
            {
                Part(new BoxMesh { Size = new Vector3(e, _size.Y, e) }, _c0 + new Vector3(sx * _size.X / 2, 0, sz * _size.Z / 2), em, null, editorOnly: true);
                Part(new BoxMesh { Size = new Vector3(_size.X, e, e) }, _c0 + new Vector3(0, sx * _size.Y / 2, sz * _size.Z / 2), em, null, editorOnly: true);
                Part(new BoxMesh { Size = new Vector3(e, e, _size.Z) }, _c0 + new Vector3(sx * _size.X / 2, sz * _size.Y / 2, 0), em, null, editorOnly: true);
            }
            if (_p.Kind == PrefabKind.Goal && Mathf.Abs(goalRaise) > 0.005f && Mathf.Abs(goalRaise) < _size.Y)
            {
                float fy = _c0.Y - _size.Y / 2 + goalRaise;
                var fm = Mat(_color.Lightened(0.3f) with { A = 1 });
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    Part(new BoxMesh { Size = new Vector3(_size.X, e, e) }, new Vector3(_c0.X, fy, _c0.Z + sd * _size.Z / 2), fm, null, editorOnly: true);
                    Part(new BoxMesh { Size = new Vector3(e, e, _size.Z) }, new Vector3(_c0.X + sd * _size.X / 2, fy, _c0.Z), fm, null, editorOnly: true);
                }
            }
            if (_p.Id == "climb_rungs")   // the dirt balls the export makes, staggered left and right, outer side at the helper's front
                foreach (var (h, across, width) in RungLayout(_o.Size.Y, _o.Size.Z))
                {
                    float rr = width / 2;
                    Part(new SphereMesh { Radius = rr / 100, Height = 2 * rr / 100 }, _c0 + new Vector3((_o.Size.X / 2 - rr) / 100, (h - _o.Size.Z / 2 - rr) / 100, across / 100), em, null, editorOnly: true);
                }
            if (_p.Id == "nav_link")   // the hose crossing's target, 1 m along Y
                Part(new BoxMesh { Size = _size }, _c0 + new Vector3(0, 0, 1), zm, null, editorOnly: true);
            if (ZoneSymbols.Get(_p.Id) is { } sign)   // what the helper does (blockers: what they stop, crossed out), facing the camera
            {
                float side = Mathf.Clamp(Mathf.Min(_size.Y, Mathf.Max(_size.X, _size.Z)) * 0.6f, 0.5f, 1.6f);
                _target.AddChild(new Sprite3D
                {
                    Texture = sign, PixelSize = side / sign.GetWidth(), Position = _c0, Shaded = false,
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
                    Modulate = _ghost ? new Color(1, 1, 1, 0.6f) : Colors.White, Layers = DirtAreas.EditorOnlyLayer,
                });
            }
        }

        /// <summary>Lights and water sources: see-through, no shadow.</summary>
        void DrawGlow()
        {
            var g = Shared($"glow|{_color}|{_ghost}", () => new StandardMaterial3D
            {
                AlbedoColor = _color with { A = _ghost ? 0.3f : 0.55f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            });
            if (_p.Id == "point_light")   // the bulb (its pivot on the surface, local x out of it) and a dark mount plate on the surface
            {
                Part(new SphereMesh { Radius = _size.X / 2, Height = _size.Y }, _c0, g);
                var mount = Mat(new Color(0.22f, 0.23f, 0.25f));
                Part(Cyl(_size.X * 0.3f, 0.02f), _c0 - new Vector3(_size.X / 2, 0, 0), mount, new Vector3(0, 0, 90));
                Part(Cyl(0.015f, _size.X * 0.3f), _c0 - new Vector3(_size.X * 0.35f, 0, 0), mount, new Vector3(0, 0, 90));
            }
            else if (_p.Id == "flood_inflow")   // acts on a circle in game (tested): a flat disc
                Part(Cyl(_size.X / 2, Mathf.Max(_size.Y * 0.2f, 0.1f)), _c0, g);
            else if (_p.Id == "water_source") AddStream(_target, _o, _p, _size, _c0, _ghost);
            else
                Part(_size.X == _size.Z ? new SphereMesh { Radius = _size.X / 2, Height = _size.Y } : new BoxMesh { Size = _size }, _c0, g);
        }

        /// <summary>Truck spawn: a cargo van (the game's preview), cab at the front (+X), and the floor it keeps free.</summary>
        void DrawTruck()
        {
            bool alongY = _size.Z > _size.X;   // the game's van is long along Unreal Y
            float len = Mathf.Max(_size.X, _size.Z), ht = _size.Y, wid = Mathf.Min(_size.X, _size.Z);
            _target = new Node3D { Position = new Vector3(0, _bottom, 0), RotationDegrees = new Vector3(0, alongY ? -90 : 0, 0) };
            _shift.AddChild(_target);
            var body = Mat(_color); var glass = Mat(new Color(0.55f, 0.70f, 0.80f)); var tyre = Mat(new Color(0.07f, 0.07f, 0.07f));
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
            var free = Shared($"free|{_color}", () => new StandardMaterial3D
            {
                AlbedoColor = _color with { A = 0.3f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            });
            _target = Root;   // the vehicle area: 6 m (Unreal X) x 15 m (Unreal Y) centred on the spawn point, as the game's editor shows it
            Part(new PlaneMesh { Size = new Vector2((float)(SceneExporter.VehicleAreaX / 100), (float)(SceneExporter.VehicleAreaY / 100)) }, new Vector3((float)((SceneExporter.VehicleAreaMinX + SceneExporter.VehicleAreaMaxX) / 200), 0.04f,
                 (float)((SceneExporter.VehicleAreaMinY + SceneExporter.VehicleAreaMaxY) / 200)), free, null, editorOnly: true);
            _target = _shift;
        }

        /// <summary>Spout: an arrow along the push (own X / Y), longer for more speed.</summary>
        void DrawSpout()
        {
            if (_o.Settings == null || _o.Settings.GetValueOrDefault("VelocityX") == 0 && _o.Settings.GetValueOrDefault("VelocityY") == 0) return;
            var dir = new Vector3((float)_o.Settings.GetValueOrDefault("VelocityX"), 0, (float)_o.Settings.GetValueOrDefault("VelocityY"));
            float len = Mathf.Clamp(dir.Length() / 100f, 0.5f, 6f);
            var arrow = new Node3D { Position = _c0, Basis = Basis.LookingAt(dir.Normalized(), Vector3.Up) };
            var am = Mat(new Color(0.4f, 0.8f, 1f));
            var shaft = new MeshInstance3D { Mesh = Cyl(0.04f, len), MaterialOverride = am, Position = new Vector3(0, 0, -len / 2), RotationDegrees = new Vector3(90, 0, 0), Layers = DirtAreas.EditorOnlyLayer };
            var head = new MeshInstance3D { Mesh = Cyl(0.15f, 0.35f, 0.01f), MaterialOverride = am, Position = new Vector3(0, 0, -len - 0.15f), RotationDegrees = new Vector3(-90, 0, 0), Layers = DirtAreas.EditorOnlyLayer };
            arrow.AddChild(shaft); arrow.AddChild(head);
            _target.AddChild(arrow);
        }
    }
}
