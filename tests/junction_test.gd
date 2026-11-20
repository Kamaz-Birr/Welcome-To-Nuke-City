extends Node
## Where other roads meet the Lagos Island circuit, and each other: no holes a
## car can drop through, and no two roads drawn over each other at the same
## height (they flicker as the two fight over which is in front).
##
##   Godot_v4.7.2-stable_win64_console.exe --headless --path . --fixed-fps 120 res://tests/junction_test.tscn
##
## Holes: at every opening in the circuit's barrier, and along every edge of
## the other roads without a barrier, it walks out a step at a time looking
## straight down, until a barrier stops it. A drop to the ground, or of more
## than STEP_MAX, is a hole. A smaller drop onto another road is a step: two
## OSM roads overlapping at different heights (the two carriageways of a
## ramp, mapped a little wider than the gap between them). Those are counted
## but don't fail, as a barrier there would stand in the other road's lanes.

const CIRCUIT := preload("res://scenes/tracks/lagos_island.tscn")
const WALK := 14.0           ## m out from the circuit's edge
const WALK_STEP := 0.2          ## under a barrier's thickness (0.45 m), so a step can't land past one
const DROP := 0.6            ## m down from one step to the next that counts as a drop
const STEP_MAX := 1.5        ## m: a drop onto another road this far or less is a step, not a hole

var lines: Array[String] = []
var failures := 0
var track: Track


func _ready() -> void:
	_run.call_deferred()


func _run() -> void:
	var circuit: Node3D = CIRCUIT.instantiate()
	(circuit.get_node("Track") as Track).build_scenery = false
	add_child(circuit)
	await get_tree().physics_frame
	await get_tree().physics_frame
	track = circuit.get_node("Track")
	(circuit.get_node("NukeHatch") as Vehicle).player_controlled = false
	circuit.get_node("NukeHatch").process_mode = Node.PROCESS_MODE_DISABLED

	_section("Holes beside the circuit, where other roads meet it")
	var space := (track as Node3D).get_world_3d().direct_space_state
	var holes: Array[Vector3] = []          # (metres round the lap, side, metres out)
	var openings := 0
	var steps := 0
	for i in track.count():
		for side: float in [-1.0, 1.0]:
			var bit := 1 if side < 0.0 else 2
			if track.walls[i] & bit:
				continue
			openings += 1
			var out := track.rights[i] * side
			var edge := track.widths[i] * 0.5 + Track.WALL_GAP + Track.WALL_THICK
			var walk := _walk(space, track.points[i], out, edge + 0.25, edge + WALK, track.points[i].y)
			steps += int(walk["steps"])
			if walk["hole"] >= 0.0:
				holes.append(Vector3(track.distances[i], side, float(walk["hole"]) - edge))
	_info("barrier openings looked out of", "%d samples (%.0f m)" % [openings, openings * track.step])
	_check("samples with a hole beside them", holes.size(), 0, 0)
	_check("  ...or a step down onto another road", steps, 0, 0)
	for spot in _spots(holes):
		_info("  hole", spot)

	# The other roads are drivable too, once a car is through a barricade.
	_section("Holes beside the other roads, where they meet each other")
	var roads: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(track.data_dir.path_join("roads.json")))
	var side_holes: Array[String] = []
	var looked := 0
	var side_steps := 0
	for r: Dictionary in roads["roads"]:
		var p: Array = r["p"]
		var flags: Array = r["walls"]
		var lift := Track.BRANCH_LIFT - Track.LAYER_STEP * int(r.get("layer", 0))
		@warning_ignore("integer_division")
		var n_pts := p.size() / 5
		# not from either end point: a walk from one runs along the very edge
		# where the surface stops
		for k in range(1, n_pts - 1):
			var a := Vector3(p[maxi(k - 1, 0) * 5], 0.0, p[maxi(k - 1, 0) * 5 + 2])
			var b := Vector3(p[mini(k + 1, n_pts - 1) * 5], 0.0, p[mini(k + 1, n_pts - 1) * 5 + 2])
			var across := (b - a).normalized().cross(Vector3.UP).normalized()
			var centre := Vector3(p[k * 5], float(p[k * 5 + 1]) + lift, p[k * 5 + 2])
			for side: float in [-1.0, 1.0]:
				if int(flags[k]) & (1 if side < 0.0 else 2):
					continue
				looked += 1
				# from the centre line, so a barrier on the way (the circuit's,
				# where this road runs under it) stops the walk
				var edge := float(p[k * 5 + (3 if side < 0.0 else 4)]) + Track.WALL_GAP + Track.WALL_THICK
				var walk := _walk(space, centre, across * side, 0.0, edge + WALK, centre.y)
				side_steps += int(walk["steps"])
				if walk["hole"] >= 0.0:
					var at := centre + across * side * float(walk["hole"])
					side_holes.append("%s, point %d of %d, %s side, %.1f m up, %.1f m past its edge, at x %.1f z %.1f" % [
						r["name"], k, n_pts - 1, "left" if side < 0.0 else "right", centre.y, float(walk["hole"]) - edge, at.x, at.z])
	_info("open road edges looked out of", "%d points" % looked)
	# Known: 16 points in five junctions of the other roads, among the
	# interchanges' slip roads (Ikoyi, Awolowo Road, Onikan, Eko Bridge, Third
	# Axial Road), all off the circuit behind its barricades. There were 334
	# before build_track.py carried roads on under the circuit and into each
	# other. Don't let it grow.
	_check("points with a hole beside them (16 known)", side_holes.size(), 0, 16)
	_info("  ...and a step down onto another road", "%d points" % side_steps)
	for line in side_holes.slice(0, 40):
		_info("  hole", line)

	_section("Roads drawn over each other at the same height")
	_check("other roads overlapping one on the same layer", _same_layer_overlaps(roads["roads"]), 0, 0)

	for line in lines:
		print(line)
	print("\n%s: %d failure(s)" % ["FAILED" if failures else "PASSED", failures])
	get_tree().quit(1 if failures else 0)


