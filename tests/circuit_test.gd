extends Node
## Headless lap of the Lagos Island circuit: the autopilot drives one lap
## from the grid and the test checks the track and the drive.
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . --fixed-fps 120 res://tests/circuit_test.tscn
##
## It proves the circuit is drivable end to end (no gaps, steps, kinks or
## crests that throw the car off), that its length matches the OSM route,
## and that the lap timer counts. Lap time here is the autopilot's, which
## is tidy rather than quick.

const CIRCUIT := preload("res://scenes/tracks/lagos_island.tscn")
const LIMIT := 900.0   ## seconds of simulated driving before giving up

var lines: Array[String] = []
var failures := 0


func _ready() -> void:
	_run.call_deferred()


func _run() -> void:
	var circuit: Node3D = CIRCUIT.instantiate()
	(circuit.get_node("Track") as Track).build_scenery = false
	add_child(circuit)
	await get_tree().physics_frame
	var track: Track = circuit.get_node("Track")
	var car: Vehicle = circuit.get_node("NukeHatch")
	var timer: LapTimer = circuit.get_node("LapTimer")
	var route: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/tracks/lagos_island/route.json"))

	_section("Track")
	_check("length vs OSM route", track.length / float(route["length_m"]), 0.995, 1.005)
	_info("length", "%.3f km" % (track.length / 1000.0))
	var narrow := INF
	var wide := 0.0
	for w in track.widths:
		narrow = minf(narrow, w)
		wide = maxf(wide, w)
	_info("road width", "%.1f to %.1f m" % [narrow, wide])

	var pilot := Autopilot.new()
	pilot.track = track
	pilot.car = car
	circuit.add_child(pilot)

	var t := 0.0
	var worst_edge := -INF
	var worst_edge_at := ""
	var air := 0.0
	var worst_air := 0.0
	var worst_tilt := 0.0
	var stuck := 0.0
	var worst_stuck := 0.0
	var stuck_at := ""
	var top := 0.0
	var hits := 0
	var near_wall := false
	var dt := 1.0 / Engine.physics_ticks_per_second
	while t < LIMIT and timer.lap < 1:
		await get_tree().physics_frame
		t += dt
		var i := pilot.index
		if i < 0:
			continue
		var edge := absf(track.lateral_offset(car.global_position, i)) - track.widths[i] * 0.5
		if edge > worst_edge:
			worst_edge = edge
			worst_edge_at = "%.0f m (%s)" % [track.distances[i], track.section_name(i)]
		var touching := edge > -0.95
		if touching and not near_wall:
			hits += 1
		near_wall = touching
		var grounded := 0
		for w in car.wheels:
			grounded += 1 if w.grounded else 0
		air = air + dt if grounded == 0 else 0.0
		worst_air = maxf(worst_air, air)
		var up := car.global_basis.y
		worst_tilt = maxf(worst_tilt, rad_to_deg(acos(clampf(up.dot(Vector3.UP), -1.0, 1.0))))
		top = maxf(top, car.speed_kmh())
		if timer.running and car.speed_kmh() < 3.0:
			stuck += dt
			if stuck > worst_stuck and stuck_at == "" and stuck > 1.0:
				stuck_at = "%.0f m (%s): gear %s, %.0f rpm, throttle %.2f, brake %.2f, steer %+.2f, plan %.1f m/s, %.1f m off centre, height %.1f" % [
					track.distances[i], track.section_name(i), car.gear_label(), car.engine_rpm, car.throttle_input,
					car.brake_input, car.steer_input, pilot.plan[i], track.lateral_offset(car.global_position, i),
					car.global_position.y]
			worst_stuck = maxf(worst_stuck, stuck)
		else:
			stuck = 0.0

	_section("A lap on the autopilot")
	_check("laps completed", timer.lap, 1, 1)
	_check("lap time", timer.last_lap if timer.lap > 0 else t, 200.0, 600.0, "s")
	_info("lap time", LapTimer.format_time(timer.last_lap))
	_info("average speed", "%.0f km/h" % (track.length / maxf(timer.last_lap, 1.0) * 3.6))
	_info("top speed", "%.0f km/h" % top)
	_check("closest to a barrier (car edge past road edge)", worst_edge + 0.83, -2.0, 0.2, "m")
	_info("  where", worst_edge_at)
	_check("times brushing a barrier", hits, 0, 3)
	_check("longest time with all four wheels in the air", worst_air, 0.0, 0.15, "s")
	_check("most the car tilted", worst_tilt, 0.0, 12.0, "°")
	_check("longest time stopped once racing", worst_stuck, 0.0, 1.0, "s")
	_check("times the autopilot had to reset the car", pilot.resets, 0, 0)
	if stuck_at != "":
		_info("  stopped at", stuck_at)

	pilot.queue_free()
	await get_tree().physics_frame
	car.player_controlled = false
	_section("Barriers: a car that hits one slides along it")
	for place: Array in [[500.0, "street level"], [2000.0, "on the viaduct"]]:
		var glance := await _into_wall(track, car, place[0], 15.0, 25.0, 0.6, 0.0, 3.0)
		_check("glancing hit at 90 km/h, %s: lowest speed after" % place[1], glance.x, 15.0, 30.0, "m/s")
		_check("  ...and most it tilted", glance.y, 0.0, 10.0, "°")
		var ride := await _into_wall(track, car, place[0], 6.0, 19.0, 1.0, 0.35, 4.0)
		_check("steering into the wall, %s: lowest speed" % place[1], ride.x, 10.0, 30.0, "m/s")
		_check("  ...and most it tilted", ride.y, 0.0, 10.0, "°")

	for line in lines:
		print(line)
	print("\n%s: %d failure(s)" % ["FAILED" if failures else "PASSED", failures])
	get_tree().quit(1 if failures else 0)


