class_name ChaseCamera
extends Camera3D
## Follows a Vehicle from behind.
##
## The camera's yaw follows the car's heading, swung partway toward the
## direction of travel when the car slides, so a drift reads as a drift.
## Only the yaw is smoothed; the distance to the car is fixed, so the camera
## never drops back at speed.

@export var distance := 5.8
@export var height := 1.8
@export var look_height := 0.9
@export var yaw_sharpness := 5.0
## 0 = locked to the car's nose, 1 = locked to its direction of travel.
@export var slide_follow := 0.4
@export var base_fov := 66.0
@export var top_speed_fov := 82.0
@export var fov_full_speed := 70.0   ## m/s

var target: Vehicle:
	set(value):
		target = value
		snap()

var _yaw := 0.0
var _snap := true


func _ready() -> void:
	top_level = true
	# Moved in _process from the car's interpolated transform, so it must not
	# be interpolated a second time.
	physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF


## Jump straight to the follow position on the next frame (after a reset).
func snap() -> void:
	_snap = true


func _process(delta: float) -> void:
	if target == null:
		return
	var xf := target.get_global_transform_interpolated()
	var heading := -xf.basis.z
	heading.y = 0.0
	var desired_yaw := atan2(heading.x, heading.z) if heading.length_squared() > 1e-4 else _yaw
	var travel := target.linear_velocity
	travel.y = 0.0
	if travel.length() > 4.0 and travel.dot(heading) > 0.0:
		desired_yaw = lerp_angle(desired_yaw, atan2(travel.x, travel.z), slide_follow)
	if _snap:
		_yaw = desired_yaw
		_snap = false
	else:
		_yaw = lerp_angle(_yaw, desired_yaw, 1.0 - exp(-yaw_sharpness * delta))
	var dir := Vector3(sin(_yaw), 0.0, cos(_yaw))
	global_position = xf.origin - dir * distance + Vector3.UP * height
	look_at(xf.origin + Vector3.UP * look_height, Vector3.UP)
	var speed := target.linear_velocity.length()
	fov = lerpf(base_fov, top_speed_fov, clampf(speed / fov_full_speed, 0.0, 1.0))
