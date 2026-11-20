class_name Track
extends Node3D
## A circuit built from the files tools/osm/build_track.py makes out of
## OpenStreetMap: track.json (the racing line), roads.json (every other road
## the user painted, and the barricades) and scenery.json (the city).
##
## Builds the racing surface (lane lines, kerbs and the grid are painted on
## by road.gdshader), low barriers along both edges with arrow boards at the
## corners, bridge decks and pillars, the other painted roads (drivable,
## closed off from the circuit by barricades a car can smash through, and
## shut for good where the paint stops), and around it every building, rail
## line and tree in the data, on a ground map with the lagoon.
##
## Coordinates are metres: x east, y up, z south, origin on the start/finish
## line. The racing line is a closed loop sampled every `step` metres; the
## lap timer and the autopilot ask this node where the car is on it.

const ROAD_LIFT := 0.08         ## the circuit sits just above the ground...
const BRANCH_LIFT := 0.065      ## ...and a touch above the other painted roads where they meet it
## Where two of the other roads lie over each other, each is a layer lower
## than the one on top (build_track.py picks the layers), so the two never
## fight over which is drawn in front. The bottom layer (of five) is still
## 1.7 cm above the ground.
const LAYER_STEP := 0.012
## Low concrete dividers: a driver sees over them...
const WALL_HEIGHT := 0.7
## ...but they push back up to this height. The car's body reaches a metre
## up, so a wall as low as it looks would let the body ride up onto it and
## roll the car over; this invisible lip keeps it sliding along instead.
const WALL_REACH_UP := 1.3
const WALL_GAP := 0.25          ## barrier face this far outside the road edge
const WALL_THICK := 0.45
## Barriers are slippery, so a car that touches one slides along it rather
## than gripping it. The car's body panels are slippery too (Vehicle).
const WALL_FRICTION := 0.08
const DECK_THICK := 1.3
const WORLD_LAYER := 1
const PROP_LAYER := 4           ## barricade pieces and boards a car can knock about
## A plastic water-filled road barrier: length across the road, height, depth.
const PIECE_SIZE := Vector3(1.55, 0.85, 0.5)
const PIECE_MASS := 40.0
const BOARD_SIZE := Vector2(1.7, 0.9)
const TILE := 400.0
const FLOOR_CELL := 500.0       ## the ground's collision is a grid of squares this big...
const FLOOR_MARGIN := 5000.0    ## ...reaching this far out past the edge of the map
const PILLAR_EVERY := 24.0
const MIN_STREET := 25.0        ## m: a named stretch shorter than this is a bit of junction, not a street of its own

## Plaster, paint and concrete as Lagos wears them; 10..13 are towers.
const BUILDING_COLOURS: Array[Color] = [
	Color("dcd6c8"), Color("cdbf9f"), Color("b07f68"), Color("9fb0bd"), Color("a9b89f"),
	Color("cfb1a6"), Color("e4e2dc"), Color("a3a09a"), Color("c49f5c"), Color("aaa3ae"),
	Color("6d8389"), Color("8b939c"), Color("4f5f6e"), Color("c6c5c0"),
]
## Rusty and galvanised corrugated iron, and concrete.
const ROOF_COLOURS: Array[Color] = [Color("7c5038"), Color("8a8d90"), Color("9b978f"), Color("5d4a3e"), Color("a7a39b")]
const BAND_COLOURS: Array[Color] = [Color("b3121f"), Color("ececea")]
const SIDE_BAND := Color("d8d3c6")      ## whitewashed band on the other roads' barriers
const RAIL_COLOUR := Color("625a52")
const CONCRETE := Color("aeaba4")
const DECK_COLOUR := Color("9e9a93")
const SURFACE_SHADER := preload("res://src/track/surface.gdshader")

const ROAD_SHADER := preload("res://src/track/road.gdshader")
const BUILDING_SHADER := preload("res://src/track/building.gdshader")
const GROUND_SHADER := preload("res://src/track/ground.gdshader")
const BOARD_SHADER := preload("res://src/track/board.gdshader")

@export_dir var data_dir := "res://data/tracks/lagos_island"
## Off in tests that only need the road.
@export var build_scenery := true

var length := 0.0
var step := 2.0
var points := PackedVector3Array()      ## centre of the road surface
var rights := PackedVector3Array()      ## horizontal unit vectors to the driver's right
var tangents := PackedVector3Array()
var widths := PackedFloat32Array()
var distances := PackedFloat32Array()   ## distance from the start/finish line
var kerbs := PackedInt32Array()
var lanes := PackedInt32Array()
var walls := PackedInt32Array()         ## bit 1: barrier on the left at this sample, bit 2: on the right
var sections: Array = []                ## each change of OSM street name round the lap: {"from", "name"}
## The lap as the streets it runs along, which stand in for sectors:
## {"name", "from", "to"} in metres round the lap. The one over the
## start/finish line has `to` below `from`. Bits of junction shorter than
## MIN_STREET count as part of the street before them.
var streets: Array[Dictionary] = []
var barricades: Array[Node3D] = []      ## every barricade: fixed ones are StaticBody3D, the rest pieces' parents
var floor_area := Rect2()       ## x/z extent of the ground's collision
var bridges: Array = []
var track_name := ""
var attribution := ""

var _data: Dictionary
var _roads: Dictionary
var _scenery: Dictionary


func _ready() -> void:
	var t0 := Time.get_ticks_msec()
	_load()
	_build_road()
	_build_branches()
	_build_walls()
	_build_supports()
	_build_start()
	_build_floor()
	_build_barricades()
	_build_arrows()
	if build_scenery:
		_build_ground()
		_build_rail()
		_build_buildings()
		_build_props()
	print("track: %s, %.3f km, built in %d ms" % [track_name, length / 1000.0, Time.get_ticks_msec() - t0])


# --------------------------------------------------------------------------
# Queries
# --------------------------------------------------------------------------


func count() -> int:
	return points.size()


func wrap_index(i: int) -> int:
	return posmod(i, points.size())


## Index of the racing-line sample closest to pos. With a hint (the last
## answer) only nearby samples are searched, which is all a moving car needs.
func nearest(pos: Vector3, hint := -1) -> int:
	var n := points.size()
	var best := 0
	var best_d := INF
	if hint < 0:
		for i in range(0, n, 8):
			var d := _flat_dist2(points[i], pos)
			if d < best_d:
				best_d = d
				best = i
		hint = best
	for k in range(-48, 49):
		var i := posmod(hint + k, n)
		var d := _flat_dist2(points[i], pos)
		if d < best_d:
			best_d = d
			best = i
	return best


