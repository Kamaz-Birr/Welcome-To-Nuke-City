class_name Gauges
extends Control
## Tachometer, speed and gear in the bottom-right corner, and a telemetry
## readout of what each tire is doing (toggle with F1 / Back).

const MAX_RPM := 8000.0
const ACCENT := Color(1.0, 0.76, 0.0)
const PANEL := Color(0.06, 0.05, 0.09, 0.82)

var vehicle: Vehicle
var show_telemetry := false

var _mono: SystemFont


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_mono = SystemFont.new()
	_mono.font_names = PackedStringArray(["Consolas", "Cascadia Mono", "monospace"])


func _process(_delta: float) -> void:
	if Input.is_action_just_pressed(&"toggle_telemetry"):
		show_telemetry = not show_telemetry
	queue_redraw()


func _draw() -> void:
	if vehicle == null:
		return
	_draw_tach(Vector2(size.x - 180.0, size.y - 165.0), 120.0)
	if show_telemetry:
		_draw_telemetry(Vector2(20.0, 20.0))
	else:
		var font := get_theme_default_font()
		var hint := "W/S throttle · brake    A/D steer    Space handbrake    R reset    F1 telemetry"
		var hint_size := font.get_string_size(hint, HORIZONTAL_ALIGNMENT_LEFT, -1, 15)
		draw_rect(Rect2(Vector2(12.0, size.y - 40.0), hint_size + Vector2(18.0, 12.0)), PANEL)
		draw_string(font, Vector2(21.0, size.y - 22.0), hint, HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color(1, 1, 1, 0.85))


func _draw_tach(c: Vector2, r: float) -> void:
	var font := get_theme_default_font()
	var start := deg_to_rad(140.0)
	var sweep := deg_to_rad(260.0)
	draw_circle(c, r + 20.0, PANEL)
	draw_arc(c, r, start, start + sweep, 64, Color(1, 1, 1, 0.16), 12.0, true)
	var red := start + sweep * vehicle.redline_rpm / MAX_RPM
	draw_arc(c, r, red, start + sweep, 16, Color(1.0, 0.25, 0.2, 0.95), 12.0, true)
	var rpm_fill := start + sweep * clampf(vehicle.engine_rpm / MAX_RPM, 0.0, 1.0)
	draw_arc(c, r, start, rpm_fill, 48, Color(ACCENT, 0.55), 12.0, true)
	for i in 9:
		var a := start + sweep * i / 8.0
		var d := Vector2(cos(a), sin(a))
		draw_line(c + d * (r - 20.0), c + d * (r - 6.0), Color.WHITE, 3.0, true)
		draw_string(font, c + d * (r - 38.0) + Vector2(-5.0, 7.0), str(i),
			HORIZONTAL_ALIGNMENT_LEFT, -1, 18, Color(1, 1, 1, 0.85))
	var needle := Vector2(cos(rpm_fill), sin(rpm_fill))
	draw_line(c - needle * 14.0, c + needle * (r - 12.0), ACCENT, 5.0, true)
	draw_circle(c, 9.0, ACCENT)

	var speed := "%d" % roundi(vehicle.speed_kmh())
	_outlined(font, c + Vector2(-80.0, 66.0), speed, 160.0, 48, Color.WHITE)
	draw_string(font, c + Vector2(-80.0, 88.0), "km/h", HORIZONTAL_ALIGNMENT_CENTER, 160.0, 15, Color(1, 1, 1, 0.65))

	var gc := c + Vector2(-r - 78.0, 18.0)
	draw_circle(gc + Vector2(28.0, -14.0), 34.0, PANEL)
	_outlined(font, gc, vehicle.gear_label(), 56.0, 44, ACCENT)
	if vehicle.traction_cut > 0.05:
		draw_string(font, gc + Vector2(-6.0, 44.0), "TCS", HORIZONTAL_ALIGNMENT_CENTER, 68.0, 15, ACCENT)
	elif vehicle.any_abs_active():
		draw_string(font, gc + Vector2(-6.0, 44.0), "ABS", HORIZONTAL_ALIGNMENT_CENTER, 68.0, 15, ACCENT)


func _outlined(font: Font, pos: Vector2, text: String, width: float, font_size: int, color: Color) -> void:
	draw_string_outline(font, pos, text, HORIZONTAL_ALIGNMENT_CENTER, width, font_size, 8, Color(0, 0, 0, 0.85))
	draw_string(font, pos, text, HORIZONTAL_ALIGNMENT_CENTER, width, font_size, color)


func _draw_telemetry(origin: Vector2) -> void:
	var v := vehicle
	var lines: Array[String] = [
		"speed %6.1f km/h   gear %s   rpm %5d" % [v.speed_kmh(), v.gear_label(), roundi(v.engine_rpm)],
		"throttle %.2f  brake %.2f  steer %+.2f  hand %.2f" % [v.throttle_input, v.brake_input, v.steer_input, v.handbrake_input],
		"lateral %+.2f g   longitudinal %+.2f g   TCS cut %3d%%" % [v.lateral_g(), v.longitudinal_g(), roundi(v.traction_cut * 100.0)],
		"",
		"wheel   load N   slip ratio  slip angle  omega",
	]
	for w in v.wheels:
		lines.append("%-5s  %6d   %+9.3f   %+8.1f°  %6.1f %s" % [
			w.name.trim_prefix("Wheel_"), roundi(w.normal_load), w.slip_ratio,
			rad_to_deg(w.slip_angle), w.omega, "" if w.grounded else "AIR"])
	var line_height := 20.0
	draw_rect(Rect2(origin, Vector2(560.0, line_height * lines.size() + 16.0)), PANEL)
	for i in lines.size():
		draw_string(_mono, origin + Vector2(12.0, 22.0 + i * line_height), lines[i],
			HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color(1, 1, 1, 0.92))
