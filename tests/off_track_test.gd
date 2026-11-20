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
var circuit: Node3D


func _ready() -> void:
	_run.call_deferred()


func _run() -> void:
	circuit = CIRCUIT.instantiate()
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
	@warning_ignore("integer_division")
	timer.index = track.wrap_index(street + track.count() / 2)
	_drop(_beside(street), track.transform_at(track.distances[street]).basis)
	await _wait(1.0)
	car.reset()
	await _wait(0.1)
	_check("samples between the timer and the car", absf(track.distance_between(timer.index, track.nearest(car.global_position))) / track.step, 0.0, 2.0)

	_section("Streets (they stand in for sectors)")
	var covered := 0.0
	var shortest := INF
	var gaps := 0
	var same_as_next := 0
	for s in track.streets.size():
		var this_street: Dictionary = track.streets[s]
		var next_street: Dictionary = track.streets[(s + 1) % track.streets.size()]
		covered += track.street_length(s)
		shortest = minf(shortest, track.street_length(s))
		if absf(fposmod(float(next_street["from"]) - float(this_street["to"]) + 1.0, track.length) - 1.0) > 0.01:
			gaps += 1
		if next_street["name"] == this_street["name"]:
			same_as_next += 1
	_check("streets round the lap", track.streets.size(), 15, 40)
	_check("metres the streets cover, less the lap", covered - track.length, -0.5, 0.5, "m")
	_check("gaps or overlaps between one street and the next", gaps, 0, 0)
	_check("streets with the same name as the next", same_as_next, 0, 0)
	_check("shortest street", shortest, Track.MIN_STREET, 5000.0, "m")
	_check("the street over the line runs on into the first (1 = yes)", 1.0 if track.street_at(0) == track.street_at(track.count() - 1) else 0.0, 1.0, 1.0)
	_info("over the line", track.streets[track.street_at(0)]["name"])

	_section("Minimap")
	var minimap: Minimap = circuit.get_node("HUD/Minimap")
	var panel := Rect2(Vector2.ZERO, Minimap.MAP_SIZE)
	var outside := 0
	for p in track.points:
		if not panel.grow(0.5).has_point(minimap.to_map(p)):
			outside += 1
	_check("circuit samples drawn outside the map panel", outside, 0, 0)
	_check("other painted roads on the map", track.side_road_lines().size(), 50, 1000)
	var blue := Minimap.CIRCUIT
	var green := Minimap.CURRENT_STREET
	var grey := Minimap.SIDE_ROAD
	_check("the circuit is blue (blue over red and green)", minf(blue.b - blue.r, blue.b - blue.g), 0.3, 1.0)
	_check("the street the car is on is green (green over red and blue)", minf(green.g - green.r, green.g - green.b), 0.3, 1.0)
	_check("the other roads are grey (channel spread)", maxf(maxf(grey.r, grey.g), grey.b) - minf(minf(grey.r, grey.g), grey.b), 0.0, 0.08)
	# halfway round the lap, the map lights the street the car is on, from its
	# start to its end, and it's the one the lap readout names
	var mid := track.index_at(track.length * 0.5)
	var expected := track.street_at(mid)
	_drop(track.points[mid] + Vector3(0.0, 0.5, 0.0), track.transform_at(track.distances[mid]).basis)
	timer.find_car()
	await _wait(0.1)
	_info("halfway round", "%s, %.0f m long" % [track.streets[expected]["name"], track.street_length(expected)])
	_check("street lit up halfway round, less the one the car is on", minimap.street - expected, 0.0, 0.0)
	_check("  ...the one the lap readout names (1 = yes)", 1.0 if track.section_name(timer.index) == track.streets[minimap.street]["name"] else 0.0, 1.0, 1.0)
	var lit := minimap.street_line(expected)
	var lit_from := minimap.to_map(track.points[track.index_at(track.streets[expected]["from"])])
	var lit_to := minimap.to_map(track.points[track.index_at(track.streets[expected]["to"])])
	_check("  ...green starts where the street does, px", lit[0].distance_to(lit_from), 0.0, 0.5)
	_check("  ...and ends where it does, px", lit[lit.size() - 1].distance_to(lit_to), 0.0, 0.5)
	_drop(track.points[0] + Vector3(0.0, 0.5, 0.0), track.transform_at(0.0).basis)
	timer.find_car()
	await _wait(0.1)
	_check("on the start line, the street over it is lit (1 = yes)", 1.0 if minimap.street == track.street_at(track.count() - 1) else 0.0, 1.0, 1.0)
	# the marker follows the car: 100 m east should move it 100 m worth of map to the right
	car.global_position = track.points[0] + Vector3(0.0, 0.5, 0.0)
	var here := minimap.to_map(car.global_position)
	var there := minimap.to_map(car.global_position + Vector3(100.0, 0.0, 0.0))
	_check("marker on the start line: px from where the line is drawn", here.distance_to(minimap.to_map(track.points[0])), 0.0, 0.5)
	_check("100 m east moves the marker right, px", there.x - here.x, 4.0, 30.0)
	_check("  ...and not up or down, px", absf(there.y - here.y), 0.0, 0.01)
	var north := minimap.to_map(car.global_position + Vector3(0.0, 0.0, -100.0))
	_check("100 m north moves it up the map, px", here.y - north.y, 4.0, 30.0)

	_section("Sector timing: each street is timed")
	var race_hud: RaceHud = circuit.get_node("HUD/RaceHud")
	var st := 1
	var st_from: float = track.streets[st]["from"]
	var st_len := track.street_length(st)
	var st_end := st_from + st_len
	_info("timed street", "sector %d, %s, %.0f m" % [st + 1, track.streets[st]["name"], st_len])
	var reports: Array[Array] = []
	timer.sector_completed.connect(func(k_street: int, t: float, d: float, best: bool) -> void:
		reports.append([k_street, t, d, best]))
	await _glide(st_from - 12.0, st_end + 12.0, 25.0)
	var first := _report_for(reports, st)
	_check("first time through at 25 m/s: time, less length / speed", first[1] - st_len / 25.0, -0.12, 0.12, "s")
	_check("  ...a best (1 = yes)", 1.0 if first[3] else 0.0, 1.0, 1.0)
	_check("  ...split says BEST (1 = yes)", 1.0 if race_hud.split_note() == "BEST" else 0.0, 1.0, 1.0)
	_check("street joined partway: splits it reported", reports.filter(func(r: Array) -> bool: return r[0] == 0).size(), 0, 0)
	_check("ideal lap before every street has a best", timer.ideal_lap(), -1.0, -1.0, "s")
	reports.clear()
	await _glide(st_from - 12.0, st_end + 12.0, 30.0)
	var quicker := _report_for(reports, st)
	_check("again at 30 m/s: against the best, less what it should be", quicker[2] - (st_len / 30.0 - st_len / 25.0), -0.12, 0.12, "s")
	_check("  ...a new best (1 = yes)", 1.0 if quicker[3] else 0.0, 1.0, 1.0)
	_check("  ...the street's best is now this time, less it", timer.best_sectors[st] - quicker[1], 0.0, 0.0, "s")
	_check("  ...split shows it quicker (1 = starts with -)", 1.0 if race_hud.split_note().begins_with("-") else 0.0, 1.0, 1.0)
	reports.clear()
	await _glide(st_from - 12.0, st_end + 12.0, 20.0)
	var slower := _report_for(reports, st)
	_check("at 20 m/s: seconds off the best", slower[2], 0.5, 10.0, "s")
	_check("  ...not a best (1 = yes)", 0.0 if slower[3] else 1.0, 1.0, 1.0)
	_check("  ...the best stays the 30 m/s one, less it", timer.best_sectors[st] - quicker[1], 0.0, 0.0, "s")
	_check("  ...split shows it slower (1 = starts with +)", 1.0 if race_hud.split_note().begins_with("+") else 0.0, 1.0, 1.0)
	reports.clear()
	await _glide(st_from - 12.0, st_end + 12.0, 30.0, st_from + st_len * 0.4, st_from + st_len * 0.6)
	_check("off the road partway: time (-1 is no time)", _report_for(reports, st)[1], -1.0, -1.0, "s")
	_check("  ...split says NO TIME (1 = yes)", 1.0 if race_hud.split_note() == "NO TIME" else 0.0, 1.0, 1.0)
	reports.clear()
	await _glide(st_from - 12.0, st_end + 12.0, 30.0, INF, -INF, st_from + st_len * 0.5)
	_check("reset partway: time (-1 is no time)", _report_for(reports, st)[1], -1.0, -1.0, "s")
	reports.clear()
	await _glide(st_from - 12.0, st_end + 12.0, 30.0)
	_check("clean again after that: time, less length / speed", _report_for(reports, st)[1] - st_len / 30.0, -0.12, 0.12, "s")
	var kept := timer.best_sectors.duplicate()
	timer.best_sectors.fill(10.0)
	_check("ideal lap with every street at 10 s, less 10 s each", timer.ideal_lap() - 10.0 * track.streets.size(), 0.0, 0.001, "s")
	timer.best_sectors = kept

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
	if b.get_meta("breakable"):
		# from the circuit, as a driver comes at it: the run-up starts where
		# the line back from the barricade crosses the circuit's centre line
		# (any further back is the far side of the circuit, behind its barrier)
		var best := INF
		for k in 61:
			var q := at - along * (k * 0.5)
			var i := track.nearest(q)
			var off := absf(track.lateral_offset(q, i))
			if off < best:
				best = off
				start = Vector3(q.x, track.points[i].y + 0.3, q.z)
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