## Signed distance along the lap from sample a to sample b, the short way round.
func distance_between(a: int, b: int) -> float:
	var d := distances[b] - distances[a]
	if d > length * 0.5:
		d -= length
	elif d < -length * 0.5:
		d += length
	return d


## How far pos is from the centre line, positive to the right.
func lateral_offset(pos: Vector3, i: int) -> float:
	return (pos - points[i]).dot(rights[i])


## A transform on the racing line `s` metres from the start (negative is
## behind it), `lateral` metres right of centre, facing the way the lap runs.
func transform_at(s: float, lateral := 0.0) -> Transform3D:
	var i := index_at(s)
	var facing := Basis.looking_at(tangents[i], Vector3.UP)
	return Transform3D(facing, points[i] + rights[i] * lateral)


## The centre lines of the other painted roads, as (x, z) points, for maps.
func side_road_lines() -> Array[PackedVector2Array]:
	var out: Array[PackedVector2Array] = []
	for r: Dictionary in _roads.get("roads", []):
		var p: Array = r["p"]
		var line := PackedVector2Array()
		for k in range(0, p.size(), 5):
			line.append(Vector2(p[k], p[k + 2]))
		if line.size() >= 2:
			out.append(line)
	return out


## The sample nearest `s` metres round the lap (negative is behind the line).
## Looked up by distance: the samples are only roughly `step` apart.
func index_at(s: float) -> int:
	var d := fposmod(s, length)
	var i := distances.bsearch(d)
	if i >= points.size():
		return 0
	if i > 0 and d - distances[i - 1] < distances[i] - d:
		i -= 1
	return wrap_index(i)


## The name of the street sample i is on.
func section_name(i: int) -> String:
	return streets[street_at(i)]["name"] if not streets.is_empty() else ""


## Which of `streets` sample i is on.
func street_at(i: int) -> int:
	var s := distances[i]
	for k in streets.size():
		var from: float = streets[k]["from"]
		var to: float = streets[k]["to"]
		if (s >= from and s < to) if from < to else (s >= from or s < to):
			return k
	return 0


## Metres from the start of street k to its end.
func street_length(k: int) -> float:
	var d: float = streets[k]["to"] - streets[k]["from"]
	return d if d > 0.0 else d + length


func _flat_dist2(a: Vector3, b: Vector3) -> float:
	return (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z) + 0.25 * (a.y - b.y) * (a.y - b.y)


# --------------------------------------------------------------------------
# Loading
# --------------------------------------------------------------------------


func _load() -> void:
	_data = JSON.parse_string(FileAccess.get_file_as_string(data_dir.path_join("track.json")))
	_roads = JSON.parse_string(FileAccess.get_file_as_string(data_dir.path_join("roads.json")))
	if build_scenery:
		_scenery = JSON.parse_string(FileAccess.get_file_as_string(data_dir.path_join("scenery.json")))
	track_name = _data["name"]
	attribution = _data["attribution"]
	step = _data["step"]
	sections = _data["sections"]
	bridges = _data["bridges"]
	var xs: Array = _data["x"]
	var ys: Array = _data["y"]
	var zs: Array = _data["z"]
	var n := xs.size()
	points.resize(n)
	widths.resize(n)
	kerbs.resize(n)
	lanes.resize(n)
	walls.resize(n)
	var wall_flags: Array = _data.get("walls", [])
	for i in n:
		points[i] = Vector3(xs[i], ys[i] + ROAD_LIFT, zs[i])
		widths[i] = _data["width"][i]
		kerbs[i] = _data["kerb"][i]
		lanes[i] = _data["lanes"][i]
		walls[i] = int(wall_flags[i]) if i < wall_flags.size() else 3
	tangents.resize(n)
	rights.resize(n)
	distances.resize(n)
	var total := 0.0
	for i in n:
		var t := points[(i + 1) % n] - points[(i - 1 + n) % n]
		tangents[i] = t.normalized()
		var flat := Vector3(t.x, 0.0, t.z).normalized()
		rights[i] = flat.cross(Vector3.UP).normalized()
		distances[i] = total
		total += points[i].distance_to(points[(i + 1) % n])
	length = total
	_build_streets()


## Joins the named sections into `streets`: the bits of junction go in with
## the street before them, which can then meet more of the same street, and
## the lap's last street runs on over the line into its first.
func _build_streets() -> void:
	streets.clear()
	for k in sections.size():
		var from: float = sections[k]["from"]
		var to: float = sections[k + 1]["from"] if k + 1 < sections.size() else length
		var label: String = sections[k]["name"]
		if not streets.is_empty() and (label == streets[-1]["name"] or to - from < MIN_STREET):
			streets[-1]["to"] = to
		else:
			streets.append({"name": label, "from": from, "to": to})
	if streets.size() > 1 and streets[-1]["name"] == streets[0]["name"]:
		streets[0]["from"] = streets[-1]["from"]
		streets.pop_back()


# --------------------------------------------------------------------------
# Mesh helpers
# --------------------------------------------------------------------------


