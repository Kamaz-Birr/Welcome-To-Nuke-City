class_name DriverInput
extends RefCounted
## Turns the input actions into pedal and steering positions for a Vehicle.
##
## Keys are on or off, so they're ramped in, to feel like a foot and a wheel
## rather than a switch. A pad's stick and triggers are already analog, so
## they're passed through almost directly: the stick gets a curve for finer
## control near the centre, and a rate limit stands in for the time it takes
## to turn a real steering wheel.
##
## Deadzones are set per action in the input map. Godot rescales past them,
## so a stick just outside the deadzone reads just above 0, not a jump.

## Stick to steering curve. 1 is linear; higher gives finer control around
## the centre and still reaches full lock at the edge of the stick's travel.
var steer_exponent := 1.5
## Analog steering, full lock per second: lock to lock takes 2 / this.
var pad_steer_rate := 8.0
## Analog pedals, full travel per second.
var pad_pedal_rate := 20.0
var key_steer_on_rate := 3.5
var key_steer_off_rate := 6.0
var key_throttle_rate := 6.0
var key_brake_rate := 8.0

var throttle := 0.0
var brake := 0.0
var reverse := 0.0    ## backs the car up; the brake only ever brakes
var steer := 0.0      ## -1..1, positive is right
var handbrake := 0.0


## analog: the player is on a pad (see the Gamepad autoload), so the values
## are already stick and trigger positions.
func update(dt: float, analog: bool) -> void:
	var want_throttle := Input.get_action_strength(&"throttle")
	var want_brake := Input.get_action_strength(&"brake")
	var want_reverse := Input.get_action_strength(&"reverse")
	var want_steer := Input.get_axis(&"steer_left", &"steer_right")
	if analog:
		want_steer = signf(want_steer) * pow(absf(want_steer), steer_exponent)
		steer = move_toward(steer, want_steer, dt * pad_steer_rate)
		throttle = move_toward(throttle, want_throttle, dt * pad_pedal_rate)
		brake = move_toward(brake, want_brake, dt * pad_pedal_rate)
		reverse = move_toward(reverse, want_reverse, dt * pad_pedal_rate)
	else:
		# Wind the lock on gently and let it come back faster.
		var rate := key_steer_on_rate if absf(want_steer) > absf(steer) else key_steer_off_rate
		steer = move_toward(steer, want_steer, dt * rate)
		throttle = move_toward(throttle, want_throttle, dt * key_throttle_rate)
		brake = move_toward(brake, want_brake, dt * key_brake_rate)
		reverse = move_toward(reverse, want_reverse, dt * key_throttle_rate)
	handbrake = Input.get_action_strength(&"handbrake")
