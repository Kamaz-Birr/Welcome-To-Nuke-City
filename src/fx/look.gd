class_name Look
extends RefCounted
## Physically based materials for the game's look: plain colours with a
## roughness and metalness, emissive ones for signs and lamps, the car's
## materials set up by name (clear-coated paint, glass, chrome, rubber), and
## the shared noise textures that give generated surfaces their grain.

static var _grain: NoiseTexture2D
static var _grain_normal: NoiseTexture2D
static var _ripples: NoiseTexture2D


## Tileable value noise, 0..1: aggregate in asphalt, texture in concrete.
static func grain() -> Texture2D:
	if _grain == null:
		_grain = _noise(0.035, 4, false, 0.0)
	return _grain


## The same grain as a normal map, for a little surface relief.
static func grain_normal() -> Texture2D:
	if _grain_normal == null:
		_grain_normal = _noise(0.035, 4, true, 6.0)
	return _grain_normal


## Broad, soft swells as a normal map, for water.
static func ripples() -> Texture2D:
	if _ripples == null:
		_ripples = _noise(0.012, 3, true, 10.0)
	return _ripples


static func _noise(frequency: float, octaves: int, normal_map: bool, bump: float) -> NoiseTexture2D:
	var n := FastNoiseLite.new()
	n.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	n.frequency = frequency
	n.fractal_octaves = octaves
	var t := NoiseTexture2D.new()
	t.width = 512
	t.height = 512
	t.seamless = true
	t.noise = n
	t.as_normal_map = normal_map
	if normal_map:
		t.bump_strength = bump
	return t


## A shader material with the shared grain textures already set.
static func grainy(shader: Shader) -> ShaderMaterial:
	var m := ShaderMaterial.new()
	m.shader = shader
	m.set_shader_parameter("grain", grain())
	m.set_shader_parameter("grain_normal", grain_normal())
	return m


## A plain material in one colour.
static func material(color: Color, roughness := 0.8, metallic := 0.0) -> StandardMaterial3D:
	var m := StandardMaterial3D.new()
	m.albedo_color = color
	m.roughness = roughness
	m.metallic = metallic
	return m


## Same, but glowing: signs, lamps, neon.
static func emissive(color: Color, energy := 2.0) -> StandardMaterial3D:
	var m := material(color, 0.4)
	m.emission_enabled = true
	m.emission = color
	m.emission_energy_multiplier = energy
	return m


## Colour from the mesh's vertex colours, for generated geometry.
static func vertex_colour(roughness := 0.85, metallic := 0.0) -> StandardMaterial3D:
	var m := material(Color.WHITE, roughness, metallic)
	m.vertex_color_use_as_albedo = true
	return m


## Tune an imported car's materials by name (the Blender script names them).
## Materials shared between meshes stay shared.
static func apply_car(root: Node) -> void:
	var done := {}
	for node in root.find_children("*", "MeshInstance3D", true, false):
		var mi := node as MeshInstance3D
		if mi.mesh == null:
			continue
		for i in mi.mesh.get_surface_count():
			var source := mi.get_active_material(i) as StandardMaterial3D
			if source == null:
				continue
			if not done.has(source):
				var m := source.duplicate() as StandardMaterial3D
				_car_surface(m)
				done[source] = m
			mi.set_surface_override_material(i, done[source])


static func _car_surface(m: StandardMaterial3D) -> void:
	match m.resource_name:
		"Paint":
			m.roughness = 0.3
			m.metallic = 0.0
			m.clearcoat_enabled = true
			m.clearcoat = 1.0
			m.clearcoat_roughness = 0.05
		"Glass":
			m.albedo_color = Color("1a222c")
			m.roughness = 0.03
			m.metallic = 0.0
			m.metallic_specular = 0.6
			m.clearcoat_enabled = true      # a second reflective layer, so the glass reads as glass in shade
			m.clearcoat = 1.0
			m.clearcoat_roughness = 0.02
		"Chrome":
			m.metallic = 1.0
			m.roughness = 0.08
		"Rim":
			m.metallic = 0.85
			m.roughness = 0.28
		"Tire":
			m.roughness = 0.92
			m.metallic = 0.0
		"Trim":
			m.roughness = 0.55
		"Headlight", "Taillight":
			m.roughness = 0.12
			m.clearcoat_enabled = true
			m.clearcoat = 1.0
