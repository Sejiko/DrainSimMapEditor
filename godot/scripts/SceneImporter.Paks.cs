using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Models and levels from the user's paks.</summary>
public partial class SceneImporter
{
    /// <summary>A mesh outside the game's own content (/Game, /Engine): a model from a mounted pak.</summary>
    static bool IsPakAsset(string asset) => asset.Length > 0 && asset != "None" && !asset.StartsWith("/Game/", StringComparison.Ordinal)
                                            && !asset.StartsWith("/Engine/", StringComparison.Ordinal) && !asset.StartsWith("/Script/", StringComparison.Ordinal);

    Dictionary<string, (Paks.PakInfo Pak, Paks.PakModel Model)> _pakModels;
    (Paks.PakInfo Pak, Paks.PakModel Model) PakModelFor(string asset)
    {
        if (_pakModels == null)
        {
            _pakModels = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pak in Paks.PakLibrary.Paks)
                foreach (var m in pak.Models)
                    _pakModels.TryAdd(m.Asset, (pak, m));
        }
        return _pakModels.TryGetValue(asset, out var r) ? r : default;
    }

    void AddPak(JsonNode a, (Paks.PakInfo Pak, Paks.PakModel Model) m)
    {
        if (AddPakAt(m, Translation(a), QuatOf(a), Scale(a)) is not { } o) return;
        o.BlocksWater = !TagsOf(a).Contains("FluxHide");   // many maps stand on a pak model: the water's ground
        KeepRest(o, a, SceneExporter.OwnMeshActor(o, "", ""));
    }

    PlacedObject AddPakAt((Paks.PakInfo Pak, Paks.PakModel Model) m, Vector3 at, (double x, double y, double z, double w) q, Vector3 scale)
    {
        var p = Prefabs.Get(Paks.PakLibrary.IdOf(m.Pak, m.Model));
        if (p == null) { Skip($"{ShortName(m.Model.Asset)} (pak model)"); return null; }
        var o = PlacedObject.Create(p, at);
        Turn(o, q);
        o.Size = new Vector3(p.Size.X * scale.X, p.Size.Y * scale.Y, p.Size.Z * scale.Z);
        Objects.Add(o);
        return o;
    }

    /// <summary>The scene loads a level from a pak as its world: its placed models and foliage become pak objects (the pak
    /// must be in the library), its lights are listed as left out.</summary>
    void ReadPakLevel()
    {
        string plugin = CustomLevel.TrimStart('/').Split('/')[0];
        var pak = Paks.PakLibrary.ByPlugin(plugin);
        if (pak == null || !pak.Ok || pak.Missing)
        {
            string file = MountedPaks.FirstOrDefault() ?? plugin + ".pak";
            NeededPaks[plugin] = 0;
            Notes.Add($"The scene is built in the level {CustomLevel} from {file}. Add {file} under Paks and import again to get its models.");
            return;
        }
        using var pakFile = Paks.PakFile.Open(pak.Path);
        var content = new Paks.PakContent(pakFile, pak.Plugin);
        var level = Paks.PakLevel.Read(content, CustomLevel);
        if (level == null) { Notes.Add($"{pak.FileName} has no level {CustomLevel}: its models are not imported."); return; }
        var own = level.Placements.Where(x => !x.Foliage).ToList();
        var foliage = level.Placements.Where(x => x.Foliage).ToList();
        foreach (var x in foliage.Where(x => PakModelFor(x.Mesh).Model == null)) Skip($"{ShortName(x.Mesh)} (not among the pak's models)");
        foliage.RemoveAll(x => PakModelFor(x.Mesh).Model == null);   // (they take no room from the others)
        int room = Math.Max(0, LevelBudget - own.Count), placed = 0, missing = 0, foliageLeft = 0;
        if (foliage.Count > room)
        {   // the biggest copies first: trees and bushes stay, grass goes
            double Big(Paks.LevelPlacement x) =>
                PakModelFor(x.Mesh).Model is { } m ? (m.Max - m.Min).Length() * Math.Max(Math.Abs(x.Sx), Math.Max(Math.Abs(x.Sy), Math.Abs(x.Sz))) : 0;
            foliageLeft = foliage.Count - room;
            foliage = foliage.OrderByDescending(Big).Take(room).ToList();
        }
        foreach (var x in own.Concat(foliage))
        {
            var m = PakModelFor(x.Mesh);
            if (m.Model == null) { missing++; Skip($"{ShortName(x.Mesh)} (not among the pak's models)"); continue; }
            var at = _customAt + new Vector3((float)x.X, (float)x.Y, (float)x.Z);
            if (AddPakAt(m, at, x.Quat, new Vector3((float)Math.Abs(x.Sx), (float)Math.Abs(x.Sy), (float)Math.Abs(x.Sz))) != null) placed++;
        }
        foreach (var (cls, n) in level.Other) Skipped[$"{cls} (in the level)"] = n;
        Notes.Add($"The scene is built in the level {CustomLevel} from {pak.FileName}: {placed} of its models are placed " +
                  $"({own.Count} models, {foliage.Count} foliage copies)." +
                  (foliageLeft > 0 ? $" {foliageLeft} smaller foliage copies (grass, ...) are left out, to keep the editor fast." : "") +
                  (level.Unreadable > 0 ? $" {level.Unreadable} parts could not be read." : ""));
    }
}
