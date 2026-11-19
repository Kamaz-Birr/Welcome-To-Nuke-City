extends Node
## Autoload "Gamepad": which controller the player is using, whether the last
## input came from a pad or the keyboard (for the on-screen prompts),
## connect/disconnect messages, and rumble.
##
## On Windows, Godot reads an Xbox 360 pad through XInput and reports it as
## "XInput Controller" with a known mapping, so Godot's JOY_* names match the
## labels on the pad: A B X Y, LB RB, LT RT (separate 0..1 axes), Back,
## Start, and the two stick clicks. The Guide button belongs to Windows.

signal device_changed(using_pad: bool)
signal message(text: String)

## Actions that are held down to drive. When a pad is unplugged they are
## released, so a trigger held as the cable comes out doesn't stay pressed.
const HELD_ACTIONS: Array[StringName] = [
	&"throttle", &"brake", &"steer_left", &"steer_right", &"handbrake",
	&"look_left", &"look_right", &"look_back",
]
## A stick has to move this far before it counts as picking up the pad, so a
## resting stick with a little drift doesn't take the prompts off the keyboard.
const ACTIVITY_THRESHOLD := 0.35
## Rumble is re-sent this often while it's on, each time for RUMBLE_HOLD
## seconds, so the motors stop by themselves if the game stalls.
const RUMBLE_REFRESH := 0.1
const RUMBLE_HOLD := 0.25

var using_pad := false
var active_device := -1
var rumble_enabled := true
var rumble_strength := 1.0
## What the motors were last told, 0..1. "weak" is the right-hand,
## high-frequency motor; "strong" the left-hand, heavy one.
var rumble_weak := 0.0
var rumble_strong := 0.0

var _sent_at := -1.0
var _focused := true


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS
	Input.connect(&"joy_connection_changed", _on_joy_connection_changed)
	var pads := Input.get_connected_joypads()
	if not pads.is_empty():
		active_device = pads[0]
		using_pad = true


func _input(event: InputEvent) -> void:
	if event is InputEventKey:
		if event.pressed and not event.echo:
			_set_using_pad(false, active_device)
	elif event is InputEventMouseButton:
		if event.pressed:
			_set_using_pad(false, active_device)
	elif event is InputEventJoypadButton:
		if event.pressed:
			_set_using_pad(true, event.device)
	elif event is InputEventJoypadMotion:
		if absf(event.axis_value) > ACTIVITY_THRESHOLD:
			_set_using_pad(true, event.device)


func _notification(what: int) -> void:
	match what:
		NOTIFICATION_APPLICATION_FOCUS_OUT:
			_focused = false
			rumble(0.0, 0.0)
		NOTIFICATION_APPLICATION_FOCUS_IN:
			_focused = true
		NOTIFICATION_WM_CLOSE_REQUEST, NOTIFICATION_EXIT_TREE:
			_stop_rumble()


## The name printed on the box ("Xbox 360 Controller") where the driver
## gives one, otherwise Godot's name for the mapping ("XInput Controller").
func pad_name(device: int) -> String:
	if device not in Input.get_connected_joypads():
		return "controller %d" % device
	var raw: String = Input.get_joy_info(device).get("raw_name", "")
	return raw if raw != "" else Input.get_joy_name(device)


## Ask for rumble. Call it every frame with what the motors should be doing
## now; it only talks to the pad when that changes or needs refreshing.
## Silent while the keyboard is in use or the window is in the background.
func rumble(weak: float, strong: float) -> void:
	if not (rumble_enabled and using_pad and _focused and active_device >= 0):
		weak = 0.0
		strong = 0.0
	weak = clampf(weak * rumble_strength, 0.0, 1.0)
	strong = clampf(strong * rumble_strength, 0.0, 1.0)
	var now := Time.get_ticks_msec() * 0.001
	var changed := absf(weak - rumble_weak) > 0.02 or absf(strong - rumble_strong) > 0.02
	var idle := weak <= 0.0 and strong <= 0.0
	if idle and rumble_weak <= 0.0 and rumble_strong <= 0.0:
		return
	if not changed and not idle and now - _sent_at < RUMBLE_REFRESH:
		return
	if idle:
		_stop_rumble()
		return
	rumble_weak = weak
	rumble_strong = strong
	_sent_at = now
	Input.start_joy_vibration(active_device, weak, strong, RUMBLE_HOLD)


func _stop_rumble() -> void:
	if active_device >= 0:
		Input.stop_joy_vibration(active_device)
	rumble_weak = 0.0
	rumble_strong = 0.0
	_sent_at = -1.0


func _set_using_pad(pad: bool, device: int) -> void:
	if device != active_device:
		_stop_rumble()
		active_device = device
	if pad != using_pad:
		if not pad:
			_stop_rumble()
		using_pad = pad
		device_changed.emit(using_pad)


func _on_joy_connection_changed(device: int, connected: bool) -> void:
	if connected:
		message.emit("Controller connected: %s" % pad_name(device))
		_set_using_pad(true, device)
		return
	message.emit("Controller disconnected")
	for action in HELD_ACTIONS:
		Input.action_release(action)
	if device == active_device:
		rumble_weak = 0.0
		rumble_strong = 0.0
		var remaining := Input.get_connected_joypads()
		remaining.erase(device)
		if remaining.is_empty():
			active_device = -1
			_set_using_pad(false, -1)
		else:
			active_device = remaining[0]
