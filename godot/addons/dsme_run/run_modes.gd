@tool
extends EditorPlugin
## Godot editor toolbar: a run-mode picker and a play button. Each mode runs the main scene with its own arguments
## (Godot's "Customize Run Instances" starts every configured instance at once, so it cannot pick one mode).
## Add a mode: one line in MODES. The arguments go after "--" like on the command line.

const MODES := [
	["Normal", ""],
	["Clean start (settings moved aside)", "--clean-start"],
	["Tutorial (new level)", "--tutorial"],
	["Clean start + tutorial", "--clean-start --tutorial"],
	["Setup page preview (nothing saved)", "--screen setup-first"],
]
const ARGS_SETTING := "editor/run/main_run_args"

var _box: HBoxContainer
var _pick: OptionButton

func _enter_tree() -> void:
	_box = HBoxContainer.new()
	_pick = OptionButton.new()
	_pick.tooltip_text = "How the play button next to it starts the app"
	for m in MODES:
		_pick.add_item(m[0])
	_pick.selected = 0
	var play := Button.new()
	play.text = "▶ Run mode"
	play.tooltip_text = "Run the app in the picked mode"
	play.pressed.connect(_run)
	_box.add_child(_pick)
	_box.add_child(play)
	add_control_to_container(CONTAINER_TOOLBAR, _box)

func _exit_tree() -> void:
	if _box:
		remove_control_from_container(CONTAINER_TOOLBAR, _box)
		_box.queue_free()

func _run() -> void:
	var args: String = MODES[_pick.selected][1]
	var before = ProjectSettings.get_setting(ARGS_SETTING, "")
	ProjectSettings.set_setting(ARGS_SETTING, ("-- " + args) if args != "" else "")
	EditorInterface.play_main_scene()   # reads the arguments now
	ProjectSettings.set_setting(ARGS_SETTING, before)   # Godot's own play button stays as it was
