class_name Wheel
extends RefCounted
## One raycast wheel: its suspension geometry, spin, and tire slip.
##
## Owned and stepped by Vehicle. Positions with "rest" in the name are in the
## vehicle's local space; contact data is in world space.

var name := ""
var is_front := false
var is_left := false
var driven := false

# Geometry, read from the model.
var radius := 0.33
var rest_position := Vector3.ZERO   ## wheel centre at modelled ride height
var rest_basis := Basis.IDENTITY
var visual: Node3D
var parent_to_car := Transform3D.IDENTITY

# Suspension.
var spring := 30000.0
var bump := 1800.0
var rebound := 2800.0
var travel_up := 0.10
var travel_down := 0.10

var inertia := 1.1   ## kg·m², including whatever drivetrain spins with it

# Inputs, set by the vehicle every step.
var steer := 0.0            ## radians, positive turns toward the car's left
var drive_torque := 0.0     ## N·m
var brake_torque := 0.0     ## N·m from the foot brake (ABS may modulate it)
var handbrake_torque := 0.0 ## N·m, never modulated
var abs_enabled := false

# State.
var omega := 0.0            ## rad/s, positive rolls forward
var spin_angle := 0.0
var grounded := false
var compression := 0.0      ## metres, 0 = fully extended
var last_compression := 0.0
var contact_point := Vector3.ZERO
var contact_normal := Vector3.UP
var normal_load := 0.0      ## N
var slip_ratio := 0.0
var slip_angle := 0.0
var abs_active := false
var force_long := 0.0       ## N, along the wheel's heading
var force_lat := 0.0        ## N, to the wheel's right


func reach() -> float:
	return travel_up + travel_down + radius


func max_compression() -> float:
	return travel_up + travel_down


## Advance the wheel's spin over dt and work out the tire forces.
## v_long and v_lat are the contact patch velocity along the wheel's heading
## and to its right.
func step_tire(tire: TireModel, v_long: float, v_lat: float, dt: float) -> void:
	slip_angle = atan2(v_lat, maxf(absf(v_long), tire.lat_speed_floor))
	if not grounded or normal_load <= 0.0:
		force_long = 0.0
		force_lat = 0.0
		slip_ratio = 0.0
		abs_active = false
		_spin_in_air(dt)
		return

	var denom := maxf(absf(v_long), tire.long_speed_floor)
	# Wheel spin is stiff: a tiny change in omega makes a big change in tire
	# force, and a light wheel reacts fast. Substep so explicit integration
	# stays stable even at walking pace, where it is stiffest.
	var stiffness := radius * radius * tire.long_slope(normal_load) / (inertia * denom)
	var steps := clampi(ceili(stiffness * dt / 0.5), 1, 48)
	var h := dt / steps
	var sum := Vector2.ZERO
	abs_active = false
	for i in steps:
		slip_ratio = (omega * radius - v_long) / denom
		var f := tire.forces(slip_ratio, slip_angle, normal_load)
		var foot := brake_torque
		if abs_enabled and absf(v_long) > 3.0 and slip_ratio < -0.10:
			foot *= clampf(1.0 - (-slip_ratio - 0.10) / 0.06, 0.0, 1.0)
			abs_active = true
		omega = _apply_brake(omega + h / inertia * (drive_torque - f.x * radius), h, foot + handbrake_torque)
		sum += f
	force_long = sum.x / steps
	force_lat = sum.y / steps


func _spin_in_air(dt: float) -> void:
	var w := omega + dt / inertia * drive_torque
	omega = clampf(_apply_brake(w, dt, brake_torque + handbrake_torque + 2.0), -400.0, 400.0)


## Brake torque only ever slows the wheel; if it would reverse it, the wheel locks.
func _apply_brake(w: float, h: float, torque: float) -> float:
	var dw := h / inertia * torque
	if absf(w) <= dw:
		return 0.0
	return w - signf(w) * dw