class MeshData:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var uvs := PackedVector2Array()
	var uv2s := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	var use_uv2 := false

	## A quad a b c d (in order round its edge) facing `normal`.
	func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal: Vector3, color: Color,
			uv_a := Vector2.ZERO, uv_b := Vector2.ZERO, uv_c := Vector2.ZERO, uv_d := Vector2.ZERO,
			uv2 := Vector2.ZERO) -> void:
		var base := verts.size()
		verts.append_array([a, b, c, d])
		normals.append_array([normal, normal, normal, normal])
		colors.append_array([color, color, color, color])
		uvs.append_array([uv_a, uv_b, uv_c, uv_d])
		if use_uv2:
			uv2s.append_array([uv2, uv2, uv2, uv2])
		# Godot's front faces wind clockwise; flip if a b c winds the other way.
		if (b - a).cross(c - a).dot(normal) > 0.0:
			indices.append_array([base, base + 2, base + 1, base, base + 3, base + 2])
		else:
			indices.append_array([base, base + 1, base + 2, base, base + 2, base + 3])

	## An axis-aligned box resting on `bottom`, rotated by yaw.
	func box(bottom: Vector3, size: Vector3, yaw: float, color: Color) -> void:
		var bx := Vector3(cos(yaw), 0.0, -sin(yaw)) * size.x * 0.5
		var bz := Vector3(sin(yaw), 0.0, cos(yaw)) * size.z * 0.5
		var up := Vector3(0.0, size.y, 0.0)
		var c := [bottom - bx - bz, bottom + bx - bz, bottom + bx + bz, bottom - bx + bz]
		for k in 4:
			var p0: Vector3 = c[k]
			var p1: Vector3 = c[(k + 1) % 4]
			var n := ((p0 + p1) * 0.5 - bottom).normalized()
			quad(p0, p1, p1 + up, p0 + up, n, color)
		quad(c[0] + up, c[1] + up, c[2] + up, c[3] + up, Vector3.UP, color)

	func is_empty() -> bool:
		return verts.is_empty()

	func commit(mesh: ArrayMesh, material: Material) -> void:
		if verts.is_empty():
			return
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = verts
		arrays[Mesh.ARRAY_NORMAL] = normals
		arrays[Mesh.ARRAY_TEX_UV] = uvs
		if use_uv2:
			arrays[Mesh.ARRAY_TEX_UV2] = uv2s
		arrays[Mesh.ARRAY_COLOR] = colors
		arrays[Mesh.ARRAY_INDEX] = indices
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
		mesh.surface_set_material(mesh.get_surface_count() - 1, material)

	## Every triangle as a flat list of corners, for a collision shape.
	func faces() -> PackedVector3Array:
		var out := PackedVector3Array()
		out.resize(indices.size())
		for k in indices.size():
			out[k] = verts[indices[k]]
		return out


## Vertex-coloured concrete or asphalt with grain (surface.gdshader).
func _vertex_colour_material(roughness := 0.85) -> ShaderMaterial:
	var m := Look.grainy(SURFACE_SHADER)
	m.set_shader_parameter("roughness", roughness)
	return m


func _add_mesh(mesh: ArrayMesh, node_name: String, shadows := true) -> MeshInstance3D:
	var mi := MeshInstance3D.new()
	mi.name = node_name
	mi.mesh = mesh
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if shadows else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mi)
	return mi


func _add_collision(faces: PackedVector3Array, node_name: String, friction := 1.0) -> void:
	var body := StaticBody3D.new()
	body.name = node_name
	body.collision_layer = WORLD_LAYER
	body.collision_mask = 0
	if friction != 1.0:
		var pm := PhysicsMaterial.new()
		pm.friction = friction
		pm.bounce = 0.1
		body.physics_material_override = pm
	var shape := ConcavePolygonShape3D.new()
	shape.set_faces(faces)
	var cs := CollisionShape3D.new()
	cs.shape = shape
	body.add_child(cs)
	add_child(body)


# --------------------------------------------------------------------------
# The circuit
# --------------------------------------------------------------------------


func _build_road() -> void:
	var n := points.size()
	var md := MeshData.new()
	md.use_uv2 = true
	for k in n + 1:
		var i := k % n
		var p := points[i]
		var r := rights[i]
		var hw := widths[i] * 0.5
		# The surface runs on under the barriers, so a wheel next to the wall
		# always has road beneath it (on a viaduct there is nothing else).
		var reach := hw + WALL_GAP + WALL_THICK
		var up := r.cross(tangents[i]).normalized()
		if up.y < 0.0:
			up = -up
		var s := length if k == n else distances[i]
		var kerb := Color(1.0 if kerbs[i] < 0 else 0.0, 1.0 if kerbs[i] > 0 else 0.0, 0.0, 1.0)
		md.verts.append_array([p - r * reach, p + r * reach])
		md.normals.append_array([up, up])
		md.uvs.append_array([Vector2(-reach, s), Vector2(reach, s)])
		md.uv2s.append_array([Vector2(hw, lanes[i]), Vector2(hw, lanes[i])])
		md.colors.append_array([kerb, kerb])
	for k in n:
		var a := 2 * k
		md.indices.append_array([a, a + 2, a + 1, a + 1, a + 2, a + 3])
	var mat := Look.grainy(ROAD_SHADER)
	mat.set_shader_parameter("lap_length", length)
	var mesh := ArrayMesh.new()
	md.commit(mesh, mat)
	_add_mesh(mesh, "Road", false)
	_add_collision(md.faces(), "RoadBody")


func _band_colour(i: int) -> Color:
	@warning_ignore("integer_division")
	return BAND_COLOURS[(i / 6) % BAND_COLOURS.size()]


## Barriers along the circuit, open where another painted road leaves it
## (a breakable barricade closes each opening), and along the other roads,
## open where they meet each other or the circuit.
func _build_walls() -> void:
	var n := points.size()
	var md := MeshData.new()
	var col := MeshData.new()     # only the faces a car can touch
	for side: float in [-1.0, 1.0]:
		var bit := 1 if side < 0.0 else 2
		for i in n:
			var j := (i + 1) % n
			if not (walls[i] & bit and walls[j] & bit):
				continue
			var out_i := rights[i] * side
			var out_j := rights[j] * side
			var e_i := points[i] + out_i * (widths[i] * 0.5 + WALL_GAP)
			var e_j := points[j] + out_j * (widths[j] * 0.5 + WALL_GAP)
			_wall(md, col, e_i, e_j, out_i, out_j, _band_colour(i))
			if not walls[(i - 1 + n) % n] & bit:
				_wall_cap(md, e_i, out_i, -tangents[i])
			if not walls[(j + 1) % n] & bit:
				_wall_cap(md, e_j, out_j, tangents[j])
	for r: Dictionary in _roads["roads"]:
		var p: Array = r["p"]
		var flags: Array = r["walls"]
		@warning_ignore("integer_division")
		var n_pts := p.size() / 5
		var pts := _branch_points(r)
		var across := _branch_across(pts)
		for side: float in [-1.0, 1.0]:
			var bit := 1 if side < 0.0 else 2
			var reach_col := 3 if side < 0.0 else 4
			for k in n_pts - 1:
				if not (int(flags[k]) & bit and int(flags[k + 1]) & bit):
					continue
				var out_k := across[k] * side
				var out_l := across[k + 1] * side
				var e_k := pts[k] + out_k * (float(p[k * 5 + reach_col]) + WALL_GAP)
				var e_l := pts[k + 1] + out_l * (float(p[(k + 1) * 5 + reach_col]) + WALL_GAP)
				_wall(md, col, e_k, e_l, out_k, out_l, SIDE_BAND)
				var along := (pts[k + 1] - pts[k]).normalized()
				if k == 0 or not int(flags[k - 1]) & bit:
					_wall_cap(md, e_k, out_k, -along)
				if k + 2 >= n_pts or not int(flags[k + 2]) & bit:
					_wall_cap(md, e_l, out_l, along)
	var mesh := ArrayMesh.new()
	md.commit(mesh, _vertex_colour_material())
	_add_mesh(mesh, "Barriers")
	_add_collision(col.faces(), "BarrierBody", WALL_FRICTION)


