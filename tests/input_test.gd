extends Node
## Headless controller test. Plugs in a fake Xbox 360 pad, feeds the input
## system stick, trigger and button events (and a few keys), and checks what
## the car, the camera and the rumble make of them.
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . --fixed-fps 120 res://tests/input_test.tscn
##
## A headless run can't see a real pad, so the fake one is announced by
## emitting Input's joy_connection_changed signal, as a driver would. That
## proves each control reaches the car the way it's meant to; how it feels
## in the hand still needs a human.

const CAR_SCENE := preload("res://cars/nuke_hatch/nuke_hatch.tscn")
const PAD := 0
const STEER_DEADZONE := 0.15
const PEDAL_DEADZONE := 0.05

var car: Vehicle
var camera: ChaseCamera
var rumble: PadRumble
var lines: Array[String] = []
var failures := 0
var resets := 0

var _last_held := {}
var _godot_peak := Vector2.ZERO   ## what Input itself was told, over the last _watch


func _ready() -> void:
	var ground := StaticBody3D.new()
	var shape := CollisionShape3D.new()
	shape.shape = WorldBoundaryShape3D.new()
	ground.add_child(shape)
	add_child(ground)
	car = CAR_SCENE.instantiate()
	car.position = Vector3(0.0, 0.05, 0.0)
	add_child(car)
	car.was_reset.connect(func() -> void: resets += 1)
	camera = ChaseCamera.new()
	add_child(camera)
	camera.target = car
	rumble = PadRumble.new()
	rumble.vehicle = car
	add_child(rumble)
	_run.call_deferred()


func _run() -> void:
	await _ticks(1.0)
	await _plug_in()
	await _steering()
	await _triggers_and_buttons()
	await _keyboard()
	await _camera()
	await _rumble()
	await _unplug()
	for line in lines:
		print(line)
	print("\n%s: %d failure(s)" % ["FAILED" if failures else "PASSED", failures])
	get_tree().quit(1 if failures else 0)


func _plug_in() -> void:
	_section("Pad plugged in")
	_expect("no pad before", Input.get_connected_joypads().is_empty())
	_announce(true)
	await _ticks(0.05)
	_expect("Gamepad makes it the active pad", Gamepad.active_device == PAD)
	_expect("prompts switch to the pad", Gamepad.using_pad)


func _steering() -> void:
	_section("Left stick steering")
	_axis(JOY_AXIS_LEFT_X, 0.10)
	await _ticks(0.3)
	_check("stick 0.10 (inside deadzone)", car.steer_input, 0.0, 0.0)
	_axis(JOY_AXIS_LEFT_X, 1.0)
	await _ticks(0.06)
	var partway := car.steer_input
	await _ticks(0.1)
	_check("full right, 0.06 s in", partway, 0.3, 0.7)
	_check("full right, 0.16 s in", car.steer_input, 1.0, 1.0)
	_expect("front wheels turn right", car.wheels[0].steer < 0.0 and car.wheels[1].steer < 0.0)
	_axis(JOY_AXIS_LEFT_X, -0.6)
	await _ticks(0.4)
	var expected := -pow((0.6 - STEER_DEADZONE) / (1.0 - STEER_DEADZONE), 1.5)
	_check("stick -0.60 (rescaled, curved)", car.steer_input, expected - 0.01, expected + 0.01)
	_axis(JOY_AXIS_LEFT_X, 0.0)
	await _ticks(0.3)
	_check("released", car.steer_input, 0.0, 0.0)


func _triggers_and_buttons() -> void:
	_section("Triggers and buttons")
	_axis(JOY_AXIS_TRIGGER_RIGHT, 0.5)
	await _ticks(0.2)
	var half := (0.5 - PEDAL_DEADZONE) / (1.0 - PEDAL_DEADZONE)
	_check("RT half way: throttle", car.throttle_input, half - 0.01, half + 0.01)
	_axis(JOY_AXIS_TRIGGER_RIGHT, 0.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 1.0)
	await _ticks(0.1)
	_check("LT full: brake", car.brake_input, 1.0, 1.0)
	_check("LT full: throttle let off", car.throttle_input, 0.0, 0.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 0.0)
	await _ticks(0.1)
	await _press(JOY_BUTTON_A, 0.1)
	_check("A: throttle", _last_held.throttle, 1.0, 1.0)
	await _press(JOY_BUTTON_X, 0.1)
	_check("X: brake", _last_held.brake, 1.0, 1.0)
	_check("X: not reverse", _last_held.reverse, 0.0, 0.0)
	await _press(JOY_BUTTON_LEFT_SHOULDER, 0.1)
	_check("LB: reverse", _last_held.reverse, 1.0, 1.0)
	_check("LB: not the brake", _last_held.brake, 0.0, 0.0)
	await _press(JOY_BUTTON_B, 0.1)
	_check("B: handbrake", _last_held.handbrake, 1.0, 1.0)
	await _press(JOY_BUTTON_Y, 0.05)
	await _ticks(0.1)
	_check("Y: car reset", resets, 1, 1)
	await _ticks(1.5)


