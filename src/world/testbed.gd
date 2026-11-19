extends Node3D
## The tuning ground: a painted straight with distance boards every 100 m, a
## cone slalom and a jump off to the right, a skidpad to the left, and a ring
## of city blocks on the horizon so there is something to judge speed against.
##
## Command-line options, after a bare "--":
##   --demo             the car drives itself
##   --showcase         fixed camera looking at the parked car
##   --shot=<file.png>  save a screenshot and quit
##   --shot-frame=<n>   frame to capture (default 240)
##   --window=<WxH>     start in a window of that size instead of fullscreen
##                      (Godot's own --windowed can't override exclusive fullscreen)

const CONE_ORANGE := Color("ff6a13")
const CITY_COLOURS: Array[Color] = [
	Color("c9b79c"), Color("a8b5a2"), Color("d9a5a0"), Color("9fb4c7"),
	Color("e0c36e"), Color("8f8a99"), Color("b9a48a"),
]
const NEON: Array[Color] = [Color("ff2bd6"), Color("20f0ff"), Color("8cff2e")]
const PROPS_LAYER := 4

@onready var car: Vehicle = $NukeHatch
@onready var camera: ChaseCamera = $ChaseCamera
@onready var gauges: Gauges = $HUD/Gauges
@onready var rumble: PadRumble = $PadRumble

var _args := {}
var _frame := 0
var _materials := {}


func _ready() -> void:
	_args = _parse_args()
	if _args.has("window"):
		_open_window(_args["window"])
	camera.target = car
	car.was_reset.connect(camera.snap)
	gauges.vehicle = car
	rumble.vehicle = car
	_build_sign()
	_build_distance_boards()
	_build_slalom()
	_build_jump()
	_build_city()
	if _args.has("demo") or _args.has("showcase"):
		car.player_controlled = false
	if _args.has("showcase"):
		camera.target = null
		camera.global_position = Vector3(4.6, 1.5, -5.4)
		camera.look_at(Vector3(0.0, 0.7, 0.0))


func _physics_process(_delta: float) -> void:
	if _args.has("demo"):
		car.throttle_input = 0.8
		car.steer_input = 0.0


func _process(_delta: float) -> void:
	_frame += 1
	if _args.has("shot") and _frame == int(_args.get("shot-frame", "240")):
		await RenderingServer.frame_post_draw
		var path: String = _args["shot"]
		get_viewport().get_texture().get_image().save_png(path)
		print("screenshot: ", path)
		get_tree().quit()


func _open_window(spec: String) -> void:
	var dims := spec.split("x")
	if dims.size() != 2 or not dims[0].is_valid_int() or not dims[1].is_valid_int():
		push_warning("--window wants WIDTHxHEIGHT, e.g. --window=1280x720")
		return
	ScreenMode.go_windowed(Vector2i(dims[0].to_int(), dims[1].to_int()))


func _parse_args() -> Dictionary:
	var out := {}
	for arg in OS.get_cmdline_user_args():
		var s := arg.trim_prefix("--")
		var eq := s.find("=")
		if eq >= 0:
			out[s.substr(0, eq)] = s.substr(eq + 1)
		else:
			out[s] = ""
	return out


# --------------------------------------------------------------------------
# Props
# --------------------------------------------------------------------------


func _build_sign() -> void:
	var z := -45.0
	for x in [-15.5, 15.5]:
		_block(Vector3(0.8, 10.0, 0.8), Vector3(x, 5.0, z), Color("3a3640"))
	_block(Vector3(34.0, 4.6, 0.5), Vector3(0.0, 9.0, z), Color("2a2630"), false)
	var label := Label3D.new()
	label.text = "WELCOME TO NUKE CITY"
	label.font_size = 190
	label.pixel_size = 0.012
	label.outline_size = 40
	label.modulate = Color("ffc300")
	label.outline_modulate = Color("120e16")
	label.position = Vector3(0.0, 9.15, z + 0.3)
	add_child(label)
	var strap := Label3D.new()
	strap.text = "LAGOS  ·  DRIVE LIKE YOU GLOW"
	strap.font_size = 64
	strap.pixel_size = 0.012
	strap.outline_size = 16
	strap.modulate = Color("8cff2e")
	strap.outline_modulate = Color("120e16")
	strap.position = Vector3(0.0, 7.45, z + 0.3)
	add_child(strap)