## One stretch of barrier from e_a to e_b (its face, on the road side), `out`
## pointing away from the road.
func _wall(md: MeshData, col: MeshData, e_a: Vector3, e_b: Vector3, out_a: Vector3, out_b: Vector3, band_colour: Color) -> void:
	var down := Vector3(0.0, -0.25, 0.0)
	var band := Vector3(0.0, WALL_HEIGHT * 0.62, 0.0)
	var top := Vector3(0.0, WALL_HEIGHT, 0.0)
	var face_n := -(out_a + out_b).normalized()
	md.quad(e_a + down, e_b + down, e_b + band, e_a + band, face_n, CONCRETE)
	md.quad(e_a + band, e_b + band, e_b + top, e_a + top, face_n, band_colour)
	var o_a := e_a + out_a * WALL_THICK
	var o_b := e_b + out_b * WALL_THICK
	md.quad(e_a + top, e_b + top, o_b + top, o_a + top, Vector3.UP, CONCRETE)
	md.quad(o_a + top, o_b + top, o_b + down, o_a + down, -face_n, CONCRETE)
	var lip := Vector3(0.0, WALL_REACH_UP, 0.0)
	col.quad(e_a + down, e_b + down, e_b + lip, e_a + lip, face_n, CONCRETE)
	col.quad(e_a + lip, e_b + lip, o_b + lip, o_a + lip, Vector3.UP, CONCRETE)


## The square end of a barrier where it stops at an opening.
func _wall_cap(md: MeshData, e: Vector3, out: Vector3, facing: Vector3) -> void:
	var down := Vector3(0.0, -0.25, 0.0)
	var top := Vector3(0.0, WALL_HEIGHT, 0.0)
	var o := e + out * WALL_THICK
	md.quad(e + down, o + down, o + top, e + top, Vector3(facing.x, 0.0, facing.z).normalized(), CONCRETE)


## The centre line of one of the other painted roads, from its [x, y, z, left,
## right] points, at the height its layer is drawn at.
func _branch_points(r: Dictionary) -> PackedVector3Array:
	var p: Array = r["p"]
	var lift := BRANCH_LIFT - LAYER_STEP * int(r.get("layer", 0))
	@warning_ignore("integer_division")
	var n_pts := p.size() / 5
	var pts := PackedVector3Array()
	pts.resize(n_pts)
	for k in n_pts:
		pts[k] = Vector3(p[k * 5], float(p[k * 5 + 1]) + lift, p[k * 5 + 2])
	return pts


## Horizontal unit vectors to the right of a centre line, at each point.
func _branch_across(pts: PackedVector3Array) -> PackedVector3Array:
	var n_pts := pts.size()
	var out := PackedVector3Array()
	out.resize(n_pts)
	for k in n_pts:
		var a := pts[maxi(k - 1, 0)]
		var b := pts[mini(k + 1, n_pts - 1)]
		out[k] = Vector3(b.x - a.x, 0.0, b.z - a.z).normalized().cross(Vector3.UP).normalized()
	return out


## The other painted roads: drivable asphalt with lane lines, running on under
## their barriers like the circuit, with deck edges where they're raised.
func _build_branches() -> void:
	var tiles := {}
	var support_tiles := {}
	var col := MeshData.new()
	for r: Dictionary in _roads["roads"]:
		var p: Array = r["p"]
		@warning_ignore("integer_division")
		var n_pts := p.size() / 5
		if n_pts < 2:
			continue
		var pts := _branch_points(r)
		var across := _branch_across(pts)
		var road_lanes := float(r["lanes"])
		var md := _tile(tiles, p[0], p[2], true)
		var sup := _tile(support_tiles, p[0], p[2])
		var run := 0.0
		for k in n_pts - 1:
			var a := pts[k]
			var b := pts[k + 1]
			var hl_a := float(p[k * 5 + 3]); var hr_a := float(p[k * 5 + 4])
			var hl_b := float(p[(k + 1) * 5 + 3]); var hr_b := float(p[(k + 1) * 5 + 4])
			var la := a - across[k] * (hl_a + WALL_GAP + WALL_THICK)
			var ra := a + across[k] * (hr_a + WALL_GAP + WALL_THICK)
			var lb := b - across[k + 1] * (hl_b + WALL_GAP + WALL_THICK)
			var rb := b + across[k + 1] * (hr_b + WALL_GAP + WALL_THICK)
			var seg := a.distance_to(b)
			var half := (hl_a + hr_a) * 0.5
			var reach := half + WALL_GAP + WALL_THICK
			var none := Color(0.0, 0.0, 0.0, 1.0)
			md.quad(la, lb, rb, ra, Vector3.UP, none,
				Vector2(-reach, run), Vector2(-reach, run + seg), Vector2(reach, run + seg), Vector2(reach, run),
				Vector2(half, road_lanes))
			col.quad(la, lb, rb, ra, Vector3.UP, none)
			run += seg
			if minf(a.y, b.y) > 1.2:
				var drop := Vector3(0.0, -1.0, 0.0)
				sup.quad(la, la + drop, lb + drop, lb, -across[k], DECK_COLOUR)
				sup.quad(ra, rb, rb + drop, ra + drop, across[k], DECK_COLOUR)
				sup.quad(la + drop, ra + drop, rb + drop, lb + drop, Vector3.DOWN, DECK_COLOUR.darkened(0.25))
	var mat := Look.grainy(ROAD_SHADER)
	mat.set_shader_parameter("circuit", false)
	for key in tiles:
		var mesh := ArrayMesh.new()
		(tiles[key] as MeshData).commit(mesh, mat)
		_add_mesh(mesh, "SideRoad_%d_%d" % [key.x, key.y], false)
	var sup_mat := _vertex_colour_material()
	for key in support_tiles:
		var smd: MeshData = support_tiles[key]
		if smd.is_empty():
			continue
		var mesh := ArrayMesh.new()
		smd.commit(mesh, sup_mat)
		_add_mesh(mesh, "SideDeck_%d_%d" % [key.x, key.y])
	_add_collision(col.faces(), "SideRoadBody")


