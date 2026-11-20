class_name Vehicle
extends RigidBody3D
## A car: raycast suspension, magic-formula tires, an engine with a slipping
## launch clutch, and an automatic gearbox.
##
## Forward is -Z. The wheels are found by name (Wheel_FL, Wheel_FR, Wheel_RL,
## Wheel_RR) under the "Model" child, and their modelled positions and size
## become the suspension geometry. The Blender file decides where the wheels
## are; the numbers below decide how the car behaves.

signal was_reset

enum Drive { FRONT, REAR, ALL }

const WHEEL_NAMES: Array[String] = ["Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR"]
const RAD_PER_SEC_TO_RPM := 60.0 / TAU
const WORLD_LAYER := 1          ## suspension rays only touch the world
const BUMP_STOP := 250000.0     ## N/m once the suspension runs out of travel

## When false the car ignores the keyboard and pad, and whatever sets the
## *_input fields drives it (tests, replays, AI).
@export var player_controlled := true

@export_group("Chassis")
@export var centre_of_mass := Vector3(0.0, 0.52, -0.12)
## Principal moments in kg·m² about the car's X (pitch), Y (yaw) and Z (roll) axes.
@export var body_inertia := Vector3(1420.0, 1560.0, 350.0)

@export_group("Suspension")
@export var travel_up := 0.10
@export var travel_down := 0.10
@export var spring_front := 32000.0
@export var spring_rear := 28000.0
@export var bump_front := 1900.0
@export var rebound_front := 2900.0
@export var bump_rear := 1600.0
@export var rebound_rear := 2500.0
@export var anti_roll_front := 14000.0
@export var anti_roll_rear := 7000.0

@export_group("Tires")
@export var tire: TireModel
@export var wheel_inertia := 1.1
@export var driven_wheel_inertia := 1.6

@export_group("Steering")
@export var max_steer_deg := 32.0
@export var high_speed_steer_deg := 7.0
@export var steer_falloff_speed := 45.0   ## m/s at which lock is down to high_speed_steer_deg

@export_group("Engine")
@export var drive := Drive.REAR
## (rpm, N·m) points, linearly interpolated.
@export var torque_curve := PackedVector2Array([
	Vector2(800, 95), Vector2(1500, 118), Vector2(2500, 140), Vector2(3500, 156),
	Vector2(4500, 165), Vector2(5500, 160), Vector2(6500, 146), Vector2(7200, 125),
])
@export var idle_rpm := 900.0
@export var redline_rpm := 6800.0
@export var limiter_rpm := 7200.0
## Pulling away, the clutch slips and the engine holds this speed (at full throttle).
@export var launch_rpm := 3200.0
@export var engine_braking := 0.004       ## N·m per rpm with the throttle shut

@export_group("Gearbox")
@export var gear_ratios := PackedFloat32Array([3.45, 2.10, 1.45, 1.10, 0.88])
@export var reverse_ratio := 3.30
## m/s. Reverse (or first, coming out of it) only goes in below this, so the
## clutch can take up a slow roll the wrong way; any faster, the driver has
## to brake first.
@export var direction_change_speed := 2.0
@export var final_drive := 4.06
@export var efficiency := 0.88
@export var shift_time := 0.22
@export var upshift_rpm := 6500.0

@export_group("Brakes")
@export var brake_torque_front := 1600.0
@export var brake_torque_rear := 950.0
@export var handbrake_torque := 2200.0

@export_group("Assists")
@export var abs_enabled := true
@export var traction_control := true
@export var traction_slip := 0.12

@export_group("Aero")
@export var drag := 0.40                  ## ½·ρ·Cd·A, N per (m/s)²
@export var downforce := 0.12             ## N per (m/s)²
@export var rolling_resistance := 0.013

# Controls, 0..1 (steer -1..1, positive is right).
var throttle_input := 0.0
var brake_input := 0.0
var reverse_input := 0.0      ## drives the car backwards; the brake only brakes
var steer_input := 0.0
var handbrake_input := 0.0
## Keyboard and pad shaping for the fields above (only used when player_controlled).
var controls := DriverInput.new()

# Telemetry, read-only from outside.
var wheels: Array[Wheel] = []
var engine_rpm := 0.0
var gear := 1                ## -1 reverse, 1.. forward
var forward_speed := 0.0     ## m/s along the car's heading
var acceleration := Vector3.ZERO   ## smoothed, car space, m/s²
var traction_cut := 0.0      ## how much throttle traction control is taking away
var jolt := 0.0              ## unsmoothed acceleration this tick, m/s² (bumps and crashes)