## Walks from `from` along `out`, from d0 to d1 metres a step at a time,
## starting on a road at road_y. Returns where it found a hole ("hole", -1 if
## none) and how many steps down onto another road it took ("steps").
func _walk(space: PhysicsDirectSpaceState3D, from: Vector3, out: Vector3, d0: float, d1: float, road_y: float) -> Dictionary:
	var d := d0
	var steps := 0
	while d < d1:
		var hit := _down(space, from + out * d, road_y)
		var y: float = hit["y"]
		if y > road_y + 0.9:
			break                        # a barrier
		if y < road_y - DROP:
			if hit["ground"] or y < road_y - STEP_MAX:
				return {"hole": d, "steps": steps}
			steps += 1
		road_y = y
		d += WALK_STEP
	return {"hole": -1.0, "steps": steps}


## Pairs of the other roads' pieces that overlap on the same layer, a metre or
## more into each other and level (within 0.3 m): those two would flicker.
func _same_layer_overlaps(pieces: Array) -> int:
	var cell := 20.0
	var grid := {}
	var samples: Array = []        # [x, z, y, reach, piece, layer]
	for pi in pieces.size():
		var p: Array = pieces[pi]["p"]
		@warning_ignore("integer_division")
		var n_pts := p.size() / 5
		for k in n_pts:
			var smp := [float(p[k * 5]), float(p[k * 5 + 2]), float(p[k * 5 + 1]),
				maxf(float(p[k * 5 + 3]), float(p[k * 5 + 4])) + Track.WALL_GAP + Track.WALL_THICK, pi, int(pieces[pi].get("layer", 0))]
			var key := Vector2i(floori(float(smp[0]) / cell), floori(float(smp[1]) / cell))
			if not grid.has(key):
				grid[key] = []
			grid[key].append(samples.size())
			samples.append(smp)
	var pairs := {}
	for a: Array in samples:
		var key := Vector2i(floori(float(a[0]) / cell), floori(float(a[1]) / cell))
		for gx in range(key.x - 1, key.x + 2):
			for gz in range(key.y - 1, key.y + 2):
				for j: int in grid.get(Vector2i(gx, gz), []):
					var b: Array = samples[j]
					if int(b[4]) <= int(a[4]) or int(b[5]) != int(a[5]) or absf(float(a[2]) - float(b[2])) > 0.3:
						continue
					if Vector2(a[0], a[1]).distance_to(Vector2(b[0], b[1])) < float(a[3]) + float(b[3]) - 1.0:
						pairs[Vector2i(a[4], b[4])] = true
	for pair: Vector2i in pairs:
		_info("  same layer, overlapping", "%s and %s, layer %d" % [pieces[pair.x]["name"], pieces[pair.y]["name"], int(pieces[pair.x].get("layer", 0))])
	return pairs.size()


## The first thing straight down at q, from above the tops of the barriers
## beside a road at road_y (a road just higher has its barriers' tops up to
## 1.9 m above road_y) but under any deck crossing over it: its height ("y",
## -INF for nothing) and whether it's the ground ("ground").
func _down(space: PhysicsDirectSpaceState3D, q: Vector3, road_y: float) -> Dictionary:
	var ray := PhysicsRayQueryParameters3D.create(Vector3(q.x, road_y + 2.4, q.z), Vector3(q.x, road_y - 60.0, q.z), Track.WORLD_LAYER)
	var hit := space.intersect_ray(ray)
	if hit.is_empty():
		return {"y": -INF, "ground": true}
	return {"y": (hit["position"] as Vector3).y, "ground": (hit["collider"] as Node).name == "GroundBody"}


## Holes next to each other round the lap, as one line each: where, which
## side, how far out.
func _spots(holes: Array[Vector3]) -> Array[String]:
	var out: Array[String] = []
	var k := 0
	while k < holes.size():
		var j := k
		while j + 1 < holes.size() and holes[j + 1].x - holes[j].x < 8.0 and holes[j + 1].y == holes[k].y:
			j += 1
		var i := track.index_at(holes[k].x)
		var edge := track.widths[i] * 0.5 + Track.WALL_GAP + Track.WALL_THICK
		var at := track.points[i] + track.rights[i] * holes[k].y * (edge + holes[k].z)
		out.append("%.0f-%.0f m (%s), %s side, %.1f m up, from %.1f m past the edge, at x %.1f z %.1f" % [holes[k].x, holes[j].x,
			track.section_name(i), "left" if holes[k].y < 0.0 else "right", track.points[i].y, holes[k].z, at.x, at.z])
		k = j + 1
	return out


func _check(label: String, value: float, lo: float, hi: float, unit := "") -> void:
	var ok := value >= lo - 1e-6 and value <= hi + 1e-6
	if not ok:
		failures += 1
	lines.append("%s %-60s %9.3f %-3s [%s .. %s]" % ["PASS" if ok else "FAIL", label, value, unit, lo, hi])


func _section(title: String) -> void:
	lines.append("\n== %s ==" % title)


func _info(label: String, value: Variant) -> void:
	lines.append("     %-60s %s" % [label, str(value)])