func _on_bridge(s: float) -> bool:
	for span in bridges:
		if s >= span[0] - 4.0 and s <= span[1] + 4.0:
			return true
	return false


## Decks, pillars and embankment walls under the raised parts of the circuit.
func _build_supports() -> void:
	var n := points.size()
	var md := MeshData.new()
	var next_pillar := 0.0
	for i in n:
		var j := (i + 1) % n
		var h_i := points[i].y - ROAD_LIFT
		var h_j := points[j].y - ROAD_LIFT
		if maxf(h_i, h_j) < 0.4:
			continue
		var bridge := _on_bridge(distances[i])
		var reach_i := widths[i] * 0.5 + WALL_GAP + WALL_THICK
		var reach_j := widths[j] * 0.5 + WALL_GAP + WALL_THICK
		var l_i := points[i] - rights[i] * reach_i
		var r_i := points[i] + rights[i] * reach_i
		var l_j := points[j] - rights[j] * reach_j
		var r_j := points[j] + rights[j] * reach_j
		var drop_i := Vector3(0.0, -minf(DECK_THICK, h_i + 0.3) if bridge else -(h_i + 0.5), 0.0)
		var drop_j := Vector3(0.0, -minf(DECK_THICK, h_j + 0.3) if bridge else -(h_j + 0.5), 0.0)
		var lift := Vector3(0.0, -0.25, 0.0)
		md.quad(l_i + lift, l_j + lift, l_j + drop_j, l_i + drop_i, -rights[i], DECK_COLOUR)
		md.quad(r_i + lift, r_i + drop_i, r_j + drop_j, r_j + lift, rights[i], DECK_COLOUR)
		if bridge:
			md.quad(l_i + drop_i, l_j + drop_j, r_j + drop_j, r_i + drop_i, Vector3.DOWN, DECK_COLOUR.darkened(0.25))
			if distances[i] >= next_pillar and h_i > 2.0:
				next_pillar = distances[i] + PILLAR_EVERY
				var ground := Vector3(points[i].x, -0.5, points[i].z)
				var tall := h_i - DECK_THICK + 0.5
				var yaw := atan2(tangents[i].x, tangents[i].z)
				if widths[i] > 9.0:
					for f: float in [-0.3, 0.3]:
						md.box(ground + rights[i] * widths[i] * f, Vector3(1.4, tall, 1.4), yaw, DECK_COLOUR)
				else:
					md.box(ground, Vector3(1.6, tall, 1.6), yaw, DECK_COLOUR)
	var mesh := ArrayMesh.new()
	md.commit(mesh, _vertex_colour_material())
	_add_mesh(mesh, "Supports")


## The start/finish gantry, reading WELCOME TO NUKE CITY to the cars on the grid.
func _build_start() -> void:
	var md := MeshData.new()
	var p := points[0]
	var r := rights[0]
	var t := Vector3(tangents[0].x, 0.0, tangents[0].z).normalized()
	var reach := widths[0] * 0.5 + WALL_GAP + WALL_THICK + 0.6
	var yaw := atan2(t.x, t.z)
	var dark := Color("2a2630")
	for side: float in [-1.0, 1.0]:
		md.box(p + r * reach * side + Vector3(0.0, -0.3, 0.0), Vector3(0.8, 9.2, 0.8), yaw, dark)
	var a := p - r * (reach + 0.4)
	var b := p + r * (reach + 0.4)
	var lo := Vector3(0.0, 6.2, 0.0)
	var hi := Vector3(0.0, 8.9, 0.0)
	var ht := t * 0.3
	md.quad(a + lo - ht, b + lo - ht, b + hi - ht, a + hi - ht, -t, dark)
	md.quad(a + lo + ht, b + lo + ht, b + hi + ht, a + hi + ht, t, dark)
	md.quad(a + hi - ht, b + hi - ht, b + hi + ht, a + hi + ht, Vector3.UP, dark)
	md.quad(a + lo - ht, b + lo - ht, b + lo + ht, a + lo + ht, Vector3.DOWN, dark)
	var mesh := ArrayMesh.new()
	md.commit(mesh, _vertex_colour_material())
	_add_mesh(mesh, "StartGantry")
	# A Label3D reads from its +Z side; the cars on the grid look along +t.
	var facing := Basis.looking_at(t, Vector3.UP)
	for line: Array in [["WELCOME TO NUKE CITY", 150, Color("ffc300"), 7.85],
			["LAGOS ISLAND  ·  DRIVE LIKE YOU GLOW", 54, Color("8cff2e"), 6.75]]:
		var label := Label3D.new()
		label.text = line[0]
		label.font_size = line[1]
		label.pixel_size = 0.012
		label.outline_size = int(line[1] / 5)
		label.modulate = line[2]
		label.outline_modulate = Color("120e16")
		label.double_sided = false
		label.transform = Transform3D(facing, p + Vector3(0.0, line[3], 0.0) - t * 0.34)
		add_child(label)


# --------------------------------------------------------------------------
# Barricades and arrow boards
# --------------------------------------------------------------------------


