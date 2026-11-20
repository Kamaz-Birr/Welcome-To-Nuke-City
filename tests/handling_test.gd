extends Node
## Headless handling test: drives the car through fixed manoeuvres on a flat
## plane and checks the results are physically plausible.
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . --fixed-fps 120 res://tests/handling_test.tscn
##
## Exits non-zero if any number is out of range. Run it after touching the
## vehicle model or the car's tuning: it catches the kind of bug where the
## car still drives but the physics has quietly gone wrong.
##
## The ranges are deliberately "plausible for a 1.2 t, ~125 hp hatchback on
## road tires", not targets. Tuning the feel needs a human in the seat.

const CAR_SCENE := preload("res://cars/nuke_hatch/nuke_hatch.tscn")
const GRAVITY := 9.81

var car: Vehicle
var lines: Array[String] = []
var failures := 0


func _ready() -> void:
	var ground := StaticBody3D.new()
	var shape := CollisionShape3D.new()
	shape.shape = WorldBoundaryShape3D.new()
	ground.add_child(shape)
	add_child(ground)
	car = CAR_SCENE.instantiate()
	# Without this, _read_player_input() overwrites the scripted controls with
	# the (empty, headless) keyboard every tick and the test measures nothing.
	car.player_controlled = false
	car.position = Vector3(0.0, 0.05, 0.0)
	add_child(car)
	_run.call_deferred()


func _run() -> void:
	await _settle()
	await _launch_and_brake()
	await _steady_corner()
	await _limit_corner()
	await _reverse()
	print("\n".join(lines))
	print("\n%d check(s) failed" % failures if failures else "\nall checks passed")
	get_tree().quit(1 if failures else 0)


# --------------------------------------------------------------------------
# Manoeuvres
# --------------------------------------------------------------------------


func _settle() -> void:
	_section("Settle on the springs")
	_controls()
	await _ticks(3.0)
	var total := 0.0
	var front := 0.0
	var compression := 0.0
	for w in car.wheels:
		total += w.normal_load
		compression += w.compression
		if w.is_front:
			front += w.normal_load
	_check("spring load / weight", total / (car.mass * GRAVITY), 0.98, 1.02)
	_check("front weight share", front / total, 0.50, 0.60)
	_check("mean compression", compression / 4.0, 0.06, 0.13, "m")
	_check("speed at rest", car.linear_velocity.length(), 0.0, 0.02, "m/s")
	var start := car.global_position
	await _ticks(2.0)
	_check("creep over 2 s, no input", car.global_position.distance_to(start), 0.0, 0.02, "m")


func _launch_and_brake() -> void:
	_section("Full throttle from standstill, then full brake")
	var heading := _yaw()
	_controls(1.0)
	var t := 0.0
	var t60 := -1.0
	var max_drift := 0.0
	var dt := 1.0 / Engine.physics_ticks_per_second
	while car.speed_kmh() < 100.0 and t < 30.0:
		await get_tree().physics_frame
		t += dt
		if t60 < 0.0 and car.speed_kmh() >= 60.0:
			t60 = t
		max_drift = maxf(max_drift, absf(angle_difference(heading, _yaw())))
	_check("0-60 km/h", t60, 3.0, 7.5, "s")
	_check("0-100 km/h", t, 7.0, 14.0, "s")
	_info("gear at 100 km/h", car.gear_label())
	_check("heading drift under power", rad_to_deg(max_drift), 0.0, 2.0, "deg")

	var from := car.speed_kmh()
	var start := car.global_position
	heading = _yaw()
	max_drift = 0.0
	t = 0.0
	_controls(0.0, 1.0)
	while car.linear_velocity.length() > 0.3 and t < 15.0:
		await get_tree().physics_frame
		t += dt
		max_drift = maxf(max_drift, absf(angle_difference(heading, _yaw())))
	var distance := car.global_position.distance_to(start)
	var v0 := from / 3.6
	_check("braking distance from %d km/h" % roundi(from), distance, 30.0, 50.0, "m")
	_check("mean deceleration", v0 * v0 / (2.0 * distance) / GRAVITY, 0.75, 1.25, "g")
	_check("heading drift under braking", rad_to_deg(max_drift), 0.0, 2.0, "deg")
	_controls()
	await _ticks(1.0)


func _steady_corner() -> void:
	_section("Steady cornering at 60 km/h, light steering")
	await _hold_speed(60.0, 0.0, 8.0)
	var samples := await _hold_speed(60.0, 0.15, 8.0, 4.0)
	_check("lateral acceleration", samples.lateral_g, 0.35, 0.85, "g")
	_check("sideslip", samples.max_slip, 0.0, 5.0, "deg")
	_check("yaw rate wobble", samples.yaw_spread, 0.0, 0.05, "rad/s")
	await _stop()


