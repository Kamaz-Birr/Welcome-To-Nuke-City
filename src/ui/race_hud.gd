class_name RaceHud
extends Control
## Lap number, lap times and the road the car is on, top left, and the split
## for each street (sector) as the car finishes it.
##
## The panel shows the sector the car is on (its street's place in the lap),
## the best time anyone has driven that street, and the ideal lap: every
## street's best added up, once each has one. The split card under it shows
## the street just finished: its time, and how far it was off that street's
## best, green when it's a new best and red when it's slower.
##
## The map credit shows as a card when the circuit loads, rather than staying
## on screen. OSM's attribution guidelines allow that for games: a splash on
## startup, legible, up long enough to read, with no need for the player to
## do anything, and the openstreetmap.org/copyright link with it.

const PANEL := Color(0.06, 0.05, 0.09, 0.82)
const ACCENT := Color(1.0, 0.76, 0.0)
const CREDIT := "Map data © OpenStreetMap contributors"
const CREDIT_LINK := "openstreetmap.org/copyright"
const CREDIT_SECONDS := 7.0     ## fully readable for the first 5.5 s, then it fades
const SPLIT_SECONDS := 5.0      ## the split card stays up this long, the last second fading
const FASTER := Color("3ddc65")
const SLOWER := Color("ff5a4f")
const PANEL_SIZE := Vector2(360.0, 148.0)

var timer: LapTimer
var track: Track
var _flash := 0.0
var _flash_text := ""
var _credit_left := CREDIT_SECONDS
var _split_left := 0.0
var _split_street := -1
var _split_time := -1.0
var _split_delta := 0.0
var _split_best := false


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(delta: float) -> void:
	_flash = maxf(_flash - delta, 0.0)
	_credit_left = maxf(_credit_left - delta, 0.0)
	_split_left = maxf(_split_left - delta, 0.0)
	queue_redraw()


func on_lap(lap_time: float, is_best: bool) -> void:
	_flash = 4.0
	_flash_text = ("BEST LAP  " if is_best else "LAP  ") + LapTimer.format_time(lap_time)


## A street finished: put its split up. `time` is -1 if it didn't count.
func on_sector(street: int, time: float, delta: float, is_best: bool) -> void:
	_split_left = SPLIT_SECONDS
	_split_street = street
	_split_time = time
	_split_delta = delta
	_split_best = is_best


## What the split card says after the time: "-0.312" or "+0.312" against
## the street's best, "BEST" the first time it's driven, "NO TIME" if it
## didn't count.
func split_note() -> String:
	if _split_time < 0.0:
		return "NO TIME"
	if _split_delta == 0.0 and _split_best:
		return "BEST"
	return "%+.3f" % _split_delta