## Where another painted road leaves the circuit, a row of plastic water
## barriers a car can smash through. Where the paint stops, concrete blocks
## and a ROAD CLOSED board that nothing gets past.
func _build_barricades() -> void:
	var red := StandardMaterial3D.new()
	red.albedo_color = Color("c8141c")
	red.roughness = 0.45
	var white := StandardMaterial3D.new()
	white.albedo_color = Color("eeeeea")
	white.roughness = 0.45
	var piece_meshes: Array[Mesh] = []
	for m: Material in [red, white]:
		var bm := BoxMesh.new()
		bm.size = PIECE_SIZE
		bm.material = m
		piece_meshes.append(bm)
	var piece_shape := BoxShape3D.new()
	piece_shape.size = PIECE_SIZE
	var plastic := PhysicsMaterial.new()
	plastic.friction = 0.5
	plastic.bounce = 0.05
	var fixed_md := MeshData.new()
	var k := 0
	for b: Dictionary in _roads["barricades"]:
		var p: Array = b["p"]
		var at := Vector3(p[0], float(p[1]) + BRANCH_LIFT - LAYER_STEP * int(b.get("layer", 0)), p[2])
		var yaw: float = b["yaw"]                         # the way the road runs, out of the circuit or towards the cut
		var along := Vector3(sin(yaw), 0.0, cos(yaw))
		var across := along.cross(Vector3.UP).normalized()
		var w: float = b["w"]
		var node: Node3D
		if int(b["t"]) == 0:
			node = _fixed_barricade(fixed_md, at, along, yaw, w, k)
		else:
			var holder := Node3D.new()
			holder.name = "Barricade_%d" % k
			add_child(holder)
			var pieces := maxi(1, ceili(w / (PIECE_SIZE.x + 0.05)))
			var spacing := w / pieces
			for c in pieces:
				var body := RigidBody3D.new()
				body.name = "Piece_%d" % c
				body.mass = PIECE_MASS
				body.physics_material_override = plastic
				body.collision_layer = PROP_LAYER
				body.collision_mask = 7
				body.can_sleep = true
				body.sleeping = true          # still until something hits it
				var cs := CollisionShape3D.new()
				cs.shape = piece_shape
				body.add_child(cs)
				var mi := MeshInstance3D.new()
				mi.mesh = piece_meshes[c % 2]
				body.add_child(mi)
				var centre := at + across * ((c + 0.5) * spacing - w * 0.5) + Vector3(0.0, PIECE_SIZE.y * 0.5 + 0.01, 0.0)
				body.transform = Transform3D(Basis(Vector3.UP, yaw), centre)
				holder.add_child(body)
			node = holder
		# where it stands, which way the road runs through it, how wide it is
		node.set_meta("at", at)
		node.set_meta("along", along)
		node.set_meta("width", w)
		node.set_meta("breakable", int(b["t"]) == 1)
		barricades.append(node)
		k += 1
	var mesh := ArrayMesh.new()
	fixed_md.commit(mesh, _vertex_colour_material())
	_add_mesh(mesh, "RoadClosed")


func _fixed_barricade(md: MeshData, at: Vector3, along: Vector3, yaw: float, w: float, k: int) -> StaticBody3D:
	md.box(at + Vector3(0.0, -0.2, 0.0), Vector3(w, 1.15, 0.7), yaw, CONCRETE)
	# a striped board on two posts above the blocks
	var across := along.cross(Vector3.UP).normalized()
	var stripes := maxi(4, int(w / 0.8))
	for c in stripes:
		var a := at + across * (w * 0.45 * (2.0 * c / stripes - 1.0))
		var b := at + across * (w * 0.45 * (2.0 * (c + 1) / stripes - 1.0))
		var lo := Vector3(0.0, 1.05, 0.0)
		var hi := Vector3(0.0, 1.75, 0.0)
		var colour := Color("c8141c") if c % 2 == 0 else Color("eeeeea")
		md.quad(a + lo - along * 0.2, b + lo - along * 0.2, b + hi - along * 0.2, a + hi - along * 0.2, -along, colour)
		md.quad(a + lo + along * 0.2, b + lo + along * 0.2, b + hi + along * 0.2, a + hi + along * 0.2, along, colour)
	var body := StaticBody3D.new()
	body.name = "RoadClosed_%d" % k
	body.collision_layer = WORLD_LAYER
	body.collision_mask = 0
	var cs := CollisionShape3D.new()
	var box := BoxShape3D.new()
	box.size = Vector3(w, 1.9, 0.7)
	cs.shape = box
	body.add_child(cs)
	body.transform = Transform3D(Basis(Vector3.UP, yaw), at + Vector3(0.0, 0.75, 0.0))
	add_child(body)
	# readable by the driver coming up to it (a Label3D reads from its +Z side)
	var label := Label3D.new()
	label.text = "ROAD CLOSED"
	label.font_size = 64
	label.pixel_size = 0.01
	label.outline_size = 14
	label.modulate = Color("ffffff")
	label.outline_modulate = Color("111111")
	label.double_sided = false
	label.transform = Transform3D(Basis.looking_at(along, Vector3.UP), at + Vector3(0.0, 1.4, 0.0) - along * 0.25)
	add_child(label)
	return body


## Chevron boards on the outside of the corners, facing the cars coming in.
## One standing in a barricaded opening is knocked flying with the barricade.
func _build_arrows() -> void:
	var meshes := [_board_mesh(false), _board_mesh(true)]      # pointing right, left
	var shape := BoxShape3D.new()
	shape.size = Vector3(BOARD_SIZE.x, 1.7, 0.12)
	var fixed: Array = [[], []]
	var k := 0
	for a: Array in _data.get("arrows", []):
		var at := Vector3(a[0], float(a[1]) + ROAD_LIFT, a[2])
		var xf := Transform3D(Basis(Vector3.UP, float(a[3])), at)
		var which := 0 if int(a[4]) > 0 else 1
		if int(a[5]) == 1:
			var body := RigidBody3D.new()
			body.name = "ArrowBoard_%d" % k
			body.mass = 18.0
			body.collision_layer = PROP_LAYER
			body.collision_mask = 7
			body.can_sleep = true
			body.sleeping = true
			var cs := CollisionShape3D.new()
			cs.shape = shape
			cs.position = Vector3(0.0, 0.85, 0.0)
			body.add_child(cs)
			var mi := MeshInstance3D.new()
			mi.mesh = meshes[which]
			body.add_child(mi)
			body.transform = xf
			add_child(body)
		else:
			(fixed[which] as Array).append(xf)
		k += 1
	for which in 2:
		var xfs: Array[Transform3D] = []
		xfs.assign(fixed[which])
		_multimesh(meshes[which], xfs, "ArrowBoards%s" % ["Right", "Left"][which])


## A chevron board on two posts. Its face looks along +Z, so a driver coming
## the other way sees it; `pointing_left` maps the panel so the chevrons point
## to the driver's left instead of right.
func _board_mesh(pointing_left: bool) -> ArrayMesh:
	var panel := MeshData.new()
	var hw := BOARD_SIZE.x * 0.5
	var lo := 0.8
	var hi := lo + BOARD_SIZE.y
	var u0 := 1.0 if pointing_left else 0.0
	var u1 := 1.0 - u0
	# the driver faces -Z, so their right is +X
	panel.quad(Vector3(-hw, lo, 0.0), Vector3(hw, lo, 0.0), Vector3(hw, hi, 0.0), Vector3(-hw, hi, 0.0),
		Vector3(0.0, 0.0, 1.0), Color.WHITE, Vector2(u0, 0.0), Vector2(u1, 0.0), Vector2(u1, 1.0), Vector2(u0, 1.0))
	var posts := MeshData.new()
	for x: float in [-hw * 0.7, hw * 0.7]:
		posts.box(Vector3(x, -0.3, -0.06), Vector3(0.08, hi + 0.25, 0.08), 0.0, Color("6c6e72"))
	var mesh := ArrayMesh.new()
	var mat := ShaderMaterial.new()
	mat.shader = BOARD_SHADER
	panel.commit(mesh, mat)
	posts.commit(mesh, _vertex_colour_material(0.5))
	return mesh


