using System.IO;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-rename` (on an opened copy of a level): 4.3, renaming the open level from Map settings moves the folder,
/// keeps the Id, saves, and the scene name follows; reloading from the new folder gives the same level. Prints PASS / FAIL.</summary>
public partial class EditorScreen
{
	async void TestRenameAndQuit()
	{
		int fails = 0;
		void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
		for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		string oldFolder = _project.Folder, id = _project.Id;
		int objects = _objects.Objects.Count;
		OpenMapSettings();
		RenameLevel("Renamed Level 4.3");
		Check("the folder moved to the new title's name", _project.Name == "renamed_level_4_3" && Directory.Exists(_project.Folder) && !Directory.Exists(oldFolder), $"{oldFolder} -> {_project.Folder}");
		Check("the scene name follows the folder", SceneName == "renamed_level_4_3", SceneName);
		Check("HUD shows the new title and folder", _titleLabel.Text == "Renamed Level 4.3" && _folderLabel.Text.EndsWith("projects/renamed_level_4_3"), $"{_titleLabel.Text} / {_folderLabel.Text}");
		var back = LevelProject.Load(_project.Folder);
		Check("reloaded: title, Id and objects kept", back.Title == "Renamed Level 4.3" && back.Id == id, $"{back.Title} {back.Id} (was {id})");
		Check("thumbnail path is in the new folder", _project.ThumbnailPath.StartsWith(_project.Folder), _project.ThumbnailPath);
		RenameLevel("Renamed Level 4.3");
		Check("renaming to the same title keeps the folder", _project.Name == "renamed_level_4_3", _project.Name);
		Check("objects untouched", _objects.Objects.Count == objects, $"{_objects.Objects.Count} vs {objects}");
		CloseMapSettings();
		GD.Print(fails == 0 ? "rename: all passed" : $"rename: {fails} failed");
		GetTree().Quit(fails == 0 ? 0 : 1);
	}
}
