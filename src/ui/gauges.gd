class_name Gauges
extends Control
## Tachometer, speed and gear in the bottom-right corner, and a telemetry
## readout of what each tire is doing (toggle with F1 / Back).
##
## The controls hint along the bottom follows whatever was touched last:
## keyboard keys, or Xbox pad buttons in their own colours.

const MAX_RPM := 8000.0
const ACCENT := Color(1.0, 0.76, 0.0)
const PANEL := Color(0.06, 0.05, 0.09, 0.82)
const TOAST_SECONDS := 3.0
const TACH_RADIUS := 120.0     ## the dial's arc; its dark disc reaches 20 px further

## [glyph, what it does]. One-letter glyphs are drawn as coloured face buttons.
const KEY_HINT: Array = [
	["W/S", "throttle · brake"], ["Q", "reverse"], ["A/D", "steer"], ["Space", "handbrake"],
	["R", "reset"], ["C", "look back"], ["F1", "telemetry"],
]
const PAD_HINT: Array = [
	["RT", "throttle"], ["LT", "brake"], ["LB", "reverse"], ["LS", "steer"], ["B", "handbrake"],
	["Y", "reset"], ["RS", "look · click to look back"], ["Back", "telemetry"],
]
## The colours printed on an Xbox 360 pad's face buttons.
const FACE_BUTTONS := {
	"A": Color("5dbb3a"), "B": Color("e2372b"), "X": Color("2c7fd6"), "Y": Color("f5b800"),
}

var vehicle: Vehicle
var show_telemetry := false

var _mono: SystemFont
var _toast := ""
var _toast_left := 0.0


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_mono = SystemFont.new()
	_mono.font_names = PackedStringArray(["Consolas", "Cascadia Mono", "monospace"])
	Gamepad.message.connect(_on_gamepad_message)


func _process(delta: float) -> void:
	if Input.is_action_just_pressed(&"toggle_telemetry"):
		show_telemetry = not show_telemetry
	_toast_left = maxf(_toast_left - delta, 0.0)
	queue_redraw()


func _on_gamepad_message(text: String) -> void:
	_toast = text
	_toast_left = TOAST_SECONDS


func _draw() -> void:
	if vehicle == null:
		return
	_draw_tach(_tach_centre(), TACH_RADIUS)
	if show_telemetry:
		_draw_telemetry(Vector2(20.0, 20.0))
	else:
		var keys := KEY_HINT + [["Alt+Enter", "window" if ScreenMode.is_fullscreen() else "fullscreen"]]
		_draw_hint(PAD_HINT if Gamepad.using_pad else keys)
	if _toast_left > 0.0:
		_draw_toast()


func _tach_centre() -> Vector2:
	return Vector2(size.x - 180.0, size.y - 165.0)


## The hint bar along the bottom. It closes up the gaps between items rather
## than run into the tachometer's disc.
func _draw_hint(items: Array) -> void:
	const FONT_SIZE := 15
	const GAP := 22.0
	const MIN_GAP := 10.0
	const TOP := 42.0              # the bar's top, up from the bottom edge
	var font := get_theme_default_font()
	var white := Color(1, 1, 1, 0.85)
	var widths: Array[float] = []
	var content := 0.0
	for item: Array in items:
		var w := _glyph_width(font, item[0]) + 6.0 + font.get_string_size(item[1], HORIZONTAL_ALIGNMENT_LEFT, -1, FONT_SIZE).x
		widths.append(w)
		content += w
	# Where the disc's edge crosses the bar's top, less a margin.
	var disc := TACH_RADIUS + 20.0
	var dy := _tach_centre().y - (size.y - TOP)
	var room := _tach_centre().x - sqrt(maxf(disc * disc - dy * dy, 0.0)) - 10.0
	var gap := clampf((room - 32.0 - content) / maxf(items.size() - 1, 1.0), MIN_GAP, GAP)
	var total := content + gap * (items.size() - 1)
	var baseline := size.y - 22.0
	draw_rect(Rect2(Vector2(12.0, size.y - TOP), Vector2(total + 20.0, 32.0)), PANEL)
	var x := 22.0
	for i in items.size():
		var glyph_w := _draw_glyph(font, items[i][0], Vector2(x, baseline))
		draw_string(font, Vector2(x + glyph_w + 6.0, baseline), items[i][1], HORIZONTAL_ALIGNMENT_LEFT, -1, FONT_SIZE, white)
		x += widths[i] + gap


