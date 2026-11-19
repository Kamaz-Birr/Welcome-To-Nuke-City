class_name Track
extends Node3D
## A circuit built from the files tools/osm/build_track.py makes out of
## OpenStreetMap: track.json (the racing line) and scenery.json (the city).
##
## Builds the racing surface (lane lines, kerbs and the grid are painted on
## by road.gdshader), barriers along both edges, bridge decks and pillars,
## and around it every building, road, rail line and tree in the data, on a
## ground map with the lagoon.
##
## Coordinates are metres: x east, y up, z south, origin on the start/finish
## line. The racing line is a closed loop sampled every `step` metres; the
## lap timer and the autopilot ask this node where the car is on it.

const ROAD_LIFT := 0.08         ## the circuit sits just above the ground and the side roads
const SIDE_ROAD_LIFT := 0.03
const WALL_HEIGHT := 1.05
const WALL_GAP := 0.25          ## barrier face this far outside the road edge
const WALL_THICK := 0.45
## Barriers are slippery, so a car that touches one slides along it rather
## than gripping it. The car's body panels are slippery too (Vehicle).
const WALL_FRICTION := 0.08
const DECK_THICK := 1.3
const WORLD_LAYER := 1
const TILE := 400.0
const FLOOR_CELL := 500.0       ## the ground's collision is a grid of squares this big...
const FLOOR_MARGIN := 5000.0    ## ...reaching this far out past the edge of the map
const PILLAR_EVERY := 24.0

## Plaster, paint and concrete as Lagos wears them; 10..13 are towers.
const BUILDING_COLOURS: Array[Color] = [
	Color("dcd6c8"), Color("cdbf9f"), Color("b07f68"), Color("9fb0bd"), Color("a9b89f"),
	Color("cfb1a6"), Color("e4e2dc"), Color("a3a09a"), Color("c49f5c"), Color("aaa3ae"),
	Color("6d8389"), Color("8b939c"), Color("4f5f6e"), Color("c6c5c0"),
]
## Rusty and galvanised corrugated iron, and concrete.
const ROOF_COLOURS: Array[Color] = [Color("7c5038"), Color("8a8d90"), Color("9b978f"), Color("5d4a3e"), Color("a7a39b")]
const BAND_COLOURS: Array[Color] = [Color("b3121f"), Color("ececea")]
const SIDE_ROAD_COLOURS: Array[Color] = [Color("3c3d41"), Color("424347"), Color("494a4d"), Color("58585b")]
const RAIL_COLOUR := Color("625a52")
const CONCRETE := Color("aeaba4")
const DECK_COLOUR := Color("9e9a93")
const SURFACE_SHADER := preload("res://src/track/surface.gdshader")

const ROAD_SHADER := preload("res://src/track/road.gdshader")
const BUILDING_SHADER := preload("res://src/track/building.gdshader")
const GROUND_SHADER := preload("res://src/track/ground.gdshader")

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
var sections: Array = []
var floor_area := Rect2()       ## x/z extent of the ground's collision
var bridges: Array = []
var track_name := ""
var attribution := ""

var _data: Dictionary
var _scenery: Dictionary


func _ready() -> void:
	var t0 := Time.get_ticks_msec()
	_load()
	_build_road()
	_build_walls()
	_build_supports()
	_build_start()
	_build_floor()
	if build_scenery:
		_build_ground()
		_build_side_roads()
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
	var i := wrap_index(roundi(fposmod(s, length) / step))
	var basis := Basis.looking_at(tangents[i], Vector3.UP)
	return Transform3D(basis, points[i] + rights[i] * lateral)


func section_name(i: int) -> String:
	var s := distances[i]
	var name := ""
	for sec in sections:
		if sec["from"] <= s:
			name = sec["name"]
	return name


func _flat_dist2(a: Vector3, b: Vector3) -> float:
	return (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z) + 0.25 * (a.y - b.y) * (a.y - b.y)


# --------------------------------------------------------------------------
# Loading
# --------------------------------------------------------------------------


func _load() -> void:
	_data = JSON.parse_string(FileAccess.get_file_as_string(data_dir.path_join("track.json")))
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
	for i in n:
		points[i] = Vector3(xs[i], ys[i] + ROAD_LIFT, zs[i])
		widths[i] = _data["width"][i]
		kerbs[i] = _data["kerb"][i]
		lanes[i] = _data["lanes"][i]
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
			uv_a := Vector2.ZERO, uv_b := Vector2.ZERO, uv_c := Vector2.ZERO, uv_d := Vector2.ZERO) -> void:
		var base := verts.size()
		verts.append_array([a, b, c, d])
		normals.append_array([normal, normal, normal, normal])
		colors.append_array([color, color, color, color])
		uvs.append_array([uv_a, uv_b, uv_c, uv_d])
		if use_uv2:
			uv2s.append_array([Vector2.ZERO, Vector2.ZERO, Vector2.ZERO, Vector2.ZERO])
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
	return BAND_COLOURS[(i / 6) % BAND_COLOURS.size()]


