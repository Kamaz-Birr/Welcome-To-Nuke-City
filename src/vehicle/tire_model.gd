class_name TireModel
extends Resource
## Simplified Pacejka "magic formula" tire.
##
## Longitudinal force comes from slip ratio, lateral force from slip angle.
## The two are combined by normalising each slip by its own peak and
## evaluating both curves at the combined slip. The effect is the one that
## matters for driving: braking or wheelspin eats into the grip left for
## cornering, the way it does on a real tire.
##
## This resource is the one place the character of the grip lives.

@export var peak_friction := 1.1
## Fraction of friction lost per multiple of nominal load. This is what makes
## weight transfer matter: a heavily loaded tire grips less per newton.
@export var load_sensitivity := 0.08
@export var nominal_load := 3000.0

@export_group("Longitudinal")
@export var long_stiffness := 11.0   ## B
@export var long_shape := 1.6        ## C
@export var long_curvature := 0.0    ## E

@export_group("Lateral")
@export var lat_stiffness := 14.0
@export var lat_shape := 1.4
@export var lat_curvature := 0.0

@export_group("Low speed")
## Below these speeds (m/s) slip is measured against the floor rather than
## the real speed. Instead of dividing by almost zero, the tire becomes a
## strong damper, which is what lets the car sit still.
@export var long_speed_floor := 2.5
@export var lat_speed_floor := 3.0

var _peak_slip_ratio := 0.0
var _peak_slip_angle := 0.0


static func magic(x: float, b: float, c: float, e: float) -> float:
	var bx := b * x
	return sin(c * atan(bx - e * (bx - atan(bx))))


func prepare() -> void:
	_peak_slip_ratio = _find_peak(long_stiffness, long_shape, long_curvature)
	_peak_slip_angle = _find_peak(lat_stiffness, lat_shape, lat_curvature)


func peak_slip_ratio() -> float:
	if _peak_slip_ratio == 0.0:
		prepare()
	return _peak_slip_ratio


func peak_slip_angle() -> float:
	if _peak_slip_angle == 0.0:
		prepare()
	return _peak_slip_angle


func friction_at(fz: float) -> float:
	return peak_friction * clampf(1.0 - load_sensitivity * (fz / nominal_load - 1.0), 0.5, 1.3)


## Slope of longitudinal force against slip ratio at zero slip (N per unit slip).
func long_slope(fz: float) -> float:
	return long_stiffness * long_shape * friction_at(fz) * fz


## Tire force for a slip state, as (longitudinal, lateral) in newtons.
## Positive slip ratio pushes forward; lateral force opposes the slip angle.
func forces(slip_ratio: float, slip_angle: float, fz: float) -> Vector2:
	if fz <= 0.0:
		return Vector2.ZERO
	var kp := peak_slip_ratio()
	var ap := peak_slip_angle()
	var kn := slip_ratio / kp
	var an := slip_angle / ap
	var combined := sqrt(kn * kn + an * an)
	if combined < 1e-6:
		return Vector2.ZERO
	var grip := friction_at(fz) * fz
	var fx := grip * magic(combined * kp, long_stiffness, long_shape, long_curvature) * kn / combined
	var fy := -grip * magic(combined * ap, lat_stiffness, lat_shape, lat_curvature) * an / combined
	return Vector2(fx, fy)


static func _find_peak(b: float, c: float, e: float) -> float:
	var best_x := 0.0
	var best := -INF
	for i in range(1, 401):
		var x := i * 0.0025
		var v := magic(x, b, c, e)
		if v > best:
			best = v
			best_x = x
	return best_x
