class_name Autopilot
extends Node
## Drives a Vehicle round a Track: pure-pursuit steering on the racing line
## and a speed plan from its corners. Used by the headless lap test and the
## --demo mode, not as an opponent: it is deliberately tidy rather than fast.

@export var track: Track
@export var car: Vehicle
## Share of the tyres' grip it plans corners on, in g.
@export var corner_g := 0.7
@export var accel := 2.6        ## m/s², what it assumes it can gain on the straights
@export var braking := 4.5      ## m/s²
@export var top_speed := 42.0   ## m/s
@export var wheelbase := 2.45
## Stuck this long (spun into a barrier, say), it resets the car onto the line.
@export var stuck_reset := 2.5

var plan := PackedFloat32Array()
var bend := PackedFloat32Array()   ## curvature it planned each sample on, 1/m
var index := -1
var resets := 0                 ## times it had to put the car back
var reset_at: Array[float] = [] ## where, in metres round the lap
var _stuck := 0.0


func _ready() -> void:
	_plan_speeds.call_deferred()


func _plan_speeds() -> void:
	var n := track.count()
	plan.resize(n)
	var curv := PackedFloat32Array()
	curv.resize(n)
	for i in n:
		var a := track.tangents[track.wrap_index(i - 3)]
		var b := track.tangents[track.wrap_index(i + 3)]
		var turn := absf(Vector2(a.x, a.z).angle_to(Vector2(b.x, b.z)))
		curv[i] = turn / (6.0 * track.step)
	bend.resize(n)
	for i in n:
		var k := 0.0
		for d in range(-4, 5):
			k = maxf(k, curv[track.wrap_index(i + d)])
		bend[i] = k
		plan[i] = minf(top_speed, sqrt(corner_g * 9.81 / maxf(k, 1e-4)))
	for pass_ in 2:
		for i in range(n - 1, -1, -1):      # brake in time for what comes next
			var nxt := plan[track.wrap_index(i + 1)]
			plan[i] = minf(plan[i], sqrt(nxt * nxt + 2.0 * braking * track.step))
		for i in n:                          # and only as fast as it can accelerate
			var prv := plan[track.wrap_index(i - 1)]
			plan[i] = minf(plan[i], sqrt(prv * prv + 2.0 * accel * track.step))


func _physics_process(_delta: float) -> void:
	if track == null or car == null or plan.is_empty():
		return
	car.player_controlled = false
	index = track.nearest(car.global_position, index)
	var speed := car.forward_speed
	# Pure pursuit cuts inside a bend by about look² × curvature / 2: keep that
	# within the room the road leaves beside the car (narrow streets matter).
	var room := maxf(track.widths[index] * 0.5 - 1.3, 0.3)
	var k := bend[track.wrap_index(index + roundi(8.0 / track.step))]
	var look := clampf(minf(6.0 + 0.5 * absf(speed), sqrt(2.0 * room / maxf(k, 1e-4))), 4.0, 30.0)
	var target := track.points[track.wrap_index(index + roundi(look / track.step))]
	var local := car.global_transform.affine_inverse() * target
	var alpha := atan2(local.x, -local.z)
	var wheel := atan(2.0 * wheelbase * sin(alpha) / look)
	var lock := deg_to_rad(lerpf(car.max_steer_deg, car.high_speed_steer_deg,
		clampf(absf(speed) / car.steer_falloff_speed, 0.0, 1.0)))
	car.steer_input = clampf(wheel / lock, -1.0, 1.0)
	var want := plan[track.wrap_index(index + roundi(maxf(speed, 0.0) * 0.6 / track.step))]
	var err := want - speed
	car.throttle_input = clampf(err * 0.45 + 0.15, 0.0, 1.0) if err > -0.5 else 0.0
	car.brake_input = clampf(-err * 0.3, 0.0, 1.0) if err < -1.0 else 0.0
	car.handbrake_input = 0.0
	# lift if the car starts to slide
	var v := car.linear_velocity
	var fwd := -car.global_basis.z
	if v.length() > 5.0:
		var slip := absf(Vector2(fwd.x, fwd.z).angle_to(Vector2(v.x, v.z)))
		if slip > deg_to_rad(5.0):
			car.throttle_input *= clampf(1.0 - (rad_to_deg(slip) - 5.0) / 4.0, 0.0, 1.0)
	_stuck = _stuck + _delta if absf(speed) < 1.0 else 0.0
	if _stuck > stuck_reset:
		_stuck = 0.0
		resets += 1
		reset_at.append(track.distances[index] if index >= 0 else -1.0)
		car.reset()
