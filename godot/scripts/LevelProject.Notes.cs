using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor;

/// <summary>The editor's own notes beside an exported scene, taken back on import.</summary>
public partial class LevelProject
{
    /// <summary>Title, description, badge, the locked and hidden pieces, the walls with an opening and the pools as one line, for the
    /// exported scene's .dsme file.</summary>
    public string EditorNotes(IEnumerable<PlacedObject> objects, IEnumerable<WaterLayer.Body> water = null)
    {
        var pools = new JsonArray((water ?? Array.Empty<WaterLayer.Body>()).Where(b => b.Pool).Select(b => (JsonNode)new JsonArray(b.X0, b.Y0, b.X1, b.Y1, Math.Round(b.Level, 1), b.Group)).ToArray());
        var openings = new JsonArray(objects.Where(o => Slabs.IsOpening(o.PrefabId)).Select(o => (JsonNode)o.ToJson()).ToArray());
        JsonArray Which(Func<PlacedObject, bool> pick) => new(objects.Where(pick).Select(o => (JsonNode)new JsonArray(o.PrefabId, Math.Round(o.Position.X, 1), Math.Round(o.Position.Y, 1), Math.Round(o.Position.Z, 1))).ToArray());
        return new JsonObject { ["title"] = Title, ["description"] = Description, ["badge"] = Badge, ["locked"] = Which(o => o.Locked), ["hidden"] = Which(o => o.Hidden), ["openings"] = openings, ["pools"] = pools }.ToJsonString();
    }

    /// <summary>The same back into an imported level; pieces are found by kind and place (5 cm). False: nothing usable in it.</summary>
    public bool TakeEditorNotes(string line)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(line) || JsonNode.Parse(line) is not JsonObject d) return false;
            if ((string)d["description"] is string about) Description = about;
            Badge = (bool?)d["badge"] ?? Badge;
            foreach (var w in d["openings"] as JsonArray ?? new())
            {   // a wall with a door or window goes out as the plain walls it is made of: one piece again, when all of them still stand there
                var whole = PlacedObject.FromJson(w); var parts = new List<PlacedObject>();
                foreach (var part in Slabs.Plain(new[] { whole }))
                    if (Objects.FirstOrDefault(o => !parts.Contains(o) && o.Prefab?.Kind == PrefabKind.Mesh && (o.Position + o.TurnedOffset()).DistanceTo(part.Position + part.TurnedOffset()) < 5
                                                    && Math.Abs(o.Size.X * o.Size.Y * o.Size.Z / Math.Max(1, part.Size.X * part.Size.Y * part.Size.Z) - 1) < 0.05) is { } same) parts.Add(same);
                    else { parts = null; break; }
                if (parts is not { Count: > 0 }) continue;
                Objects[Objects.IndexOf(parts[0])] = whole; Objects.RemoveAll(parts.Contains);
            }
            int free = Water.Select(b => b.Group).DefaultIfEmpty(0).Max();
            foreach (var pool in (d["pools"] as JsonArray ?? new()).GroupBy(b => (int)b[5] > 0 ? (int)b[5] : -1 - b.GetElementIndex()))
            {   // water read back from the picture knows no pools: what lies in one of ours at its height is that pool
                free++;
                for (int i = 0; i < Water.Count; i++)
                    if (Water[i] is var b && !b.Pool && pool.Any(q => (b.X0 + b.X1) / 2 is var mx && (b.Y0 + b.Y1) / 2 is var my && mx >= (int)q[0] && mx <= (int)q[2] && my >= (int)q[1] && my <= (int)q[3] && Math.Abs(b.Level - (double)q[4]) < 5))
                        Water[i] = b with { Pool = true, Group = free };
            }
            void Each(string key, Action<PlacedObject> set)
            {
                foreach (var w in d[key] as JsonArray ?? new())
                {
                    var at = new Godot.Vector3((float)w[1], (float)w[2], (float)w[3]);
                    var o = Objects.Where(o => o.PrefabId == (string)w[0]).OrderBy(o => o.Position.DistanceTo(at)).FirstOrDefault();
                    if (o != null && o.Position.DistanceTo(at) < 5) set(o);
                }
            }
            Each("locked", o => o.Locked = true); Each("hidden", o => o.Hidden = true);
            return true;
        }
        catch (Exception) { return false; }
    }
}
