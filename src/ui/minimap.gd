class_name Minimap
extends Control
## The course map, top right: the circuit in blue with the street the car is
## on lit up green (the streets stand in for a circuit's sectors), the other
## painted roads in grey, the start/finish line, and the car as an arrow
## pointing the way it's heading.
##
## North is up. The map is fitted to the circuit, so the other roads that run
## on past it (the bridges off the island) are cut at the panel's edge. The
## roads are drawn once and the green street when the car turns into the next
## one; only the car marker redraws each frame.

const PANEL := Color(0.06, 0.05, 0.09, 0.86)
const ACCENT := Color(1.0, 0.76, 0.0)
const CIRCUIT := Color("3a8dff")
const CURRENT_STREET := Color("3ddc65")
const ROAD_EDGE := Color(0.02, 0.04, 0.10, 0.9)
const SIDE_ROAD := Color(0.60, 0.62, 0.65, 0.9)
const MAP_SIZE := Vector2(300.0, 230.0)
const MARGIN := 20.0            ## from the screen's top-right corner
const PAD := 12.0               ## between the panel's edge and the circuit
const SAMPLE_EVERY := 3         ## circuit samples per map point (6 m)

var track: Track
var car: Node3D
## Where the car is round the lap. Without one the map finds the car itself.
var timer: LapTimer
## The one of track.streets lit up green, -1 before the car is found.
var street := -1

var _scale := 1.0
var _centre := Vector2.ZERO
var _hint := -1
var _clip: Control
var _roads: _Roads
var _street: _Street
var _marker: _Marker


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_clip = Control.new()
	_clip.name = "Map"
	_clip.clip_contents = true
	_clip.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_clip.size = MAP_SIZE
	add_child(_clip)
	_roads = _Roads.new()
	_street = _Street.new()
	_street.map = self
	_marker = _Marker.new()
	_marker.map = self
	for layer: Control in [_roads, _street, _marker]:
		layer.size = MAP_SIZE
		layer.mouse_filter = Control.MOUSE_FILTER_IGNORE
		_clip.add_child(layer)


func _process(_delta: float) -> void:
	_clip.position = panel_rect().position
	if track != null and _roads.circuit.is_empty() and track.count() > 0:
		_fit()
	if car != null and not _street.lines.is_empty():
		var k := track.street_at(_car_index())
		if k != street:
			street = k
			_street.queue_redraw()
	_marker.queue_redraw()


## Where the panel sits on screen.
func panel_rect() -> Rect2:
	return Rect2(Vector2(size.x - MAP_SIZE.x - MARGIN, MARGIN), MAP_SIZE)


## A point in the world (metres) on the map (pixels from the panel's corner).
func to_map(world: Vector3) -> Vector2:
	return (Vector2(world.x, world.z) - _centre) * _scale + MAP_SIZE * 0.5


## Street k as it's drawn on the map, from where it starts to where it ends.
func street_line(k: int) -> PackedVector2Array:
	return _street.lines[k] if k >= 0 and k < _street.lines.size() else PackedVector2Array()


## The racing-line sample the car is nearest: the lap timer's, so the map
## lights the street the lap readout names.
func _car_index() -> int:
	if timer != null and timer.index >= 0:
		return timer.index
	_hint = track.nearest(car.global_position, _hint)
	return _hint


func _fit() -> void:
	var lo := Vector2(INF, INF)
	var hi := Vector2(-INF, -INF)
	for p in track.points:
		lo = lo.min(Vector2(p.x, p.z))
		hi = hi.max(Vector2(p.x, p.z))
	var span := (hi - lo).max(Vector2.ONE)
	_scale = minf((MAP_SIZE.x - 2.0 * PAD) / span.x, (MAP_SIZE.y - 2.0 * PAD) / span.y)
	_centre = (lo + hi) * 0.5
	var circuit := PackedVector2Array()
	for i in range(0, track.count(), SAMPLE_EVERY):
		circuit.append(to_map(track.points[i]))
	circuit.append(circuit[0])
	_roads.circuit = circuit
	_roads.side_roads.clear()
	for line in track.side_road_lines():
		var pts := PackedVector2Array()
		for q in line:
			pts.append((q - _centre) * _scale + MAP_SIZE * 0.5)
		_roads.side_roads.append(pts)
	# the start/finish line, across the circuit
	var a := track.points[0] - track.rights[0] * 70.0
	var b := track.points[0] + track.rights[0] * 70.0
	_street.start_line = PackedVector2Array([to_map(a), to_map(b)])
	_street.lines.clear()
	for k in track.streets.size():
		_street.lines.append(_street_points(k))
	_roads.queue_redraw()


func _street_points(k: int) -> PackedVector2Array:
	var first := track.index_at(track.streets[k]["from"])
	var last := track.index_at(track.streets[k]["to"])
	var pts := PackedVector2Array()
	for j in range(0, posmod(last - first, track.count()), SAMPLE_EVERY):
		pts.append(to_map(track.points[track.wrap_index(first + j)]))
	pts.append(to_map(track.points[last]))
	return pts


func _draw() -> void:
	var r := panel_rect()
	draw_rect(r, PANEL)
	draw_rect(Rect2(r.position, Vector2(4.0, r.size.y)), ACCENT)


## The roads: grey side roads under the blue circuit, drawn once.
class _Roads extends Control:
	var circuit := PackedVector2Array()
	var side_roads: Array[PackedVector2Array] = []

	func _draw() -> void:
		for line in side_roads:
			draw_polyline(line, SIDE_ROAD, 1.5, true)
		if circuit.size() < 2:
			return
		draw_polyline(circuit, ROAD_EDGE, 5.5, true)
		draw_polyline(circuit, CIRCUIT, 3.0, true)


## The street the car is on, in green over the blue, with the start/finish
## line on top. Redrawn only when the car moves on to the next street.
class _Street extends Control:
	var map: Minimap
	var lines: Array[PackedVector2Array] = []    ## one per track.streets
	var start_line := PackedVector2Array()

	func _draw() -> void:
		var line := map.street_line(map.street)
		if line.size() >= 2:
			draw_polyline(line, ROAD_EDGE, 6.5, true)
			draw_polyline(line, CURRENT_STREET, 3.5, true)
		if start_line.size() == 2:
			draw_line(start_line[0], start_line[1], Color.WHITE, 2.0, true)


## The car: an arrow pointing the way it's heading, kept on the map at its edge
## if the car is somewhere off it.
class _Marker extends Control:
	var map: Minimap

	func _draw() -> void:
		if map.car == null or map.track == null:
			return
		var at := map.to_map(map.car.global_position).clamp(Vector2(6.0, 6.0), size - Vector2(6.0, 6.0))
		var fwd3 := -map.car.global_basis.z
		var fwd := Vector2(fwd3.x, fwd3.z)
		fwd = fwd.normalized() if fwd.length() > 0.01 else Vector2.UP
		var side := Vector2(-fwd.y, fwd.x)
		var tip := at + fwd * 12.0
		var back_l := at - fwd * 8.0 + side * 8.5
		var back_r := at - fwd * 8.0 - side * 8.5
		var notch := at - fwd * 3.5
		var arrow := PackedVector2Array([tip, back_l, notch, back_r])
		draw_circle(at, 13.0, Color(0.05, 0.04, 0.07, 0.55))        # a dark halo, so it stands off the map's colours
		draw_colored_polygon(arrow, ACCENT)
		draw_polyline(PackedVector2Array([tip, back_l, notch, back_r, tip]), Color(0.05, 0.04, 0.07), 2.0, true)