## Points the car at the right-hand barrier and drives on. Returns the lowest
## speed once it has hit (x) and the most it tilted (y).
func _into_wall(track: Track, car: Vehicle, s: float, angle: float, speed: float, throttle: float,
		steer: float, seconds: float) -> Vector2:
	var i := track.wrap_index(roundi(s / track.step))
	var xf := track.transform_at(s, track.widths[i] * 0.5 - 3.0)
	xf.basis = xf.basis.rotated(Vector3.UP, -deg_to_rad(angle))
	xf.origin.y += 0.05
	car.global_transform = xf
	car.reset_physics_interpolation()
	await get_tree().physics_frame
	car.linear_velocity = -xf.basis.z * speed
	car.angular_velocity = Vector3.ZERO
	for w in car.wheels:
		w.omega = speed / w.radius
	car.gear = 3
	var t := 0.0
	var lowest := INF
	var tilt := 0.0
	while t < seconds:
		car.throttle_input = throttle
		car.steer_input = steer
		car.brake_input = 0.0
		await get_tree().physics_frame
		t += 1.0 / Engine.physics_ticks_per_second
		if t > 0.5:
			lowest = minf(lowest, car.linear_velocity.length())
		tilt = maxf(tilt, rad_to_deg(acos(clampf(car.global_basis.y.dot(Vector3.UP), -1.0, 1.0))))
	return Vector2(lowest, tilt)


func _check(label: String, value: float, lo: float, hi: float, unit := "") -> void:
	var ok := value >= lo - 1e-6 and value <= hi + 1e-6
	if not ok:
		failures += 1
	lines.append("%s %-48s %9.3f %-2s [%s .. %s]" % ["PASS" if ok else "FAIL", label, value, unit, lo, hi])


func _section(title: String) -> void:
	lines.append("\n== %s ==" % title)


func _info(label: String, value: Variant) -> void:
	lines.append("     %-48s %s" % [label, str(value)])
