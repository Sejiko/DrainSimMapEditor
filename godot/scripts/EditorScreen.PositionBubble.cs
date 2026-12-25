using System.Linq;
using Godot;

namespace DrainSimMapEditor;

public partial class EditorScreen
{
    /// <summary>The position bubble: the tool, the aimed point and the selection, in metres (game axes x / y / z).</summary>
    void UpdatePositionBubble()
    {
        if (_posBubble == null || !_posBubble.Visible) return;
        // the numbers of the Details panel in DrainSim's level editor (cm, flat ground is about -3141), then the height people think in
        string M(Vector3 u, float foot) => $"x {u.X:0.#;-0.#;0}   y {u.Y:0.#;-0.#;0}   z {u.Z:0.#;-0.#;0}   ({(foot - GroundAt(u.X, u.Y)) / 100:0.0;-0.0;0.0} m up)";
        string tool = _toolLabel.Text.Replace("Tool: ", "");
        if (_posTool.Text != tool) _posTool.Text = tool;
        var hit = ToolMenusOpen ? new Godot.Collections.Dictionary() : Ray(AimPoint(), uint.MaxValue);
        string aim = hit.Count > 0 && hit["position"].AsVector3() is var g ? "Aim:   " + M(new Vector3(g.X * 100, g.Z * 100, g.Y * 100), g.Y * 100) : "Aim:   (sky)";
        if (_posAim.Text != aim) _posAim.Text = aim;
        var sel = _objects.Selected;
        string s = sel.Count == 0 ? "" : sel.Count == 1 && sel.First() is var o ? $"{(o is TerrainProxy tpb ? tpb.Name : o.Prefab?.Name ?? o.PrefabId)}:   {M(o.Position, o is TerrainProxy ? o.Position.Z : (o.Position + o.TurnedOffset()).Z - o.HalfHeightUu())}" : $"{sel.Count} objects selected";
        if (_posSel.Text != s) { _posSel.Text = s; _posSel.Visible = s != ""; }
    }
}
