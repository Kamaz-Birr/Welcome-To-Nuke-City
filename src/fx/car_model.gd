extends Node3D
## Put on an imported car model: gives its materials their proper finish
## (clear-coated paint, glass, chrome) when it enters the scene. See Look.


func _ready() -> void:
	Look.apply_car(self)
