extends Node3D
## Put on the root of an imported model to give it the cartoon look.


func _ready() -> void:
	Toon.apply_to(self)
