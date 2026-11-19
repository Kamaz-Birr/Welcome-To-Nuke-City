// The ground: colours from the ground map (land use, parks, pitches), and
// the lagoon wherever the map's alpha is 0, with drifting toon ripples and
// a band of foam along the shore.
shader_type spatial;
render_mode diffuse_toon, specular_toon;

uniform sampler2D ground_map : source_color, filter_linear_mipmap, repeat_disable;
uniform bool all_water = false;
uniform vec3 water_deep : source_color = vec3(0.16, 0.52, 0.62);
uniform vec3 water_light : source_color = vec3(0.38, 0.73, 0.79);

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec4 g = all_water ? vec4(0.0) : texture(ground_map, UV);
	float water = all_water ? 1.0 : 1.0 - smoothstep(0.35, 0.65, g.a);
	float grain = fract(sin(dot(floor(world.xz * 0.5), vec2(12.9898, 78.233))) * 43758.5453);
	vec3 land = g.rgb * (0.96 + 0.05 * grain);
	float t = TIME;
	// three swells at odd angles and rates, so the crests streak rather than tile
	float r = sin(world.x * 0.045 + world.z * 0.021 + t * 0.30)
		+ sin(world.z * 0.061 - world.x * 0.017 - t * 0.21)
		+ 0.7 * sin((world.x * 0.73 + world.z) * 0.113 + t * 0.47);
	vec3 wcol = mix(water_deep, water_light, step(1.75, r) * 0.55);
	float shore = all_water ? 0.0 : smoothstep(0.12, 0.45, g.a) * (1.0 - smoothstep(0.55, 0.9, g.a));
	wcol = mix(wcol, vec3(0.9, 0.95, 0.95), shore * 0.8);
	ALBEDO = mix(land, wcol, water);
	ROUGHNESS = mix(0.95, 0.25, water);
	SPECULAR = mix(0.1, 0.6, water);
}
