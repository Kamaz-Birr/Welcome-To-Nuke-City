class_name Toon
extends RefCounted
## Cartoon materials: stepped (toon) diffuse and specular plus a soft rim.
##
## Outlines are not part of the material. They come from a screen-space pass
## (outline.gdshader) that every camera carries, so anything drawn with these
## materials gets them for free.


## A new toon material in a flat colour.
static func material(color: Color, roughness := 0.8) -> StandardMaterial3D:
	var m := StandardMaterial3D.new()
	m.albedo_color = color
	m.roughness = roughness
	_toonify(m)
	return m


## Same, but glowing: for signs, lamps and neon.
static func emissive(color: Color, energy := 2.0) -> StandardMaterial3D:
	var m := material(color)
	m.emission_enabled = true
	m.emission = color
	m.emission_energy_multiplier = energy
	return m


## Swap every StandardMaterial3D under root for a toon copy. Materials shared
## between meshes stay shared.
static func apply_to(root: Node) -> void:
	var converted := {}
	for node in root.find_children("*", "MeshInstance3D", true, false):
		var mesh_instance := node as MeshInstance3D
		if mesh_instance.mesh == null:
			continue
		for i in mesh_instance.mesh.get_surface_count():
			var source := mesh_instance.get_active_material(i) as StandardMaterial3D
			if source == null:
				continue
			if not converted.has(source):
				var copy := source.duplicate() as StandardMaterial3D
				_toonify(copy)
				converted[source] = copy
			mesh_instance.set_surface_override_material(i, converted[source])


static func _toonify(m: StandardMaterial3D) -> void:
	m.diffuse_mode = BaseMaterial3D.DIFFUSE_TOON
	m.specular_mode = BaseMaterial3D.SPECULAR_TOON
	m.rim_enabled = true
	m.rim = 0.15
	m.rim_tint = 0.6