var _query := PhysicsRayQueryParameters3D.new()
var _wheelbase := 2.45
var _track := 1.56
var _drive_radius := 0.33
var _shift_timer := 0.0
var _last_velocity := Vector3.ZERO
var _reset_requested := false
## Where reset() puts the car, given where it is now. Unset, it stands the car
## back on its wheels where it is, a metre up; a circuit sets it to put the
## car back on the racing line, facing the right way.
var reset_target: Callable


func _ready() -> void:
	if tire == null:
		tire = TireModel.new()
	tire.prepare()
	if physics_material_override == null:
		# Body panels on concrete: a car that touches a wall scrapes along it
		# instead of sticking. The tyres don't use this; they're raycasts.
		var panels := PhysicsMaterial.new()
		panels.friction = 0.25
		panels.bounce = 0.05
		physics_material_override = panels
	center_of_mass_mode = RigidBody3D.CENTER_OF_MASS_MODE_CUSTOM
	center_of_mass = centre_of_mass
	inertia = body_inertia
	can_sleep = false
	continuous_cd = true
	linear_damp_mode = RigidBody3D.DAMP_MODE_REPLACE
	angular_damp_mode = RigidBody3D.DAMP_MODE_REPLACE
	linear_damp = 0.0
	angular_damp = 0.0
	_query.collision_mask = WORLD_LAYER
	_query.exclude = [get_rid()]
	engine_rpm = idle_rpm
	_build_wheels()


func _physics_process(delta: float) -> void:
	if player_controlled:
		_read_player_input(delta)
	_update_steering()
	_update_wheel_visuals(delta)


func _integrate_forces(state: PhysicsDirectBodyState3D) -> void:
	if wheels.size() != 4:
		return
	if _reset_requested:
		_apply_reset(state)
		return
	var dt := state.step
	var xf := state.transform
	var up := xf.basis.y
	var v := state.linear_velocity
	forward_speed = v.dot(-xf.basis.z)
	var accel := xf.basis.inverse() * ((v - _last_velocity) / dt)
	acceleration = acceleration.lerp(accel, 0.1)
	jolt = accel.length()
	_last_velocity = v

	_sense_ground(state, xf, up)
	_apply_suspension(state, xf, up, dt)
	_update_powertrain(dt)
	_apply_tires(state, xf, up, dt)

	state.apply_central_force(-v * v.length() * drag)
	state.apply_central_force(-up * downforce * forward_speed * forward_speed)


## Puts the car back on its wheels where it is, facing the way it was facing.
func reset() -> void:
	_reset_requested = true


func speed_kmh() -> float:
	return linear_velocity.length() * 3.6


func gear_label() -> String:
	if gear < 0:
		return "R"
	if gear == 0:
		return "N"
	return str(gear)


func lateral_g() -> float:
	return acceleration.x / 9.81


func longitudinal_g() -> float:
	return -acceleration.z / 9.81


func any_abs_active() -> bool:
	for w in wheels:
		if w.abs_active:
			return true
	return false


# --------------------------------------------------------------------------
# Setup
# --------------------------------------------------------------------------


func _build_wheels() -> void:
	var model := get_node_or_null(^"Model")
	if model == null:
		push_error("%s: no child named Model holding the wheels" % name)
		return
	for wheel_name in WHEEL_NAMES:
		var node := model.find_child(wheel_name, true, false) as Node3D
		if node == null:
			push_error("%s: model has no %s" % [name, wheel_name])
			wheels.clear()
			return
		var w := Wheel.new()
		w.name = wheel_name
		w.is_front = wheel_name.ends_with("FL") or wheel_name.ends_with("FR")
		w.is_left = wheel_name.ends_with("L")
		w.driven = drive == Drive.ALL or (drive == Drive.FRONT) == w.is_front
		w.visual = node
		w.parent_to_car = _transform_in_car(node.get_parent() as Node3D)
		var rest := _transform_in_car(node)
		w.rest_position = rest.origin
		w.rest_basis = rest.basis
		if node is MeshInstance3D:
			var aabb := (node as MeshInstance3D).get_aabb()
			w.radius = maxf(aabb.size.y, aabb.size.z) * 0.5
		w.spring = spring_front if w.is_front else spring_rear
		w.bump = bump_front if w.is_front else bump_rear
		w.rebound = rebound_front if w.is_front else rebound_rear
		w.travel_up = travel_up
		w.travel_down = travel_down
		w.inertia = driven_wheel_inertia if w.driven else wheel_inertia
		wheels.append(w)

	_wheelbase = absf(wheels[0].rest_position.z - wheels[2].rest_position.z)
	_track = absf(wheels[0].rest_position.x - wheels[1].rest_position.x)
	var radii := 0.0
	var count := 0
	for w in wheels:
		if w.driven:
			radii += w.radius
			count += 1
	_drive_radius = radii / count


