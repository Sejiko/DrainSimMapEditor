using System;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>Command line: `--pak-library FILE` (another library and cache, tests), `--pak-check PAK` (print the check and
/// the models, quit), `--pak-add PAK` (check and put it in the library, quit).</summary>
public static class PakCli
{
    /// <summary>True when a pak command ran (the app quits).</summary>
    public static bool Run(string[] args, SceneTree tree)
    {
        if (App.Arg(args, "--pak-library") is string lib)
        {
            PakLibrary.LibraryFile = lib;
            PakLibrary.CacheDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(lib))!, "pak_cache");
            PakLibrary.Reset();
        }
        if (App.Arg(args, "--pak-extract") is string ex)
        {   // developer: --pak-extract PAK --match TEXT --out DIR writes the pak entries whose path contains TEXT
            var pk = PakFile.Open(ex);
            string match = App.Arg(args, "--match") ?? "", outDir = App.Arg(args, "--out") ?? ".";
            int n = 0;
            foreach (var e in pk.Entries.Where(e => e.Path.Contains(match, StringComparison.OrdinalIgnoreCase)))
            {
                var dest = System.IO.Path.Combine(outDir, PakContent.Normal(e.Path));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
                System.IO.File.WriteAllBytes(dest, pk.Read(e));
                n++;
            }
            GD.Print($"[pak] extracted {n} files to {outDir}");
            tree.Quit(0);
            return true;
        }
        string check = App.Arg(args, "--pak-check"), add = App.Arg(args, "--pak-add");
        if (check == null && add == null) return false;
        var t0 = DateTime.Now;
        var info = PakLibrary.Check(check ?? add, ProjectSettings.GlobalizePath(PakLibrary.CacheDir), PakLibrary.Paks);
        GD.Print($"[pak] {info.FileName}: {(info.Ok ? "ok" : "refused")} plugin={info.Plugin} models={info.Models.Count} " +
                 $"readable={info.Models.Count(m => m.Readable)} unusable={info.Unusable} {(DateTime.Now - t0).TotalSeconds:0.0} s");
        if (!info.Ok) GD.Print($"[pak] reason: {info.Reason}");
        if (info.Note.Length > 0) GD.Print($"[pak] note: {info.Note}");
        foreach (var m in info.Models.Take(60))
            GD.Print($"[pak]   {m.Asset} {(m.Readable ? "mesh" : "box")} size {(m.Max - m.Min).Round()} min {m.Min.Round()} colour {m.Color.ToHtml(false)}");
        if (add != null && info.Ok) PakLibrary.Put(info);
        tree.Quit(info.Ok ? 0 : 2);
        return true;
    }
}
