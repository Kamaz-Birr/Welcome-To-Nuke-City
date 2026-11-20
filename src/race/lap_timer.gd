class_name LapTimer
extends Node
## Times laps of a Track, and each street of the lap as a sector.
##
## The clock starts the first time the car crosses the start/finish line (a
## rolling start from the grid behind it). A lap only counts if the car has
## covered nearly all of it since the last crossing, so reversing over the
## line or cutting back doesn't score.
##
## A street (Track.streets) is timed from where the car drives into it to
## where it drives out into the next one. The time only counts if the car
## went in at the street's start, stayed on the circuit the whole way and
## wasn't reset. Otherwise the street reports no time. A street the car
## joined partway, like the one the grid is on, reports nothing at all.

signal lap_completed(lap_time: float, is_best: bool)
## A street finished. `time` is -1 if it didn't count. `delta` is against the
## best before this one, and 0 if there wasn't one.
signal sector_completed(street: int, time: float, delta: float, is_best: bool)

## m past the road's edge (the car's centre) that takes it off the circuit,
## so the street doesn't count: down a side road, or through a barricade.
const OFF_ROAD := 2.0

@export var track: Track
@export var car: Vehicle

var lap := 0                 ## laps finished
var running := false
var lap_time := 0.0
var last_lap := -1.0
var best_lap := -1.0
var index := -1              ## nearest racing-line sample to the car
var progress := 0.0          ## metres covered since the last crossing

var street := -1             ## the one of track.streets the car is on
var sector_time := 0.0       ## seconds on this street so far
var sector_clean := false    ## in at its start, on the circuit since, no reset
var best_sectors := PackedFloat64Array()   ## best time for each street, -1 until it has one

var _lost := false
var _placed := false         ## find_car was called: the car didn't drive to where it is now
var _from_start := false     ## went into this street at its start
var _sector_progress := 0.0  ## metres covered along it


## The car was moved (reset onto the track): find it again from scratch, as
## the usual search only looks near where it was. It wasn't driven there, so
## the street it's on doesn't count.
func find_car() -> void:
	_lost = true
	_placed = true
	sector_clean = false


## The sum of the best time on every street, once each has one; otherwise -1.
func ideal_lap() -> float:
	if best_sectors.is_empty():
		return -1.0
	var total := 0.0
	for t in best_sectors:
		if t < 0.0:
			return -1.0
		total += t
	return total


func _physics_process(delta: float) -> void:
	if track == null or car == null:
		return
	var i := track.nearest(car.global_position, -1 if _lost else index)
	_lost = false
	var moved := 0.0
	if index >= 0:
		moved = track.distance_between(index, i)
		progress += moved
		var n := track.count()
		var crossed := index > n * 0.9 and i < n * 0.1 and moved > 0.0
		if crossed:
			if not running:
				running = true
				lap_time = 0.0
			elif progress > track.length * 0.9:
				lap += 1
				last_lap = lap_time
				var is_best := best_lap < 0.0 or lap_time < best_lap
				if is_best:
					best_lap = lap_time
				lap_completed.emit(lap_time, is_best)
				lap_time = 0.0
			progress = 0.0
	_time_streets(i, moved, delta)
	index = i
	if running:
		lap_time += delta


## Moves the street clock on a tick: the car is at sample i, `moved` metres
## further round the lap than last tick.
func _time_streets(i: int, moved: float, delta: float) -> void:
	var n_streets := track.streets.size()
	if n_streets == 0:
		return
	if best_sectors.size() != n_streets:
		best_sectors.resize(n_streets)
		best_sectors.fill(-1.0)
	var k := track.street_at(i)
	if k != street:
		# driven on into the next street, or put somewhere else by a reset
		# (which makes the one it left report no time)
		var onward := street >= 0 and k == (street + 1) % n_streets and moved > 0.0 and not _placed
		if _from_start and (onward or _placed):
			_finish_street()
		street = k
		sector_time = 0.0
		_sector_progress = 0.0
		_from_start = onward
		sector_clean = onward
	_placed = false
	if absf(track.lateral_offset(car.global_position, i)) > track.widths[i] * 0.5 + OFF_ROAD:
		sector_clean = false
	_sector_progress += moved
	sector_time += delta


func _finish_street() -> void:
	var covered := _sector_progress > track.street_length(street) * 0.9
	var t := sector_time if sector_clean and covered else -1.0
	var best := best_sectors[street]
	var delta := t - best if t >= 0.0 and best >= 0.0 else 0.0
	var is_best := t >= 0.0 and (best < 0.0 or t < best)
	if is_best:
		best_sectors[street] = t
	sector_completed.emit(street, t, delta, is_best)


## Distance from the line along this lap, 0..length.
func distance_into_lap() -> float:
	return track.distances[index] if index >= 0 else 0.0


static func format_time(t: float) -> String:
	if t < 0.0:
		return "--:--.---"
	var minutes := int(t / 60.0)
	return "%d:%06.3f" % [minutes, t - minutes * 60.0]