func _keyboard() -> void:
	_section("Keyboard takes over, then the pad again")
	_key(KEY_W, true)
	await _ticks(0.05)
	_expect("prompts switch to the keyboard", not Gamepad.using_pad)
	var early := car.throttle_input
	await _ticks(0.25)
	_check("W: ramping in, 0.05 s", early, 0.2, 0.4)
	_check("W: full by 0.3 s", car.throttle_input, 1.0, 1.0)
	_key(KEY_W, false)
	_key(KEY_D, true)
	await _ticks(0.1)
	_check("D: steering ramps (0.1 s)", car.steer_input, 0.25, 0.45)
	_key(KEY_D, false)
	await _ticks(0.3)
	_key(KEY_Q, true)
	await _ticks(0.3)
	_check("Q: reverse", car.reverse_input, 1.0, 1.0)
	_check("Q: not the brake", car.brake_input, 0.0, 0.0)
	_key(KEY_Q, false)
	await _ticks(0.3)
	_axis(JOY_AXIS_LEFT_X, 0.1)
	await _ticks(0.05)
	_expect("a stick nudge inside the deadzone doesn't switch", not Gamepad.using_pad)
	_axis(JOY_AXIS_LEFT_X, 0.5)
	await _ticks(0.05)
	_expect("a real stick movement switches back", Gamepad.using_pad)
	_axis(JOY_AXIS_LEFT_X, 0.0)
	await _park()


func _camera() -> void:
	_section("Right stick looks around")
	_axis(JOY_AXIS_RIGHT_X, 1.0)
	await _ticks(0.6)
	_check("full right stick: view angle", rad_to_deg(camera.look_angle()), 115.0, 120.0, "°")
	_expect("camera swings out to the car's left to look right", car.to_local(camera.global_position).x < -2.0)
	_axis(JOY_AXIS_RIGHT_X, 0.0)
	await _ticks(0.8)
	_check("let go: springs back", rad_to_deg(camera.look_angle()), 0.0, 1.0, "°")
	_button(JOY_BUTTON_RIGHT_STICK, true)
	await _ticks(0.05)
	_check("stick click: look back", rad_to_deg(camera.look_angle()), 180.0, 180.0, "°")
	_expect("camera sits in front of the car", car.to_local(camera.global_position).z < -3.0)
	_button(JOY_BUTTON_RIGHT_STICK, false)
	await _ticks(0.05)
	_check("click released: straight back to normal", rad_to_deg(camera.look_angle()), 0.0, 0.0, "°")


func _rumble() -> void:
	_section("Rumble")
	var peak := await _watch(0.5)
	_check("parked: light motor", peak.x, 0.0, 0.0)
	_check("parked: heavy motor", peak.y, 0.0, 0.0)

	# On dry tarmac this car has the grip for its power, so spin the wheels
	# on something slippery instead, with traction control off.
	var dry_grip := car.tire.peak_friction
	car.tire.peak_friction = 0.4
	car.traction_control = false
	_axis(JOY_AXIS_TRIGGER_RIGHT, 1.0)
	peak = await _watch(1.5)
	_check("wheelspin on a slippery surface: light motor", peak.x, 0.15, 0.6)
	_check("wheelspin on a slippery surface: heavy motor", peak.y, 0.0, 0.1)
	_check("Input received it (light motor)", _godot_peak.x, 0.15, 0.6)
	car.tire.peak_friction = dry_grip
	car.traction_control = true
	await _park()
	await _accelerate_to(60.0)

	car.abs_enabled = false
	_axis(JOY_AXIS_TRIGGER_RIGHT, 0.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 1.0)
	peak = await _watch(1.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 0.0)
	_check("lock-up from 60, ABS off: heavy motor", peak.y, 0.3, 0.7)
	car.abs_enabled = true
	await _park()

	await _accelerate_to(60.0)
	_axis(JOY_AXIS_TRIGGER_RIGHT, 0.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 1.0)
	peak = await _watch(1.0)
	_axis(JOY_AXIS_TRIGGER_LEFT, 0.0)
	_check("ABS stop from 60: light motor flutters", peak.x, 0.2, 0.5)
	await _park()

	_drop(3.0)
	peak = await _watch(2.0)
	_check("3 m drop: landing thump, heavy motor", peak.y, 0.3, 1.0)
	await _park()

	_key(KEY_C, true)
	_key(KEY_C, false)
	_drop(3.0)
	peak = await _watch(2.0)
	_check("same drop on the keyboard: silent", maxf(peak.x, peak.y), 0.0, 0.0)
	_axis(JOY_AXIS_LEFT_X, 0.5)
	_axis(JOY_AXIS_LEFT_X, 0.0)
	await _park()