func _build_distance_boards() -> void:
	for i in range(1, 11):
		var z := -8.0 - i * 100.0
		_block(Vector3(0.3, 2.0, 0.3), Vector3(-13.0, 1.0, z), Color("3a3640"))
		_block(Vector3(3.2, 1.6, 0.2), Vector3(-13.0, 2.6, z), Color("f4f1e8"), false)
		var label := Label3D.new()
		label.text = str(i * 100)
		label.font_size = 96
		label.pixel_size = 0.012
		label.modulate = Color("120e16")
		label.outline_size = 0
		label.position = Vector3(-13.0, 2.6, z + 0.12)
		add_child(label)


func _build_slalom() -> void:
	var cone_mesh := CylinderMesh.new()
	cone_mesh.top_radius = 0.03
	cone_mesh.bottom_radius = 0.2
	cone_mesh.height = 0.7
	cone_mesh.radial_segments = 12
	cone_mesh.rings = 1
	var cone_shape := CylinderShape3D.new()
	cone_shape.radius = 0.16
	cone_shape.height = 0.7
	var mat := _mat(CONE_ORANGE)
	for i in 16:
		var cone := RigidBody3D.new()
		cone.mass = 3.0
		cone.collision_layer = PROPS_LAYER
		cone.collision_mask = 1 | 2 | PROPS_LAYER
		cone.position = Vector3(32.0, 0.36, -40.0 - i * 20.0)
		var mesh := MeshInstance3D.new()
		mesh.mesh = cone_mesh
		mesh.material_override = mat
		var shape := CollisionShape3D.new()
		shape.shape = cone_shape
		cone.add_child(mesh)
		cone.add_child(shape)
		add_child(cone)


func _build_jump() -> void:
	var prism := PrismMesh.new()
	prism.size = Vector3(10.0, 1.6, 8.0)
	prism.left_to_right = 1.0   # high edge above +X, which faces away from the spawn once turned
	var ramp := StaticBody3D.new()
	ramp.collision_layer = 1
	ramp.rotation_degrees = Vector3(0.0, 90.0, 0.0)
	ramp.position = Vector3(32.0, 0.8, -420.0)
	var mesh := MeshInstance3D.new()
	mesh.mesh = prism
	mesh.material_override = _mat(Color("e0c36e"))
	var shape := CollisionShape3D.new()
	shape.shape = prism.create_convex_shape()
	ramp.add_child(mesh)
	ramp.add_child(shape)
	add_child(ramp)


func _build_city() -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = 234
	var placed := 0
	var attempts := 0
	while placed < 150 and attempts < 2000:
		attempts += 1
		var angle := rng.randf() * TAU
		var dist := rng.randf_range(280.0, 750.0)
		var pos := Vector3(sin(angle) * dist, 0.0, cos(angle) * dist)
		var size := Vector3(rng.randf_range(16.0, 45.0), rng.randf_range(12.0, 90.0), rng.randf_range(16.0, 45.0))
		# Keep the straight clear.
		if absf(pos.x) < 30.0 + size.x and pos.z < 60.0:
			continue
		pos.y = size.y * 0.5
		_block(size, pos, CITY_COLOURS[rng.randi() % CITY_COLOURS.size()])
		if rng.randf() < 0.25:
			var neon := MeshInstance3D.new()
			var band := BoxMesh.new()
			band.size = Vector3(size.x + 0.4, 1.2, size.z + 0.4)
			neon.mesh = band
			neon.material_override = Look.emissive(NEON[rng.randi() % NEON.size()], 3.0)
			neon.position = pos + Vector3(0.0, size.y * 0.5 - 2.5, 0.0)
			add_child(neon)
		placed += 1


func _block(size: Vector3, pos: Vector3, colour: Color, solid := true) -> Node3D:
	var mesh := MeshInstance3D.new()
	var box := BoxMesh.new()
	box.size = size
	mesh.mesh = box
	mesh.material_override = _mat(colour)
	if not solid:
		mesh.position = pos
		add_child(mesh)
		return mesh
	var body := StaticBody3D.new()
	body.collision_layer = 1
	body.position = pos
	var shape := CollisionShape3D.new()
	var box_shape := BoxShape3D.new()
	box_shape.size = size
	shape.shape = box_shape
	body.add_child(mesh)
	body.add_child(shape)
	add_child(body)
	return body


func _mat(colour: Color) -> StandardMaterial3D:
	if not _materials.has(colour):
		_materials[colour] = Look.material(colour)
	return _materials[colour]