## Carries the car along the racing line from s0 to s1 metres round the lap at
## `speed`, a tick at a time, as if it were driven there. Between off_from and
## off_to it runs well off to the right of the road; at reset_at it gets what a
## reset gives the lap timer.
func _glide(s0: float, s1: float, speed: float, off_from := INF, off_to := -INF, reset_at := INF) -> void:
	car.throttle_input = 0.0
	car.brake_input = 0.0
	timer.find_car()
	var s := s0
	var was_reset := false
	while s < s1:
		var i := track.index_at(s)
		var lateral := track.widths[i] * 0.5 + LapTimer.OFF_ROAD + 2.0 if s >= off_from and s <= off_to else 0.0
		var xf := track.transform_at(s, lateral)
		xf.origin.y += 0.4
		car.global_transform = xf
		car.linear_velocity = Vector3.ZERO
		car.angular_velocity = Vector3.ZERO
		if s >= reset_at and not was_reset:
			timer.find_car()
			was_reset = true
		await get_tree().physics_frame
		s += speed / Engine.physics_ticks_per_second


## The split reported for street k: [street, time, delta, is_best], or a
## time of -2 if it reported none.
func _report_for(reports: Array[Array], k: int) -> Array:
	for r in reports:
		if r[0] == k:
			return r
	return [k, -2.0, 0.0, false]


func _drop(at: Vector3, basis: Basis) -> void:
	car.throttle_input = 0.0
	car.brake_input = 1.0
	car.handbrake_input = 0.0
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
