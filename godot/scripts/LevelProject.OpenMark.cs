using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor;

/// <summary>Which window has the level open, and whether another one saved it meanwhile.</summary>
public partial class LevelProject
{
    // ---- which window has the level open
    string OpenMark => System.IO.Path.Combine(Folder, ".open");

    /// <summary>Another editor window has the level open now (nothing is marked).</summary>
    public bool OpenElsewhere()
    {
        try
        {
            if (IsTemporary || !File.Exists(OpenMark) || !int.TryParse(File.ReadAllText(OpenMark), out int pid) || pid == System.Environment.ProcessId) return false;
            return System.Diagnostics.Process.GetProcessById(pid).ProcessName == System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>Mark the level as open here. Says whether it is open in another editor window, or was left open by one that did
    /// not close properly.</summary>
    public (bool Elsewhere, bool Crashed) MarkOpen()
    {
        if (IsTemporary) return (false, false);
        bool elsewhere = false, crashed = false;
        try
        {
            if (File.Exists(OpenMark))
            {
                var me = System.Diagnostics.Process.GetCurrentProcess();
                if (int.TryParse(File.ReadAllText(OpenMark), out int pid) && pid != me.Id)
                {
                    try { elsewhere = System.Diagnostics.Process.GetProcessById(pid).ProcessName == me.ProcessName; } catch (ArgumentException) { }
                    crashed = !elsewhere;
                }
            }
            if (!elsewhere) File.WriteAllText(OpenMark, System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // a read-only folder: the save says so
        return (elsewhere, crashed);
    }

    public void MarkClosed()
    {
        if (IsTemporary) return;
        try { if (File.Exists(OpenMark) && File.ReadAllText(OpenMark) == System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture)) File.Delete(OpenMark); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A level file's content without what changes on every save (its date, the camera, the last export).</summary>
    static string ContentKey(JsonObject root)
    {
        var c = root.DeepClone().AsObject();
        foreach (var k in new[] { "modified", "camera", "last_exported", "exported_scene" }) c.Remove(k);
        return c.ToJsonString();
    }
    static string ContentKeyOf(string file) { try { return ContentKey(JsonNode.Parse(File.ReadAllText(file)).AsObject()); } catch { return null; } }

    string _diskStamp;   // level.json's date as this window last read or wrote it
    static string StampOf(string file) { try { return File.Exists(file) ? (string)JsonNode.Parse(File.ReadAllText(file))["modified"] : null; } catch { return null; } }
    /// <summary>The last Save replaced a level.json another window had written meanwhile (it is kept in backups).</summary>
    public bool ReplacedOther { get; private set; }

    /// <summary>Another program has written level.json since this one read or wrote it.</summary>
    public bool ChangedOnDisk => !IsTemporary && StampOf(LevelPath) != _diskStamp;
}