func _transform_in_car(node: Node3D) -> Transform3D:
	var xf := Transform3D.IDENTITY
	var n: Node = node
	while n != null and n != self:
		if n is Node3D:
			xf = (n as Node3D).transform * xf
		n = n.get_parent()
	return xf


# --------------------------------------------------------------------------
# Input and steering
# --------------------------------------------------------------------------


func _read_player_input(dt: float) -> void:
	controls.update(dt, Gamepad.using_pad)
	throttle_input = controls.throttle
	brake_input = controls.brake
	reverse_input = controls.reverse
	steer_input = controls.steer
	handbrake_input = controls.handbrake
	if Input.is_action_just_pressed(&"reset_car"):
		reset()


func _update_steering() -> void:
	if wheels.size() != 4:
		return
	var speed := absf(forward_speed)
	var lock := deg_to_rad(lerpf(max_steer_deg, high_speed_steer_deg, clampf(speed / steer_falloff_speed, 0.0, 1.0)))
	var angle := -steer_input * lock   # positive turns left
	var fl := wheels[0]
	var fr := wheels[1]
	if absf(angle) < 1e-4:
		fl.steer = 0.0
		fr.steer = 0.0
		return
	# Ackermann: the inside wheel turns tighter than the outside one, so both
	# roll around the same centre instead of scrubbing.
	var turn_radius := _wheelbase / tan(absf(angle))
	var inner := atan(_wheelbase / (turn_radius - _track * 0.5))
	var outer := atan(_wheelbase / (turn_radius + _track * 0.5))
	if angle > 0.0:
		fl.steer = inner
		fr.steer = outer
	else:
		fl.steer = -outer
		fr.steer = -inner


# --------------------------------------------------------------------------
# Suspension
# --------------------------------------------------------------------------


func _sense_ground(state: PhysicsDirectBodyState3D, xf: Transform3D, up: Vector3) -> void:
	var space := state.get_space_state()
	for w in wheels:
		var mount := xf * (w.rest_position + Vector3.UP * w.travel_up)
		_query.from = mount
		_query.to = mount - up * w.reach()
		var hit := space.intersect_ray(_query)
		var was_grounded := w.grounded
		w.last_compression = w.compression if was_grounded else -1.0
		w.grounded = not hit.is_empty()
		if w.grounded:
			w.compression = w.reach() - mount.distance_to(hit.position)
			w.contact_point = hit.position
			w.contact_normal = hit.normal
		else:
			w.compression = 0.0


func _apply_suspension(state: PhysicsDirectBodyState3D, xf: Transform3D, up: Vector3, dt: float) -> void:
	for pair in [[0, 1], [2, 3]]:
		var left := wheels[pair[0]]
		var right := wheels[pair[1]]
		var bar := anti_roll_front if left.is_front else anti_roll_rear
		var roll := (left.compression - right.compression) * bar
		_suspend(state, xf, up, dt, left, roll)
		_suspend(state, xf, up, dt, right, -roll)


