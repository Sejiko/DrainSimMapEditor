using System.IO;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Folders the editor reads with plain file access (textures, icons; models go through ResourceLoader). From the Godot project they are
/// the project's own folders; an exported build ships them loose next to the program (see .github/workflows/release.yml),
/// because files packed into the .pck cannot be read with System.IO.</summary>
public static class LooseFiles
{
    /// <summary>The real path of a res:// path such as "res://assets/models".</summary>
    public static string Path(string res)
    {
        if (OS.HasFeature("editor")) return ProjectSettings.GlobalizePath(res);
        string dir = System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        return System.IO.Path.Combine(dir, res.Replace("res://", "").Replace('/', System.IO.Path.DirectorySeparatorChar));
    }
}
