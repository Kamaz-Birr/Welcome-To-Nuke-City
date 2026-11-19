class_name RaceHud
extends Control
## Lap number, lap times and the road the car is on, top left; the map
## credit, top right.

const PANEL := Color(0.06, 0.05, 0.09, 0.82)
const ACCENT := Color(1.0, 0.76, 0.0)

var timer: LapTimer
var track: Track
var _flash := 0.0
var _flash_text := ""


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(delta: float) -> void:
	_flash = maxf(_flash - delta, 0.0)
	queue_redraw()


func on_lap(lap_time: float, is_best: bool) -> void:
	_flash = 4.0
	_flash_text = ("BEST LAP  " if is_best else "LAP  ") + LapTimer.format_time(lap_time)


func _draw() -> void:
	if timer == null or track == null:
		return
	var font := get_theme_default_font()
	var o := Vector2(20.0, 20.0)
	draw_rect(Rect2(o, Vector2(330.0, 126.0)), PANEL)
	draw_rect(Rect2(o, Vector2(4.0, 126.0)), ACCENT)
	var lap_label := "LAP %d" % (timer.lap + 1) if timer.running else "TO THE LINE"
	draw_string(font, o + Vector2(18.0, 28.0), lap_label, HORIZONTAL_ALIGNMENT_LEFT, -1, 16, ACCENT)
	draw_string(font, o + Vector2(18.0, 68.0), LapTimer.format_time(timer.lap_time if timer.running else -1.0),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 38, Color.WHITE)
	draw_string(font, o + Vector2(18.0, 94.0), "LAST  " + LapTimer.format_time(timer.last_lap),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color(1, 1, 1, 0.8))
	draw_string(font, o + Vector2(180.0, 94.0), "BEST  " + LapTimer.format_time(timer.best_lap),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color(1, 1, 1, 0.8))
	var where := track.section_name(maxi(timer.index, 0))
	draw_string(font, o + Vector2(18.0, 116.0), "%s  ·  %.1f / %.1f km" % [where, timer.distance_into_lap() / 1000.0, track.length / 1000.0],
		HORIZONTAL_ALIGNMENT_LEFT, 300.0, 13, Color(1, 1, 1, 0.6))
	if _flash > 0.0:
		var a := clampf(_flash, 0.0, 1.0)
		var size_ := font.get_string_size(_flash_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 30)
		var p := Vector2((size.x - size_.x) * 0.5, 120.0)
		draw_rect(Rect2(p - Vector2(18.0, 34.0), size_ + Vector2(36.0, 16.0)), Color(PANEL, PANEL.a * a))
		draw_string(font, p, _flash_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 30, Color(ACCENT, a))
	var credit := track.attribution
	var cw := font.get_string_size(credit, HORIZONTAL_ALIGNMENT_LEFT, -1, 12).x
	draw_string(font, Vector2(size.x - cw - 14.0, 20.0), credit, HORIZONTAL_ALIGNMENT_LEFT, -1, 12, Color(1, 1, 1, 0.7))
