## Writes the default input map, and the autoloads that act on it (Gamepad,
## ScreenMode), into project.godot.
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . -s res://tools/setup_input.gd
##
## Rebinding in the editor (Project Settings > Input Map) works too; this
## script just keeps the defaults reproducible. Re-running it overwrites
## the actions listed here and leaves any others alone.
##
## Pad bindings follow an Xbox 360 pad as Godot sees it on Windows (XInput):
## RT/LT are separate analog trigger axes, A/X are the digital throttle and
## brake (the PlayStation GT layout's X and Square), LB backs the car up, and
## the right stick looks around. Start is left free for a pause menu.
extends SceneTree

const ALL_DEVICES := -1  # same as an event bound in the editor with "All Devices"


func _init() -> void:
	var actions := {
		"throttle": [_key(KEY_W), _key(KEY_UP), _axis(JOY_AXIS_TRIGGER_RIGHT, 1.0), _button(JOY_BUTTON_A)],
		"brake": [_key(KEY_S), _key(KEY_DOWN), _axis(JOY_AXIS_TRIGGER_LEFT, 1.0), _button(JOY_BUTTON_X)],
		"reverse": [_key(KEY_Q), _button(JOY_BUTTON_LEFT_SHOULDER)],
		"steer_left": [_key(KEY_A), _key(KEY_LEFT), _axis(JOY_AXIS_LEFT_X, -1.0)],
		"steer_right": [_key(KEY_D), _key(KEY_RIGHT), _axis(JOY_AXIS_LEFT_X, 1.0)],
		"handbrake": [_key(KEY_SPACE), _button(JOY_BUTTON_B)],
		"reset_car": [_key(KEY_R), _button(JOY_BUTTON_Y)],
		"toggle_telemetry": [_key(KEY_F1), _button(JOY_BUTTON_BACK)],
		"look_left": [_axis(JOY_AXIS_RIGHT_X, -1.0)],
		"look_right": [_axis(JOY_AXIS_RIGHT_X, 1.0)],
		"look_back": [_key(KEY_C), _button(JOY_BUTTON_RIGHT_STICK)],
		"toggle_fullscreen": [_key(KEY_ENTER, true), _key(KEY_KP_ENTER, true)],
	}
	# Sticks on older 360 pads often rest a little off centre; 0.15 hides
	# that without costing much travel (Godot rescales past the deadzone).
	var deadzones := {
		"steer_left": 0.15, "steer_right": 0.15, "throttle": 0.05, "brake": 0.05,
		"look_left": 0.25, "look_right": 0.25,
	}
	for action: String in actions:
		for event: InputEvent in actions[action]:
			event.device = ALL_DEVICES
		ProjectSettings.set_setting("input/" + action, {
			"deadzone": deadzones.get(action, 0.2),
			"events": actions[action],
		})
	ProjectSettings.set_setting("autoload/Gamepad", "*res://src/input/gamepad.gd")
	ProjectSettings.set_setting("autoload/ScreenMode", "*res://src/app/screen_mode.gd")
	var err := ProjectSettings.save()
	print("input map written: ", error_string(err))
	quit(0 if err == OK else 1)


func _key(code: Key, alt := false) -> InputEventKey:
	var event := InputEventKey.new()
	event.physical_keycode = code
	event.alt_pressed = alt
	return event


func _axis(axis: JoyAxis, value: float) -> InputEventJoypadMotion:
	var event := InputEventJoypadMotion.new()
	event.axis = axis
	event.axis_value = value
	return event


func _button(button: JoyButton) -> InputEventJoypadButton:
	var event := InputEventJoypadButton.new()
	event.button_index = button
	return event