# --------------------------------------------------------------------------
# The city
# --------------------------------------------------------------------------


func _build_ground() -> void:
	var g: Dictionary = _data["ground"]
	var size := Vector2(g["max_x"] - g["min_x"], g["max_z"] - g["min_z"])
	var centre := Vector3((g["max_x"] + g["min_x"]) * 0.5, 0.0, (g["max_z"] + g["min_z"]) * 0.5)
	var mat := ShaderMaterial.new()
	mat.shader = GROUND_SHADER
	mat.set_shader_parameter("ground_map", load(data_dir.path_join(g["image"])))
	mat.set_shader_parameter("grain", Look.grain())
	mat.set_shader_parameter("grain_normal", Look.grain_normal())
	mat.set_shader_parameter("ripples", Look.ripples())
	var plane := PlaneMesh.new()
	plane.size = size
	plane.material = mat
	var mi := MeshInstance3D.new()
	mi.name = "Ground"
	mi.mesh = plane
	mi.position = centre
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mi)
	# open water out to the horizon past the edge of the map
	var sea_mat := ShaderMaterial.new()
	sea_mat.shader = GROUND_SHADER
	sea_mat.set_shader_parameter("all_water", true)
	sea_mat.set_shader_parameter("grain", Look.grain())
	sea_mat.set_shader_parameter("grain_normal", Look.grain_normal())
	sea_mat.set_shader_parameter("ripples", Look.ripples())
	var sea := PlaneMesh.new()
	sea.size = Vector2(40000, 40000)
	sea.material = sea_mat
	var smi := MeshInstance3D.new()
	smi.name = "Sea"
	smi.mesh = sea
	smi.position = centre + Vector3(0.0, -0.05, 0.0)
	smi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(smi)


## The ground a car lands on off the track, land and lagoon alike: flat
## squares at height 0 reaching FLOOR_MARGIN past the map, built with or
## without the scenery. Not a WorldBoundaryShape3D: under Jolt that is only a
## 2 km square (physics/jolt_physics_3d/limits/world_boundary_shape_size)
## and most of the circuit lies outside it, so a car that went over the
## barrier out there fell for ever. Squares rather than one huge face keep
## the contact maths precise.
func _build_floor() -> void:
	var g: Dictionary = _data["ground"]
	var x0 := floorf((float(g["min_x"]) - FLOOR_MARGIN) / FLOOR_CELL) * FLOOR_CELL
	var z0 := floorf((float(g["min_z"]) - FLOOR_MARGIN) / FLOOR_CELL) * FLOOR_CELL
	var across := ceili((float(g["max_x"]) + FLOOR_MARGIN - x0) / FLOOR_CELL)
	var down := ceili((float(g["max_z"]) + FLOOR_MARGIN - z0) / FLOOR_CELL)
	var md := MeshData.new()
	for a in across:
		for b in down:
			var x := x0 + a * FLOOR_CELL
			var z := z0 + b * FLOOR_CELL
			md.quad(Vector3(x, 0.0, z), Vector3(x + FLOOR_CELL, 0.0, z),
				Vector3(x + FLOOR_CELL, 0.0, z + FLOOR_CELL), Vector3(x, 0.0, z + FLOOR_CELL), Vector3.UP, Color.WHITE)
	floor_area = Rect2(x0, z0, across * FLOOR_CELL, down * FLOOR_CELL)
	_add_collision(md.faces(), "GroundBody")


func _tile_key(x: float, z: float) -> Vector2i:
	return Vector2i(floori(x / TILE), floori(z / TILE))


func _tile(tiles: Dictionary, x: float, z: float, uv2 := false) -> MeshData:
	var key := _tile_key(x, z)
	if not tiles.has(key):
		var md := MeshData.new()
		md.use_uv2 = uv2
		tiles[key] = md
	return tiles[key]


## A ribbon along a polyline of [x, y, z, left, right] points: position, then
## how far the road reaches each side of it. The track builder narrows a road
## where it would otherwise cut into the circuit, so the two sides can differ.
## Raised stretches get a deck edge and underside; pillars come separately.
func _ribbon(md: MeshData, p: Array, colour: Color, lift: float, supports: MeshData) -> void:
	@warning_ignore("integer_division")
	var n_pts := p.size() / 5
	var pts := PackedVector3Array()
	pts.resize(n_pts)
	for k in n_pts:
		var y: float = p[k * 5 + 1]
		pts[k] = Vector3(p[k * 5], (y if y > 0.05 else 0.0) + lift, p[k * 5 + 2])
	var left := PackedVector3Array()
	var right := PackedVector3Array()
	left.resize(n_pts)
	right.resize(n_pts)
	for k in n_pts:
		var a := pts[maxi(k - 1, 0)]
		var b := pts[mini(k + 1, n_pts - 1)]
		var across := Vector3(b.x - a.x, 0.0, b.z - a.z).normalized().cross(Vector3.UP).normalized()
		left[k] = pts[k] - across * float(p[k * 5 + 3])
		right[k] = pts[k] + across * float(p[k * 5 + 4])
	for k in n_pts - 1:
		var a := pts[k]
		var b := pts[k + 1]
		md.quad(left[k], left[k + 1], right[k + 1], right[k], Vector3.UP, colour)
		if minf(a.y, b.y) > 1.2:
			var drop := Vector3(0.0, -1.0, 0.0)
			var out_l := (left[k] - a).normalized()
			var out_r := (right[k] - a).normalized()
			supports.quad(left[k], left[k] + drop, left[k + 1] + drop, left[k + 1], out_l, DECK_COLOUR)
			supports.quad(right[k], right[k + 1], right[k + 1] + drop, right[k] + drop, out_r, DECK_COLOUR)
			supports.quad(left[k] + drop, right[k] + drop, right[k + 1] + drop, left[k + 1] + drop, Vector3.DOWN, DECK_COLOUR.darkened(0.25))