func _draw() -> void:
	if timer == null or track == null:
		return
	var font := get_theme_default_font()
	var o := Vector2(20.0, 20.0)
	var dim := Color(1, 1, 1, 0.8)
	draw_rect(Rect2(o, PANEL_SIZE), PANEL)
	draw_rect(Rect2(o, Vector2(4.0, PANEL_SIZE.y)), ACCENT)
	var lap_label := "LAP %d" % (timer.lap + 1) if timer.running else "TO THE LINE"
	draw_string(font, o + Vector2(18.0, 28.0), lap_label, HORIZONTAL_ALIGNMENT_LEFT, -1, 16, ACCENT)
	if timer.street >= 0:
		draw_string(font, o + Vector2(18.0, 28.0), "SECTOR %d / %d" % [timer.street + 1, track.streets.size()],
			HORIZONTAL_ALIGNMENT_RIGHT, PANEL_SIZE.x - 36.0, 15, dim)
	draw_string(font, o + Vector2(18.0, 68.0), LapTimer.format_time(timer.lap_time if timer.running else -1.0),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 38, Color.WHITE)
	draw_string(font, o + Vector2(18.0, 94.0), "LAST  " + LapTimer.format_time(timer.last_lap),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, dim)
	draw_string(font, o + Vector2(180.0, 94.0), "BEST  " + LapTimer.format_time(timer.best_lap),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, dim)
	var street_best := timer.best_sectors[timer.street] if timer.street >= 0 and timer.street < timer.best_sectors.size() else -1.0
	draw_string(font, o + Vector2(18.0, 116.0), "IDEAL  " + LapTimer.format_time(timer.ideal_lap()),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, dim)
	draw_string(font, o + Vector2(180.0, 116.0), "SECTOR BEST  " + LapTimer.format_time(street_best),
		HORIZONTAL_ALIGNMENT_LEFT, -1, 15, dim)
	var where := track.section_name(maxi(timer.index, 0))
	draw_string(font, o + Vector2(18.0, 138.0), "%s  ·  %.1f / %.1f km" % [where, timer.distance_into_lap() / 1000.0, track.length / 1000.0],
		HORIZONTAL_ALIGNMENT_LEFT, 300.0, 13, Color(1, 1, 1, 0.6))
	if _split_left > 0.0 and _split_street >= 0:
		_draw_split(font, o + Vector2(0.0, PANEL_SIZE.y + 8.0), clampf(_split_left, 0.0, 1.0))
	if _flash > 0.0:
		var a := clampf(_flash, 0.0, 1.0)
		var size_ := font.get_string_size(_flash_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 30)
		var p := Vector2((size.x - size_.x) * 0.5, 120.0)
		draw_rect(Rect2(p - Vector2(18.0, 34.0), size_ + Vector2(36.0, 16.0)), Color(PANEL, PANEL.a * a))
		draw_string(font, p, _flash_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 30, Color(ACCENT, a))
	if _credit_left > 0.0:
		_draw_credit(font, clampf(_credit_left / 1.5, 0.0, 1.0))


## The split for the street just finished, under the lap panel.
func _draw_split(font: Font, at: Vector2, a: float) -> void:
	var box := Rect2(at, Vector2(PANEL_SIZE.x, 62.0))
	var note := split_note()
	var colour := Color(1, 1, 1, 0.55)
	if _split_time >= 0.0:
		colour = FASTER if _split_best else SLOWER
	draw_rect(box, Color(PANEL, PANEL.a * a))
	draw_rect(Rect2(at, Vector2(4.0, box.size.y)), Color(colour, a))
	var label := "SECTOR %d  ·  %s" % [_split_street + 1, track.streets[_split_street]["name"]]
	draw_string(font, at + Vector2(18.0, 22.0), label, HORIZONTAL_ALIGNMENT_LEFT, PANEL_SIZE.x - 36.0, 13, Color(1, 1, 1, 0.7 * a))
	var time_text := LapTimer.format_time(_split_time) if _split_time >= 0.0 else ""
	draw_string(font, at + Vector2(18.0, 50.0), time_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 24, Color(1, 1, 1, a))
	var note_x := 18.0 + (font.get_string_size(time_text, HORIZONTAL_ALIGNMENT_LEFT, -1, 24).x + 16.0 if time_text != "" else 0.0)
	draw_string(font, at + Vector2(note_x, 50.0), note, HORIZONTAL_ALIGNMENT_LEFT, -1, 20, Color(colour, a))


func _draw_credit(font: Font, a: float) -> void:
	var w1 := font.get_string_size(CREDIT, HORIZONTAL_ALIGNMENT_LEFT, -1, 22).x
	var w2 := font.get_string_size(CREDIT_LINK, HORIZONTAL_ALIGNMENT_LEFT, -1, 15).x
	var w := maxf(w1, w2) + 48.0
	var box := Rect2(Vector2((size.x - w) * 0.5, size.y - 150.0), Vector2(w, 74.0))
	draw_rect(box, Color(PANEL, PANEL.a * a))
	draw_rect(Rect2(box.position, Vector2(4.0, box.size.y)), Color(ACCENT, a))
	draw_string(font, Vector2((size.x - w1) * 0.5, box.position.y + 32.0), CREDIT, HORIZONTAL_ALIGNMENT_LEFT, -1, 22, Color(1, 1, 1, a))
	draw_string(font, Vector2((size.x - w2) * 0.5, box.position.y + 58.0), CREDIT_LINK, HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color(1, 1, 1, 0.75 * a))