func _suspend(state: PhysicsDirectBodyState3D, xf: Transform3D, up: Vector3, dt: float, w: Wheel, anti_roll: float) -> void:
	if not w.grounded:
		w.normal_load = 0.0
		return
	var offset := w.contact_point - xf.origin
	# Compression rate from the change since last step, which sees bumps in
	# the road as well as body motion. On the step a wheel lands there is no
	# history, so fall back to the body's own velocity.
	var rate: float
	if w.last_compression >= 0.0:
		rate = (w.compression - w.last_compression) / dt
	else:
		rate = -state.get_velocity_at_local_position(offset).dot(up)
	rate = clampf(rate, -5.0, 5.0)
	var damping := (w.bump if rate > 0.0 else w.rebound) * rate
	var force := w.spring * w.compression + damping + anti_roll
	var over := w.compression - w.max_compression()
	if over > 0.0:
		force += BUMP_STOP * over
	force = maxf(force, 0.0)
	w.normal_load = force
	# The ground can only push back along its own normal; the suspension
	# links carry the rest. Pushing along the car's up axis instead would
	# tip a little of the car's weight into a forward shove whenever it sits
	# nose-down, and the car would creep away on a flat floor.
	var push_dir := w.contact_normal if w.contact_normal.dot(up) > 0.5 else up
	state.apply_force(push_dir * force, offset)


# --------------------------------------------------------------------------
# Engine, clutch and gearbox
# --------------------------------------------------------------------------


func _update_powertrain(dt: float) -> void:
	_update_direction()
	# Throttle drives forwards, reverse drives backwards, and the brake brakes
	# whichever way the car is going.
	var drive_cmd := reverse_input if gear < 0 else throttle_input
	var brake_cmd := brake_input
	_update_gear(dt, drive_cmd)
	drive_cmd *= 1.0 - _traction_control(dt)

	var ratio := _total_ratio()
	var engine_torque := 0.0
	var wheel_rpm := _driven_omega() * ratio * RAD_PER_SEC_TO_RPM
	if _shift_timer > 0.0:
		# Clutch open mid-shift: no drive, revs fall toward the new gear.
		engine_rpm = move_toward(engine_rpm, maxf(wheel_rpm, idle_rpm), dt * 20000.0)
	else:
		var slip_target := lerpf(idle_rpm + 300.0, launch_rpm, drive_cmd)
		if drive_cmd > 0.01 and wheel_rpm < slip_target:
			# Pulling away: the clutch slips, the engine holds launch revs and
			# its torque goes straight through to the wheels.
			engine_rpm = move_toward(engine_rpm, slip_target, dt * 12000.0)
			engine_torque = _torque_at(engine_rpm) * drive_cmd
		elif wheel_rpm < idle_rpm:
			# Rolling slower than idle with the throttle shut: clutch open, so
			# the car neither creeps away on its own nor stalls.
			engine_rpm = move_toward(engine_rpm, idle_rpm, dt * 6000.0)
		else:
			# Clutch locked: the engine turns with the wheels. Wheelspin
			# drives the revs up into the limiter, as it would for real.
			engine_rpm = wheel_rpm
			var open := drive_cmd if engine_rpm < limiter_rpm else 0.0
			engine_torque = _torque_at(engine_rpm) * open - engine_braking * engine_rpm * (1.0 - open)

	var driven_count := 0
	for w in wheels:
		if w.driven:
			driven_count += 1
	var per_wheel := engine_torque * ratio * efficiency / driven_count
	for w in wheels:
		w.drive_torque = per_wheel if w.driven else 0.0
		w.brake_torque = brake_cmd * (brake_torque_front if w.is_front else brake_torque_rear)
		w.handbrake_torque = 0.0 if w.is_front else handbrake_input * handbrake_torque
		w.abs_enabled = abs_enabled


## Reverse puts the box in R and the throttle puts it back in first, each
## only once the car is slower than direction_change_speed the other way.
func _update_direction() -> void:
	if gear > 0 and reverse_input > 0.5 and throttle_input < 0.1 and forward_speed < direction_change_speed:
		gear = -1
		_shift_timer = 0.0
	elif gear < 0 and throttle_input > 0.5 and reverse_input < 0.1 and forward_speed > -direction_change_speed:
		gear = 1
		_shift_timer = 0.0


func _update_gear(dt: float, drive_cmd: float) -> void:
	_shift_timer = maxf(_shift_timer - dt, 0.0)
	if gear < 1 or _shift_timer > 0.0:
		return
	if absf(forward_speed) < 2.0 and gear > 1:
		gear = 1
		return
	# Shift points use the revs implied by road speed rather than wheel speed,
	# so a burst of wheelspin never triggers a false upshift.
	var rpm := _road_rpm(gear)
	if gear < gear_ratios.size() and rpm > upshift_rpm:
		gear += 1
		_shift_timer = shift_time
	elif gear > 1:
		var downshift_at := lerpf(2200.0, 3800.0, drive_cmd)
		if rpm < downshift_at and _road_rpm(gear - 1) < upshift_rpm - 500.0:
			gear -= 1
			_shift_timer = shift_time * 0.6


