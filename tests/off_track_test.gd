extends Node
## Off the Lagos Island circuit: a car that leaves the road lands on the
## ground wherever it goes over the barrier, never falls out of the world,
## and the reset button puts it back on the track.
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . --fixed-fps 120 res://tests/off_track_test.tscn

const CIRCUIT := preload("res://scenes/tracks/lagos_island.tscn")
const OLD_BOUNDARY := 1000.0   ## Jolt's WorldBoundaryShape3D only reached this far from the middle

var lines: Array[String] = []
var failures := 0
var track: Track
var car: Vehicle
var timer: LapTimer


func _ready() -> void:
	_run.call_deferred()


func _run() -> void:
	var circuit: Node3D = CIRCUIT.instantiate()
	(circuit.get_node("Track") as Track).build_scenery = false
	add_child(circuit)
	await get_tree().physics_frame
	track = circuit.get_node("Track")
	car = circuit.get_node("NukeHatch")
	timer = circuit.get_node("LapTimer")
	car.player_controlled = false

	# a street-level stretch far out from the middle, and the highest point of a
	# viaduct, each where the open ground beside it is clear of other roads (so
	# the car lands on the ground, and reset has only one road to go back to)
	var street := -1
	var viaduct := -1
	for i in track.count():
		var p := track.points[i]
		if not _clear_beside(i):
			continue
		if street < 0 and p.y < 0.1 and maxf(absf(p.x), absf(p.z)) > OLD_BOUNDARY * 1.5:
			street = i
		if p.y > 8.0 and (viaduct < 0 or p.y > track.points[viaduct].y):
			viaduct = i
	_info("street-level spot", "%.0f m round the lap, %.0f m from the middle" % [track.distances[street], _from_middle(street)])
	_info("viaduct spot", "%.0f m round the lap, %.1f m up, %.0f m from the middle" % [
		track.distances[viaduct], track.points[viaduct].y, _from_middle(viaduct)])
	_info("ground reaches", "x %.0f to %.0f, z %.0f to %.0f" % [track.floor_area.position.x, track.floor_area.end.x,
		track.floor_area.position.y, track.floor_area.end.y])

	for place: Array in [[street, "over the barrier at street level"], [viaduct, "off the viaduct"]]:
		var i: int = place[0]
		_section("%s, %.0f m round the lap" % [place[1], track.distances[i]])
		var spot := _beside(i)
		spot.y = track.points[i].y + 1.0
		_drop(spot, track.transform_at(track.distances[i]).basis)
		await _wait(4.0)
		_check("height after 4 s (resting on the ground)", car.global_position.y, -0.5, 2.0, "m")
		_check("falling speed after 4 s", absf(car.linear_velocity.y), 0.0, 0.5, "m/s")
		await _reset_and_check(i)

	_section("Out of the world: the car is put back by itself")
	var under := track.points[street]
	under.y = -200.0
	_drop(under, Basis.IDENTITY)
	await _wait(0.5)
	_check("below the ground: height above the road after 0.5 s", car.global_position.y - track.points[street].y, -0.2, 1.5, "m")
	_check("  ...distance round the lap from where it fell", absf(track.distance_between(street, track.nearest(car.global_position))), 0.0, 20.0, "m")
	var edge := Vector3(track.floor_area.end.x + 50.0, 1.0, track.floor_area.get_center().y)
	_drop(edge, Basis.IDENTITY)
	await _wait(4.0)
	var k := track.nearest(car.global_position)
	_check("past the edge of the ground: height above the road after 4 s", car.global_position.y - track.points[k].y, -0.2, 1.5, "m")
	_check("  ...off the centre line", absf(track.lateral_offset(car.global_position, k)), 0.0, track.widths[k] * 0.5 - 1.0, "m")

	_section("The lap timer after a reset")
	# a stale guess at where the car is, half a lap away, as after a long
	# drive through the city: after a reset the timer must find the car again
	timer.index = track.wrap_index(street + track.count() / 2)
	_drop(_beside(street), track.transform_at(track.distances[street]).basis)
	await _wait(1.0)
	car.reset()
	await _wait(0.1)
	_check("samples between the timer and the car", absf(track.distance_between(timer.index, track.nearest(car.global_position))) / track.step, 0.0, 2.0)

	_section("Barricades")
	_check("barrier height (low dividers)", Track.WALL_HEIGHT, 0.5, 0.8, "m")
	var breakable: Array[Node3D] = []
	var fixed: Array[Node3D] = []
	for b in track.barricades:
		(breakable if b.get_meta("breakable") else fixed).append(b)
	_check("breakable barricades closing roads off the circuit", breakable.size(), 10, 200)
	_check("fixed barricades where the paint stops", fixed.size(), 5, 60)
	var through := await _into_barricade(breakable[0], 14.0, 0.6)
	_check("into a breakable one at 50 km/h: metres past it after 3 s", through.x, 8.0, 100.0, "m")
	_check("  ...speed after", through.y, 4.0, 40.0, "m/s")
	var stopped := await _into_barricade(fixed[0], 14.0, 0.6)
	_check("into a fixed one at 50 km/h: metres past it after 3 s", stopped.x, -10.0, 0.0, "m")

	for line in lines:
		print(line)
	print("\n%s: %d failure(s)" % ["FAILED" if failures else "PASSED", failures])
	get_tree().quit(1 if failures else 0)


