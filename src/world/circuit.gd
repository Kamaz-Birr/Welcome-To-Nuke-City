extends Node3D
## A circuit: the track, the car on the grid, the chase camera and the HUD.
##
## Command-line options, after a bare "--":
##   --demo             the autopilot drives
##   --at=<metres>      start that far round the lap instead of on the grid
##   --shot=<file.png>  save a screenshot and quit
##   --shot-frame=<n>   frame to capture (default 240)
##   --window=<WxH>     start in a window of that size instead of fullscreen
##   --aerial=<metres>  a fixed camera that high over the circuit, looking down
##   --cam=x,y,z,tx,ty,tz  a fixed camera at x,y,z looking at tx,ty,tz

const GRID_BACK := 6.0     ## pole position: the car's centre this far behind the line
const FALL_LIMIT := -30.0  ## a car this far below the ground has left the world: reset it

@onready var track: Track = $Track
@onready var car: Vehicle = $NukeHatch
@onready var camera: ChaseCamera = $ChaseCamera
@onready var gauges: Gauges = $HUD/Gauges
@onready var race_hud: RaceHud = $HUD/RaceHud
@onready var minimap: Minimap = $HUD/Minimap
@onready var rumble: PadRumble = $PadRumble
@onready var timer: LapTimer = $LapTimer

var _args := {}
var _frame := 0


func _ready() -> void:
	_args = _parse_args()
	if _args.has("window"):
		var dims := String(_args["window"]).split("x")
		if dims.size() == 2:
			ScreenMode.go_windowed(Vector2i(dims[0].to_int(), dims[1].to_int()))
	if _args.has("at"):
		place_car(float(_args["at"]), 0.0)
	else:
		var i := track.wrap_index(roundi(-GRID_BACK / track.step))
		place_car(-GRID_BACK, track.widths[i] * 0.5 * 0.45)
	camera.target = car
	car.was_reset.connect(camera.snap)
	car.reset_target = _back_on_track
	car.was_reset.connect(timer.find_car)
	gauges.vehicle = car
	rumble.vehicle = car
	timer.track = track
	timer.car = car
	race_hud.timer = timer
	race_hud.track = track
	minimap.track = track
	minimap.car = car
	minimap.timer = timer
	timer.lap_completed.connect(race_hud.on_lap)
	timer.sector_completed.connect(race_hud.on_sector)
	if _args.has("aerial"):
		var centre := Vector3.ZERO
		for p in track.points:
			centre += p
		centre /= track.points.size()
		var h := float(_args["aerial"])
		camera.target = null
		($WorldEnvironment as WorldEnvironment).environment.fog_enabled = false   # haze would hide it all from up here
		camera.global_position = centre + Vector3(0.0, h, h * 0.75)
		camera.look_at(centre, Vector3.UP)
	if _args.has("cam"):
		var c := String(_args["cam"]).split_floats(",")
		if c.size() == 6:
			camera.target = null
			camera.global_position = Vector3(c[0], c[1], c[2])
			camera.look_at(Vector3(c[3], c[4], c[5]), Vector3.UP)
	if _args.has("demo"):
		var pilot := Autopilot.new()
		pilot.track = track
		pilot.car = car
		add_child(pilot)


## Puts the car on the racing line, s metres round the lap, facing forward.
func place_car(s: float, lateral: float) -> void:
	var xf := track.transform_at(s, lateral)
	xf.origin.y += 0.05
	car.global_transform = xf
	car.linear_velocity = Vector3.ZERO
	car.angular_velocity = Vector3.ZERO
	car.reset_physics_interpolation()
	camera.snap()


## Reset puts the car back on the racing line where it is, facing round the
## lap, keeping its place across the road but clear of the barriers.
func _back_on_track(current: Transform3D) -> Transform3D:
	var i := track.nearest(current.origin)
	var room := maxf(track.widths[i] * 0.5 - 1.6, 0.0)
	var lateral := clampf(track.lateral_offset(current.origin, i), -room, room)
	var xf := track.transform_at(track.distances[i], lateral)
	xf.origin.y += 0.6
	return xf


## The ground reaches kilometres past the map, but a car that still finds a
## way out of the world (off the far edge, or through the floor) is put
## back on the track rather than left to fall.
func _physics_process(_delta: float) -> void:
	if car.global_position.y < FALL_LIMIT:
		car.reset()


func _process(_delta: float) -> void:
	_frame += 1
	if _args.has("shot") and _frame == int(_args.get("shot-frame", "240")):
		await RenderingServer.frame_post_draw
		var path: String = _args["shot"]
		get_viewport().get_texture().get_image().save_png(path)
		print("screenshot: ", path)
		get_tree().quit()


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