func _traction_control(dt: float) -> float:
	var target := 0.0
	if traction_control:
		var direction := -1.0 if gear < 0 else 1.0
		for w in wheels:
			if not (w.driven and w.grounded):
				continue
			var slip := w.slip_ratio * direction
			if slip > traction_slip:
				target = maxf(target, clampf((slip - traction_slip) / 0.10, 0.0, 0.9))
	# Cut quickly, give it back gently.
	var rate := 12.0 if target > traction_cut else 3.0
	traction_cut = move_toward(traction_cut, target, dt * rate)
	return traction_cut


func _total_ratio() -> float:
	if gear < 0:
		return -reverse_ratio * final_drive
	if gear == 0:
		return 0.0
	return gear_ratios[gear - 1] * final_drive


func _road_rpm(g: int) -> float:
	return absf(forward_speed) / _drive_radius * gear_ratios[g - 1] * final_drive * RAD_PER_SEC_TO_RPM


func _driven_omega() -> float:
	var total := 0.0
	var count := 0
	for w in wheels:
		if w.driven:
			total += w.omega
			count += 1
	return total / count


func _torque_at(rpm: float) -> float:
	var pts := torque_curve
	if rpm <= pts[0].x:
		return pts[0].y
	for i in range(1, pts.size()):
		if rpm <= pts[i].x:
			return lerpf(pts[i - 1].y, pts[i].y, (rpm - pts[i - 1].x) / (pts[i].x - pts[i - 1].x))
	return pts[pts.size() - 1].y


# --------------------------------------------------------------------------
# Tires
# --------------------------------------------------------------------------


func _apply_tires(state: PhysicsDirectBodyState3D, xf: Transform3D, up: Vector3, dt: float) -> void:
	var forward := -xf.basis.z
	for w in wheels:
		if not w.grounded:
			w.step_tire(tire, 0.0, 0.0, dt)
			continue
		var heading := forward.rotated(up, w.steer) if w.steer != 0.0 else forward
		var n := w.contact_normal
		var long_dir := (heading - n * heading.dot(n)).normalized()
		var lat_dir := long_dir.cross(n)
		var offset := w.contact_point - xf.origin
		var vel := state.get_velocity_at_local_position(offset)
		var v_long := vel.dot(long_dir)
		w.step_tire(tire, v_long, vel.dot(lat_dir), dt)
		var resist := -rolling_resistance * w.normal_load * clampf(v_long, -1.0, 1.0)
		state.apply_force(long_dir * (w.force_long + resist) + lat_dir * w.force_lat, offset)


# --------------------------------------------------------------------------
# Visuals and reset
# --------------------------------------------------------------------------


func _update_wheel_visuals(dt: float) -> void:
	for w in wheels:
		w.spin_angle = wrapf(w.spin_angle + w.omega * dt, -TAU, TAU)
		var droop := w.compression - w.travel_down if w.grounded else -w.travel_down
		var centre := w.rest_position + Vector3.UP * droop
		# Spin about the axle first, then steer, then the model's own orientation.
		var facing := Basis(Vector3.UP, w.steer) * Basis(Vector3.RIGHT, -w.spin_angle) * w.rest_basis
		w.visual.transform = w.parent_to_car.affine_inverse() * Transform3D(facing, centre)


func _apply_reset(state: PhysicsDirectBodyState3D) -> void:
	_reset_requested = false
	if reset_target.is_valid():
		state.transform = reset_target.call(state.transform)
	else:
		var heading := -state.transform.basis.z
		heading.y = 0.0
		if heading.length_squared() < 0.01:
			heading = Vector3.FORWARD
		var facing := Basis.looking_at(heading.normalized(), Vector3.UP)
		state.transform = Transform3D(facing, state.transform.origin + Vector3.UP)
	state.linear_velocity = Vector3.ZERO
	state.angular_velocity = Vector3.ZERO
	_last_velocity = Vector3.ZERO
	jolt = 0.0
	for w in wheels:
		w.omega = 0.0
		w.grounded = false
	gear = 1
	_finish_reset.call_deferred()


func _finish_reset() -> void:
	reset_physics_interpolation()
	was_reset.emit()