## Presses reset and checks the car ends up on the road where it went off,
## facing round the lap, settled on all four wheels.
func _reset_and_check(i: int) -> void:
	car.reset()
	await _wait(2.0)
	var j := track.nearest(car.global_position)
	var grounded := 0
	for w in car.wheels:
		grounded += 1 if w.grounded else 0
	_check("after reset: distance round the lap from where it went off", absf(track.distance_between(i, j)), 0.0, 20.0, "m")
	_check("  ...off the centre line (half the road is %.1f m)" % (track.widths[j] * 0.5), absf(track.lateral_offset(car.global_position, j)), 0.0, track.widths[j] * 0.5 - 1.0, "m")
	_check("  ...height above the road", car.global_position.y - track.points[j].y, -0.2, 1.0, "m")
	_check("  ...facing round the lap (cosine)", (-car.global_basis.z).dot(track.tangents[j]), 0.95, 1.0)
	_check("  ...wheels on the road", grounded, 4, 4)
	_check("  ...speed", car.linear_velocity.length(), 0.0, 0.5, "m/s")


## Drives at a barricade from 16 m short of it along the road through it, for
## 3 s. Returns how far past its line the car got (x) and its speed then (y).
func _into_barricade(b: Node3D, speed: float, throttle: float) -> Vector2:
	var at: Vector3 = b.get_meta("at")
	var along: Vector3 = b.get_meta("along")
	var start := at - along * 16.0 + Vector3(0.0, 0.3, 0.0)
	car.global_transform = Transform3D(Basis.looking_at(along, Vector3.UP), start)
	car.reset_physics_interpolation()
	await get_tree().physics_frame
	car.linear_velocity = along * speed
	car.angular_velocity = Vector3.ZERO
	for w in car.wheels:
		w.omega = speed / w.radius
	car.gear = 3
	for k in roundi(3.0 * Engine.physics_ticks_per_second):
		car.throttle_input = throttle
		car.brake_input = 0.0
		car.handbrake_input = 0.0
		car.steer_input = 0.0
		await get_tree().physics_frame
	return Vector2((car.global_position - at).dot(along), car.linear_velocity.length())


## 25 m out from the road edge, on the right, a metre above the road's height.
func _beside(i: int) -> Vector3:
	var spot := track.points[i] + track.rights[i] * (track.widths[i] * 0.5 + 25.0)
	spot.y = track.points[i].y + 1.0
	return spot


## The spot beside sample i is open ground: nothing but the ground below it,
## and no other part of the circuit nearer to it.
func _clear_beside(i: int) -> bool:
	var spot := _beside(i)
	if absf(track.distance_between(i, track.nearest(spot))) > 12.0:
		return false
	var space := track.get_world_3d().direct_space_state
	for dx: float in [-6.0, 0.0, 6.0]:
		for dz: float in [-6.0, 0.0, 6.0]:
			var from := spot + Vector3(dx, 60.0, dz)
			var hit := space.intersect_ray(PhysicsRayQueryParameters3D.create(from, from + Vector3(0.0, -120.0, 0.0), 1))
			if hit.is_empty() or (hit["collider"] as Node).name != "GroundBody":
				return false
	return true


func _drop(at: Vector3, basis: Basis) -> void:
	car.throttle_input = 0.0
	car.brake_input = 0.0        # held at a standstill, the brake would back the car up
	car.handbrake_input = 1.0
	car.steer_input = 0.0
	car.global_transform = Transform3D(basis, at)
	car.linear_velocity = Vector3.ZERO
	car.angular_velocity = Vector3.ZERO
	car.reset_physics_interpolation()


func _wait(seconds: float) -> void:
	for k in roundi(seconds * Engine.physics_ticks_per_second):
		await get_tree().physics_frame


func _from_middle(i: int) -> float:
	return Vector2(track.points[i].x, track.points[i].z).length()


func _check(label: String, value: float, lo: float, hi: float, unit := "") -> void:
	var ok := value >= lo - 1e-6 and value <= hi + 1e-6
	if not ok:
		failures += 1
	lines.append("%s %-60s %9.3f %-3s [%s .. %s]" % ["PASS" if ok else "FAIL", label, value, unit, lo, hi])


func _section(title: String) -> void:
	lines.append("\n== %s ==" % title)


func _info(label: String, value: Variant) -> void:
	lines.append("     %-60s %s" % [label, str(value)])