func _build_walls() -> void:
	var n := points.size()
	var md := MeshData.new()
	var col := MeshData.new()     # only the faces a car can touch
	for side: float in [-1.0, 1.0]:
		for i in n:
			var j := (i + 1) % n
			var out_i := rights[i] * side
			var out_j := rights[j] * side
			var e_i := points[i] + out_i * (widths[i] * 0.5 + WALL_GAP)
			var e_j := points[j] + out_j * (widths[j] * 0.5 + WALL_GAP)
			var down := Vector3(0.0, -0.25, 0.0)
			var band := Vector3(0.0, WALL_HEIGHT * 0.74, 0.0)
			var top := Vector3(0.0, WALL_HEIGHT, 0.0)
			var face_n := -(out_i + out_j).normalized()
			md.quad(e_i + down, e_j + down, e_j + band, e_i + band, face_n, CONCRETE)
			md.quad(e_i + band, e_j + band, e_j + top, e_i + top, face_n, _band_colour(i))
			var o_i := e_i + out_i * WALL_THICK
			var o_j := e_j + out_j * WALL_THICK
			md.quad(e_i + top, e_j + top, o_j + top, o_i + top, Vector3.UP, CONCRETE)
			md.quad(o_i + top, o_j + top, o_j + down, o_i + down, -face_n, CONCRETE)
			col.quad(e_i + down, e_j + down, e_j + top, e_i + top, face_n, CONCRETE)
			col.quad(e_i + top, e_j + top, o_j + top, o_i + top, Vector3.UP, CONCRETE)
	var mesh := ArrayMesh.new()
	md.commit(mesh, _vertex_colour_material())
	_add_mesh(mesh, "Barriers")
	_add_collision(col.faces(), "BarrierBody", WALL_FRICTION)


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
	var count := p.size() / 5
	var pts := PackedVector3Array()
	pts.resize(count)
	for k in count:
		var y: float = p[k * 5 + 1]
		pts[k] = Vector3(p[k * 5], (y if y > 0.05 else 0.0) + lift, p[k * 5 + 2])
	var left := PackedVector3Array()
	var right := PackedVector3Array()
	left.resize(count)
	right.resize(count)
	for k in count:
		var a := pts[maxi(k - 1, 0)]
		var b := pts[mini(k + 1, count - 1)]
		var across := Vector3(b.x - a.x, 0.0, b.z - a.z).normalized().cross(Vector3.UP).normalized()
		left[k] = pts[k] - across * float(p[k * 5 + 3])
		right[k] = pts[k] + across * float(p[k * 5 + 4])
	for k in count - 1:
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


func _build_side_roads() -> void:
	var tiles := {}
	var support_tiles := {}
	for r: Dictionary in _scenery["roads"]:
		var p: Array = r["p"]
		var kind: int = r["k"]
		var lift := SIDE_ROAD_LIFT - kind * 0.004
		_ribbon(_tile(tiles, p[0], p[2]), p, SIDE_ROAD_COLOURS[mini(kind, 3)], lift, _tile(support_tiles, p[0], p[2]))
	for r: Dictionary in _scenery["rail"]:
		var p: Array = r["p"]
		_ribbon(_tile(tiles, p[0], p[2]), p, RAIL_COLOUR, 0.06, _tile(support_tiles, p[0], p[2]))
	# pillars, placed by the track builder clear of the circuit
	for pl: Array in _scenery["pillars"]:
		var top: float = pl[2]
		_tile(support_tiles, pl[0], pl[1]).box(Vector3(pl[0], -0.5, pl[1]), Vector3(1.3, top + 0.5, 1.3), 0.0, DECK_COLOUR)
	var road_mat := _vertex_colour_material(0.95)
	var sup_mat := _vertex_colour_material()
	for key in tiles:
		var mesh := ArrayMesh.new()
		(tiles[key] as MeshData).commit(mesh, road_mat)
		_add_mesh(mesh, "Roads_%d_%d" % [key.x, key.y], false)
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
		var count := p.size() / 2
		var h: float = b["h"]
		var colour: Color = BUILDING_COLOURS[int(b["c"])]
		var md := _tile(tiles, p[0], p[1], true)
		var first := md.verts.size()
		var poly := PackedVector2Array()
		poly.resize(count)
		var area := 0.0
		for k in count:
			poly[k] = Vector2(p[k * 2], p[k * 2 + 1])
		for k in count:
			var a := poly[k]
			var c := poly[(k + 1) % count]
			area += a.x * c.y - c.x * a.y
		var turn := 1.0 if area > 0.0 else -1.0
		var run := 0.0
		for k in count:
			var a2 := poly[k]
			var c2 := poly[(k + 1) % count]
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
		for k in count:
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


func _build_props() -> void:
	var lamp := _prop_mesh("res://assets/props/street_lamp.glb")
	var palm := _prop_mesh("res://assets/props/palm.glb")
	var shade := _prop_mesh("res://assets/props/shade_tree.glb")
	var lamps: Array[Transform3D] = []
	for l: Array in _data["lamps"]:
		# on the barrier to the driver's left (the median on the dual carriageways),
		# arm reaching out over the road
		var i := nearest(Vector3(l[0], l[1], l[2]))
		var r := rights[i]
		var basis := Basis(r, Vector3.UP, r.cross(Vector3.UP))
		var at := points[i] - r * (widths[i] * 0.5 + WALL_GAP + WALL_THICK * 0.5)
		lamps.append(Transform3D(basis, Vector3(at.x, at.y - ROAD_LIFT + WALL_HEIGHT - 0.9, at.z)))
	_multimesh(lamp, lamps, "Lamps")
	var palms: Array[Transform3D] = []
	var shades: Array[Transform3D] = []
	for p: Array in _data["palms"]:
		palms.append(Transform3D(Basis(Vector3.UP, p[3]).scaled(Vector3.ONE * p[4]), Vector3(p[0], 0.0, p[2])))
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