func _limit_corner() -> void:
	_section("At the limit: 70 km/h, lift off and turn in hard")
	await _hold_speed(70.0, 0.0, 10.0)
	_controls(0.0, 0.0, 0.6)
	var peak := 0.0
	var max_slip := 0.0
	var dt := 1.0 / Engine.physics_ticks_per_second
	var t := 0.0
	while t < 3.0:
		await get_tree().physics_frame
		t += dt
		if t > 0.5:
			# Measured acceleration, not yaw rate x speed: during turn-in the
			# car rotates faster than its path does, and that shortcut overshoots.
			peak = maxf(peak, absf(car.lateral_g()))
		max_slip = maxf(max_slip, absf(_sideslip_deg()))
	_check("peak lateral acceleration", peak, 0.85, 1.25, "g")
	_check("peak sideslip (no spin)", max_slip, 0.0, 15.0, "deg")
	await _stop()


func _reverse() -> void:
	_section("Brake and reverse are separate controls")
	_controls(0.0, 1.0)
	await _ticks(2.0)
	_check("brake held at a standstill: still in first", car.gear, 1, 1)
	_check("brake held at a standstill: speed", car.forward_speed, -0.1, 0.1, "m/s")
	_controls(0.0, 0.0, 0.0, 1.0)
	await _ticks(3.0)
	_info("gear", car.gear_label())
	_check("reverse held 3 s: speed along heading", car.forward_speed, -20.0, -1.0, "m/s")
	_controls(0.0, 1.0)
	await _ticks(2.0)
	_check("brake in reverse: speed", car.forward_speed, -0.1, 0.1, "m/s")
	_check("brake in reverse: still in R", car.gear, -1, -1)
	_controls(1.0)
	await _ticks(1.5)
	_check("throttle from R: back in first", car.gear, 1, 1)
	_check("throttle from R: speed along heading", car.forward_speed, 1.0, 30.0, "m/s")
	for i in 15 * Engine.physics_ticks_per_second:
		if car.speed_kmh() >= 40.0:
			break
		await get_tree().physics_frame
	var before := car.forward_speed
	_controls(0.0, 0.0, 0.0, 1.0)
	await _ticks(1.0)
	_check("reverse at 40 km/h: stays in a forward gear", car.gear, 1, 5)
	_check("reverse at 40 km/h: speed lost in 1 s (coasting, not braking)", before - car.forward_speed, 0.0, 1.5, "m/s")
	_controls()
	await _stop()


# --------------------------------------------------------------------------
# Helpers
# --------------------------------------------------------------------------


## Drive at a target speed with a simple throttle controller. If `measure`
## is positive, sample the last `measure` seconds and return what the car did.
func _hold_speed(kmh: float, steer: float, seconds: float, measure := 0.0) -> Dictionary:
	var dt := 1.0 / Engine.physics_ticks_per_second
	var t := 0.0
	var lat := 0.0
	var n := 0
	var max_slip := 0.0
	var yaw_min := INF
	var yaw_max := -INF
	while t < seconds:
		var error := kmh / 3.6 - car.forward_speed
		_controls(clampf(error * 0.35, 0.0, 1.0), clampf(-error * 0.2, 0.0, 1.0), steer)
		await get_tree().physics_frame
		t += dt
		if measure > 0.0 and t > seconds - measure:
			lat += _lateral_g()
			n += 1
			max_slip = maxf(max_slip, absf(_sideslip_deg()))
			yaw_min = minf(yaw_min, car.angular_velocity.y)
			yaw_max = maxf(yaw_max, car.angular_velocity.y)
	if n == 0:
		return {}
	return {"lateral_g": absf(lat / n), "max_slip": max_slip, "yaw_spread": yaw_max - yaw_min}


func _stop() -> void:
	_controls(0.0, 1.0)
	var guard := 0
	while car.linear_velocity.length() > 0.2 and guard < 2000:
		await get_tree().physics_frame
		guard += 1
	_controls()
	await _ticks(0.5)


func _controls(throttle := 0.0, brake := 0.0, steer := 0.0, reverse := 0.0) -> void:
	car.throttle_input = throttle
	car.brake_input = brake
	car.reverse_input = reverse
	car.steer_input = steer
	car.handbrake_input = 0.0


func _ticks(seconds: float) -> void:
	for i in roundi(seconds * Engine.physics_ticks_per_second):
		await get_tree().physics_frame


func _yaw() -> float:
	var f := -car.global_basis.z
	return atan2(f.x, f.z)


## Lateral acceleration from yaw rate and speed: exact in a steady turn and
## free of the noise in differentiated velocity.
func _lateral_g() -> float:
	return car.angular_velocity.y * car.linear_velocity.length() / GRAVITY


func _sideslip_deg() -> float:
	var v := car.linear_velocity
	if v.length() < 2.0:
		return 0.0
	var b := car.global_basis
	return rad_to_deg(atan2(v.dot(b.x), v.dot(-b.z)))


func _section(title: String) -> void:
	lines.append("\n== %s ==" % title)


func _info(label: String, value: Variant) -> void:
	lines.append("     %-32s %s" % [label, str(value)])


func _check(label: String, value: float, lo: float, hi: float, unit := "") -> void:
	var ok := value >= lo and value <= hi
	if not ok:
		failures += 1
	lines.append("%s %-32s %8.3f %-5s  [%s .. %s]" % ["PASS" if ok else "FAIL", label, value, unit, lo, hi])