func _glyph_width(font: Font, glyph: String) -> float:
	if FACE_BUTTONS.has(glyph):
		return 20.0
	return font.get_string_size(glyph, HORIZONTAL_ALIGNMENT_LEFT, -1, 13).x + 12.0


## Draws a key cap or pad button at the baseline and returns its width.
func _draw_glyph(font: Font, glyph: String, baseline: Vector2) -> float:
	var w := _glyph_width(font, glyph)
	if FACE_BUTTONS.has(glyph):
		var c := baseline + Vector2(10.0, -5.0)
		draw_circle(c, 10.0, FACE_BUTTONS[glyph])
		draw_string(font, c + Vector2(-10.0, 5.0), glyph, HORIZONTAL_ALIGNMENT_CENTER, 20.0, 14, Color(0.05, 0.05, 0.05))
	else:
		var r := Rect2(baseline + Vector2(0.0, -16.0), Vector2(w, 21.0))
		draw_rect(r, Color(1, 1, 1, 0.14))
		draw_rect(r, Color(1, 1, 1, 0.45), false, 1.0)
		draw_string(font, baseline + Vector2(0.0, -1.0), glyph, HORIZONTAL_ALIGNMENT_CENTER, w, 13, Color.WHITE)
	return w


func _draw_toast() -> void:
	var font := get_theme_default_font()
	var text_size := font.get_string_size(_toast, HORIZONTAL_ALIGNMENT_LEFT, -1, 18)
	var alpha := clampf(_toast_left / 0.4, 0.0, 1.0)
	var box := Rect2(Vector2((size.x - text_size.x) * 0.5 - 16.0, 24.0), text_size + Vector2(32.0, 18.0))
	draw_rect(box, Color(PANEL, PANEL.a * alpha))
	draw_rect(Rect2(box.position, Vector2(4.0, box.size.y)), Color(ACCENT, alpha))
	draw_string(font, box.position + Vector2(16.0, 9.0 + text_size.y * 0.78), _toast,
		HORIZONTAL_ALIGNMENT_LEFT, -1, 18, Color(1, 1, 1, alpha))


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


## Raw stick and trigger readings next to what the car gets, for checking
## a pad's deadzone and drift.
func _pad_line() -> String:
	var d := Gamepad.active_device
	if d < 0:
		return "pad  none connected"
	return "pad %d %s  LX %+.3f  LT %.2f RT %.2f  rumble L %.2f R %.2f" % [
		d, "in use" if Gamepad.using_pad else "idle  ",
		Input.get_joy_axis(d, JOY_AXIS_LEFT_X),
		Input.get_joy_axis(d, JOY_AXIS_TRIGGER_LEFT), Input.get_joy_axis(d, JOY_AXIS_TRIGGER_RIGHT),
		Gamepad.rumble_strong, Gamepad.rumble_weak]


func _draw_telemetry(origin: Vector2) -> void:
	var v := vehicle
	var lines: Array[String] = [
		"speed %6.1f km/h   gear %s   rpm %5d" % [v.speed_kmh(), v.gear_label(), roundi(v.engine_rpm)],
		"throttle %.2f  brake %.2f  reverse %.2f  steer %+.2f  hand %.2f" % [v.throttle_input, v.brake_input, v.reverse_input, v.steer_input, v.handbrake_input],
		"lateral %+.2f g   longitudinal %+.2f g   TCS cut %3d%%" % [v.lateral_g(), v.longitudinal_g(), roundi(v.traction_cut * 100.0)],
		_pad_line(),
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
