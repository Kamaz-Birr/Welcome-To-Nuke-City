class_name LapTimer
extends Node
## Times laps of a Track. The clock starts the first time the car crosses
## the start/finish line (a rolling start from the grid behind it); a lap
## only counts if the car has covered nearly all of it since the last
## crossing, so reversing over the line or cutting back doesn't score.

signal lap_completed(lap_time: float, is_best: bool)

@export var track: Track
@export var car: Vehicle

var lap := 0                 ## laps finished
var running := false
var lap_time := 0.0
var last_lap := -1.0
var best_lap := -1.0
var index := -1              ## nearest racing-line sample to the car
var progress := 0.0          ## metres covered since the last crossing
var _lost := false


## The car was moved (reset onto the track): find it again from scratch, as
## the usual search only looks near where it was.
func find_car() -> void:
	_lost = true


func _physics_process(delta: float) -> void:
	if track == null or car == null:
		return
	var i := track.nearest(car.global_position, -1 if _lost else index)
	_lost = false
	if index >= 0:
		var moved := track.distance_between(index, i)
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
	index = i
	if running:
		lap_time += delta


## Distance from the line along this lap, 0..length.
func distance_into_lap() -> float:
	return track.distances[index] if index >= 0 else 0.0


static func format_time(t: float) -> String:
	if t < 0.0:
		return "--:--.---"
	var minutes := int(t / 60.0)
	return "%d:%06.3f" % [minutes, t - minutes * 60.0]
