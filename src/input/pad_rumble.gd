class_name PadRumble
extends Node
## Drives the pad's two rumble motors from what the car is doing.
##
## An Xbox 360 pad has a heavy, low-frequency motor in the left grip
## ("strong") and a light, buzzy one in the right ("weak"). The heavy one
## carries locked wheels and impacts; the light one carries wheelspin,
## sliding past the limit of grip, ABS working and the rev limiter.
## Only the player's car should have one of these.

@export var vehicle: Vehicle
## 0..1 scale on everything; Gamepad.rumble_enabled turns it off outright.
@export_range(0.0, 1.0) var strength := 1.0

@export_group("Thresholds")
## Driven wheel slip ratio where wheelspin starts to buzz, and where it's flat out.
@export var spin_slip := Vector2(0.12, 0.6)
## Braked wheel slip ratio (as a positive number) for a lock-up.
@export var lock_slip := Vector2(0.15, 0.8)
## Slip angle in degrees where the tires are past their peak and sliding.
@export var slide_angle_deg := Vector2(8.0, 22.0)
## Acceleration in g that counts as a knock, and as a big hit. Hard driving
## peaks around 1.3 g and free fall is 1 g, so anything above ~2.5 g is the
## car hitting something or landing.
@export var impact_g := Vector2(2.5, 8.0)
## How fast an impact's thump dies away, per second.
@export var impact_decay := 5.0

var _impact := 0.0


func _physics_process(dt: float) -> void:
	if vehicle == null or not vehicle.player_controlled:
		Gamepad.rumble(0.0, 0.0)
		return
	var v := vehicle
	var moving := clampf(absf(v.forward_speed) / 6.0, 0.0, 1.0)
	var spin := 0.0
	var lock := 0.0
	var slide := 0.0
	for w in v.wheels:
		if not w.grounded:
			continue
		if w.slip_ratio > 0.0:
			if w.driven:
				spin = maxf(spin, _ramp(w.slip_ratio, spin_slip))
		else:
			lock = maxf(lock, _ramp(-w.slip_ratio, lock_slip))
		slide = maxf(slide, _ramp(rad_to_deg(absf(w.slip_angle)), slide_angle_deg))
	lock *= moving
	slide *= moving

	var abs_buzz := 0.0
	if v.any_abs_active():
		# A 14 Hz flutter, about what you feel through a pedal.
		abs_buzz = 0.5 + 0.5 * sin(Time.get_ticks_msec() * 0.001 * TAU * 14.0)
	var pedal := v.reverse_input if v.gear < 0 else v.throttle_input
	var limiter := 1.0 if v.engine_rpm >= v.limiter_rpm - 60.0 and pedal > 0.5 else 0.0

	_impact = maxf(_impact - impact_decay * dt, _ramp(v.jolt / 9.81, impact_g))

	var weak := maxf(maxf(spin * 0.55, slide * 0.35), maxf(abs_buzz * 0.45, limiter * 0.25))
	var strong := maxf(lock * 0.6, _impact)
	Gamepad.rumble(weak * strength, strong * strength)


func _ramp(value: float, range_: Vector2) -> float:
	return clampf(inverse_lerp(range_.x, range_.y, value), 0.0, 1.0)