func _unplug() -> void:
	_section("Pad unplugged with the trigger held")
	_axis(JOY_AXIS_TRIGGER_RIGHT, 1.0)
	_axis(JOY_AXIS_LEFT_X, 0.8)
	await _ticks(0.3)
	_check("throttle held", car.throttle_input, 1.0, 1.0)
	_announce(false)
	await _ticks(0.3)
	_check("throttle let go", car.throttle_input, 0.0, 0.0)
	_check("steering let go", car.steer_input, 0.0, 0.0)
	_expect("no active pad, prompts back on the keyboard", Gamepad.active_device == -1 and not Gamepad.using_pad)
	_check("rumble stopped", maxf(Gamepad.rumble_weak, Gamepad.rumble_strong), 0.0, 0.0)


# --------------------------------------------------------------------------


## Holds a pad button, remembering the car's controls just before letting go.
func _press(button: JoyButton, seconds: float) -> void:
	_button(button, true)
	await _ticks(seconds)
	_last_held = {
		"throttle": car.throttle_input, "brake": car.brake_input, "handbrake": car.handbrake_input,
		"reverse": car.reverse_input,
	}
	_button(button, false)
	await _ticks(0.1)


## Peak rumble over a stretch of driving: x = light motor, y = heavy motor.
func _watch(seconds: float) -> Vector2:
	var peak := Vector2.ZERO
	_godot_peak = Vector2.ZERO
	for i in roundi(seconds * Engine.physics_ticks_per_second):
		await get_tree().physics_frame
		peak.x = maxf(peak.x, Gamepad.rumble_weak)
		peak.y = maxf(peak.y, Gamepad.rumble_strong)
		_godot_peak = _godot_peak.max(Input.get_joy_vibration_strength(PAD))
	return peak


func _accelerate_to(kmh: float) -> void:
	_axis(JOY_AXIS_TRIGGER_RIGHT, 1.0)
	for i in 15 * Engine.physics_ticks_per_second:
		if car.speed_kmh() >= kmh:
			break
		await get_tree().physics_frame
	_info("reached", "%.0f km/h" % car.speed_kmh())


## Stops the car where it is and lets it settle, with every control released.
func _park() -> void:
	for axis: JoyAxis in [JOY_AXIS_LEFT_X, JOY_AXIS_TRIGGER_LEFT, JOY_AXIS_TRIGGER_RIGHT, JOY_AXIS_RIGHT_X]:
		_axis(axis, 0.0)
	car.reset()
	await _ticks(1.5)


func _drop(height: float) -> void:
	var xf := car.global_transform
	xf.origin.y += height
	PhysicsServer3D.body_set_state(car.get_rid(), PhysicsServer3D.BODY_STATE_TRANSFORM, xf)
	PhysicsServer3D.body_set_state(car.get_rid(), PhysicsServer3D.BODY_STATE_LINEAR_VELOCITY, Vector3.ZERO)
	car.reset_physics_interpolation()


## Announces the fake pad being plugged in or pulled out.
func _announce(connected: bool) -> void:
	Input.joy_connection_changed.emit(PAD, connected)


func _axis(axis: JoyAxis, value: float) -> void:
	var event := InputEventJoypadMotion.new()
	event.device = PAD
	event.axis = axis
	event.axis_value = value
	_send(event)


func _button(button: JoyButton, pressed: bool) -> void:
	var event := InputEventJoypadButton.new()
	event.device = PAD
	event.button_index = button
	event.pressed = pressed
	event.pressure = 1.0 if pressed else 0.0
	_send(event)


func _key(code: Key, pressed: bool) -> void:
	var event := InputEventKey.new()
	event.physical_keycode = code
	event.keycode = code
	event.pressed = pressed
	_send(event)


func _send(event: InputEvent) -> void:
	Input.parse_input_event(event)
	Input.flush_buffered_events()


func _ticks(seconds: float) -> void:
	for i in roundi(seconds * Engine.physics_ticks_per_second):
		await get_tree().physics_frame


func _check(label: String, value: float, lo: float, hi: float, unit := "") -> void:
	var ok := value >= lo - 1e-6 and value <= hi + 1e-6
	if not ok:
		failures += 1
	lines.append("%s %-40s %8.3f %-3s [%s .. %s]" % ["PASS" if ok else "FAIL", label, value, unit, lo, hi])


func _expect(label: String, ok: bool) -> void:
	if not ok:
		failures += 1
	lines.append("%s %s" % ["PASS" if ok else "FAIL", label])


func _section(title: String) -> void:
	lines.append("\n== %s ==" % title)


func _info(label: String, value: Variant) -> void:
	lines.append("     %-40s %s" % [label, str(value)])
