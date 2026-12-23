using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-water-sweep`: sweeping standing water on open ground (no walls), and while the camera stands inside the box.</summary>
public partial class EditorScreen
{
	async void TestWaterSweepAndQuit()
	{
		int fails = 0;
		void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
		async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		await Frames(10);
		_objects.Objects.Clear(); _objects.Rebuild();
		double g = _dirt.SurfaceUu(0, 0);
		SetTool(Tool.Water);
		Vector2 Screen(float x, float y) => _camera.UnprojectPosition(WorldCoords.FromUnreal(x, y, g + 1));
		void Press(bool down) => HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = _aimOverride ?? Vector2.Zero });

		async Task Sweep(string what, Vector3 cam, float yaw, float pitch, (float, float) a, (float, float) b, float? yaw2 = null, float? pitch2 = null)
		{
			_water.Bodies.Clear(); _water.Rebuild();
			_camera.Set(cam, yaw, pitch); await Frames();
			_aimOverride = Screen(a.Item1, a.Item2);
			_test.LeftHeld = true; Press(true); await Frames();
			if (yaw2 != null) { _camera.Set(cam, yaw2.Value, pitch2.Value); await Frames(); }
			_aimOverride = Screen(b.Item1, b.Item2); await Frames();
			Press(false); _test.LeftHeld = null; await Frames();
			Check(what, _water.Bodies.Count > 0, $"bodies {_water.Bodies.Count}, status: {_status.Text}");
		}
		// open ground, seen from above
		await Sweep("sweep on open ground (no walls)", WorldCoords.FromUnreal(0, 0, g + 600), 0, -1.5f, (-150, -150), (150, 150));
		// standing inside the box, eye height, looking down at the start then at the far corner
		await Sweep("sweep while standing inside the box", WorldCoords.FromUnreal(0, 0, g + 170), 0, -0.9f, (-100, -100), (150, 150));
		// a big box (30 m) around the camera, the far corner aimed at on the ground far away
		// look down at the feet, press, look up to the far ground (the crosshair, as in mouse look), release
		_water.Bodies.Clear(); _water.Rebuild();
		var eye = WorldCoords.FromUnreal(0, 0, g + 170);
		var mid = GetViewport().GetVisibleRect().Size / 2;
		_camera.Set(eye, 0, -1.4f); await Frames(); _aimOverride = mid;
		_test.LeftHeld = true; Press(true); await Frames();
		_camera.Set(eye, 0, -0.08f); await Frames();
		Press(false); _test.LeftHeld = null; await Frames();
		Check("big sweep around me", _water.Bodies.Count > 0, $"bodies {_water.Bodies.Count}, status: {_status.Text}");
		var bb = _water.Bodies.Count > 0 ? _water.Bodies[0] : default;
		Check("big sweep reaches the far corner", _water.Bodies.Count > 0 && System.Math.Max(bb.X1 - bb.X0, bb.Y1 - bb.Y0) * Formats.GameUnits.Voxel > 1400, $"x {bb.X0}..{bb.X1}, y {bb.Y0}..{bb.Y1}");
		// a raised basin: a floor 1 m over the dirt, 2 m walls around it; sweep a box on the floor from inside
		_water.Bodies.Clear();
		var fl = Piece("floor", -800, 0, 800, 0, 20, 1600, 100);
		Piece("wall", -800, -800, 800, -800, 300, 30, 100); Piece("wall", 800, -800, 800, 800, 300, 30, 100);
		Piece("wall", 800, 800, -800, 800, 300, 30, 100); Piece("wall", -800, 800, -800, -800, 300, 30, 100);
		_objects.Rebuild(); await Frames(5);
		double floorTop = fl.Position.Z + fl.HalfHeightUu();
		_waterDepth = 50;
		var eye2 = WorldCoords.FromUnreal(0, 0, floorTop + 170);
		_camera.Set(eye2, 0, -1.4f); await Frames(); _aimOverride = mid;
		_test.LeftHeld = true; Press(true); await Frames();
		_camera.Set(eye2, 0.6f, -0.5f); await Frames();
		Press(false); _test.LeftHeld = null; await Frames();
		double lvl = _water.Bodies.Count > 0 ? _water.Bodies[0].Level : 0;
		Check("box on a raised floor: water stands on the floor", _water.Bodies.Count > 0 && lvl > floorTop + 30, $"bodies {_water.Bodies.Count}, level {lvl - floorTop:0} cm over the floor, status: {_status.Text}");
		{   // PO: drawn water took too long to show ("nothing to compute: the editor only draws where the water is; the
			// export computes, or Esc")
			_objects.Objects.Clear(); _objects.Rebuild(); ObjectsChanged();
			_water.Bodies.Clear(); _water.Rebuild(); await Frames(5);
			_camera.Set(WorldCoords.FromUnreal(0, 0, g + 600), 0, -1.5f); await Frames();
			_aimOverride = Screen(-300, -300);
			_test.LeftHeld = true; Press(true); await Frames();
			_aimOverride = Screen(300, 300); await Frames();
			int passes0 = _water.PassesStarted;
			ulong t0 = Time.GetTicksUsec();
			Press(false); _test.LeftHeld = null;
			double ms = (Time.GetTicksUsec() - t0) / 1000.0;
			bool atOnce = _water.Bodies.Count > 0 && _water.BoxCount == 1;
			await Frames(30);
			Check("water box: drawn at once on letting go, no whole-map pass", atOnce && _water.PassesStarted == passes0 && _water.BoxCount == 1,
				  $"boxes {_water.BoxCount}, passes {_water.PassesStarted - passes0}, release took {ms:0.0} ms, status: {_status.Text}");
			ToggleEscMenu(true);
			int waited = 0; while (!_water.ExactShown && waited < 600) { await Frames(1); waited++; }
			Check("Esc: the exact water (the export's pass) replaces the box", _water.ExactShown && _water.BoxCount == 0 && _water.PassesStarted == passes0 + 1, $"after {waited} frames, boxes {_water.BoxCount}");
			// the exact water is out of date once a wall moves: back to the boxes
			var wl = Piece("wall", 600, -300, 600, 300, 300, 30, 0); _objects.Rebuild(); ObjectsChanged(); await Frames(3);
			Check("a wall placed with the exact water shown: back to the box water", !_water.ExactShown && _water.BoxCount == 1, $"exact {_water.ExactShown}");
			// PO: walls dragged lagged (19 ms of water redraw on release): the water is drawn as placed, a moved wall leaves it
			wl.Position += new Vector3(100, 0, 0); _objects.Rebuild(); ObjectsChanged();
			Check("a moved wall does not redraw the water (drawn as placed)", !_waterStale, "");
			ToggleEscMenu(false); _water.Rebuild(); await Frames();
			Check("the next change draws boxes again", !_water.ExactShown && _water.BoxCount == 1, "");
		}
		GD.Print(fails == 0 ? "WATER SWEEP ALL PASS" : $"WATER SWEEP {fails} FAILED");
		GetTree().Quit(fails);
	}
}