## The rail line (the Blue Line along Marina) and the pillars under every
## raised road and track. Only painted roads exist, so there are no others.
func _build_rail() -> void:
	var tiles := {}
	var support_tiles := {}
	for r: Dictionary in _scenery["rail"]:
		var p: Array = r["p"]
		_ribbon(_tile(tiles, p[0], p[2]), p, RAIL_COLOUR, 0.06, _tile(support_tiles, p[0], p[2]))
	# pillars, placed by the track builder clear of the circuit
	for pl: Array in _scenery["pillars"]:
		var top: float = pl[2]
		_tile(support_tiles, pl[0], pl[1]).box(Vector3(pl[0], -0.5, pl[1]), Vector3(1.3, top + 0.5, 1.3), 0.0, DECK_COLOUR)
	var rail_mat := _vertex_colour_material(0.95)
	var sup_mat := _vertex_colour_material()
	for key in tiles:
		var mesh := ArrayMesh.new()
		(tiles[key] as MeshData).commit(mesh, rail_mat)
		_add_mesh(mesh, "Rail_%d_%d" % [key.x, key.y], false)
	for key in support_tiles:
		var md: MeshData = support_tiles[key]
		if md.is_empty():
			continue
		var mesh := ArrayMesh.new()
		md.commit(mesh, sup_mat)
		_add_mesh(mesh, "Flyovers_%d_%d" % [key.x, key.y])


func _build_buildings() -> void:
	var tiles := {}
	for b: Dictionary in _scenery["buildings"]:
		var p: Array = b["p"]
		@warning_ignore("integer_division")
		var corners := p.size() / 2
		var h: float = b["h"]
		var colour: Color = BUILDING_COLOURS[int(b["c"])]
		var md := _tile(tiles, p[0], p[1], true)
		var first := md.verts.size()
		var poly := PackedVector2Array()
		poly.resize(corners)
		var area := 0.0
		for k in corners:
			poly[k] = Vector2(p[k * 2], p[k * 2 + 1])
		for k in corners:
			var a := poly[k]
			var c := poly[(k + 1) % corners]
			area += a.x * c.y - c.x * a.y
		var turn := 1.0 if area > 0.0 else -1.0
		var run := 0.0
		for k in corners:
			var a2 := poly[k]
			var c2 := poly[(k + 1) % corners]
			var e := c2 - a2
			var el := e.length()
			if el < 0.05:
				continue
			# outward: right of the edge for a clockwise ring in (x, z), left otherwise
			var nrm := Vector3(e.y, 0.0, -e.x).normalized() * -turn
			var a := Vector3(a2.x, -0.4, a2.y)
			var c := Vector3(c2.x, -0.4, c2.y)
			var top := Vector3(0.0, h + 0.4, 0.0)
			md.quad(a, c, c + top, a + top, nrm, colour,
				Vector2(run, -0.4), Vector2(run + el, -0.4), Vector2(run + el, h), Vector2(run, h))
			run += el
		var tris := Geometry2D.triangulate_polygon(poly)
		var roof_pick := int(absf(p[0] * 7.31 + p[1] * 3.17)) % ROOF_COLOURS.size()
		var roof := Color(ROOF_COLOURS[2 if int(b["c"]) >= 10 else roof_pick], 0.0)
		var base := md.verts.size()
		for k in corners:
			md.verts.append(Vector3(poly[k].x, h, poly[k].y))
			md.normals.append(Vector3.UP)
			md.colors.append(roof)
			md.uvs.append(Vector2.ZERO)
			md.uv2s.append(Vector2.ZERO)
		for k in range(0, tris.size(), 3):
			var i0 := tris[k]
			var i1 := tris[k + 1]
			var i2 := tris[k + 2]
			var v0 := md.verts[base + i0]
			if (md.verts[base + i1] - v0).cross(md.verts[base + i2] - v0).y > 0.0:
				md.indices.append_array([base + i0, base + i2, base + i1])
			else:
				md.indices.append_array([base + i0, base + i1, base + i2])
		# towers get curtain walls; the shader also needs the height for the parapet
		var tall := 1.0 if int(b["c"]) >= 10 else 0.0
		for k in range(first, md.uv2s.size()):
			md.uv2s[k] = Vector2(tall, h)
	var mat := Look.grainy(BUILDING_SHADER)
	for key in tiles:
		var mesh := ArrayMesh.new()
		(tiles[key] as MeshData).commit(mesh, mat)
		_add_mesh(mesh, "Buildings_%d_%d" % [key.x, key.y])


func _prop_mesh(path: String) -> Mesh:
	var scene: Node = (load(path) as PackedScene).instantiate()
	var mi := scene.find_children("*", "MeshInstance3D", true, false)[0] as MeshInstance3D
	var mesh := mi.mesh.duplicate() as ArrayMesh
	for i in mesh.get_surface_count():
		var src := mesh.surface_get_material(i) as StandardMaterial3D
		if src:
			var m := src.duplicate() as StandardMaterial3D
			m.cull_mode = BaseMaterial3D.CULL_DISABLED   # palm fronds are single sheets
			mesh.surface_set_material(i, m)
	scene.free()
	return mesh


func _multimesh(mesh: Mesh, transforms: Array[Transform3D], node_name: String) -> void:
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = mesh
	mm.instance_count = transforms.size()
	for k in transforms.size():
		mm.set_instance_transform(k, transforms[k])
	var mmi := MultiMeshInstance3D.new()
	mmi.name = node_name
	mmi.multimesh = mm
	add_child(mmi)


## Trees, only where OSM maps them: single trees, and woodland and scrub.
func _build_props() -> void:
	var palm := _prop_mesh("res://assets/props/palm.glb")
	var shade := _prop_mesh("res://assets/props/shade_tree.glb")
	var palms: Array[Transform3D] = []
	var shades: Array[Transform3D] = []
	var k := 0
	for t: Array in _scenery["trees"]:
		var xf := Transform3D(Basis(Vector3.UP, t[2]).scaled(Vector3.ONE * t[3]), Vector3(t[0], 0.0, t[1]))
		if k % 3 == 0:
			palms.append(xf)
		else:
			shades.append(xf)
		k += 1
	_multimesh(palm, palms, "Palms")
	_multimesh(shade, shades, "ShadeTrees")
