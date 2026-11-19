// The ground: colours from the ground map (land use, parks, pitches) with
// grain, and the lagoon wherever the map's alpha is 0: murky, glassy water
// with drifting ripples that pick up the sky and, through SSR, the city.
shader_type spatial;

uniform sampler2D ground_map : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D grain : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grain_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ripples : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool all_water = false;
uniform vec3 water_colour : source_color = vec3(0.16, 0.25, 0.22);

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec4 g = all_water ? vec4(0.0) : texture(ground_map, UV);
	float water = all_water ? 1.0 : 1.0 - smoothstep(0.35, 0.65, g.a);
	float fine = texture(grain, world.xz * 0.5).r;
	float big = texture(grain, world.xz * 0.02).r;
	vec3 land = g.rgb * (0.82 + 0.2 * fine) * (0.88 + 0.24 * big);

	vec2 drift_a = vec2(0.011, 0.006) * TIME;
	vec2 drift_b = vec2(-0.007, 0.009) * TIME;
	vec3 wave_a = texture(ripples, world.xz * 0.018 + drift_a).rgb;
	vec3 wave_b = texture(ripples, world.xz * 0.047 + drift_b).rgb;
	vec3 wave = normalize((wave_a + wave_b) - 1.0) * 0.5 + 0.5;
	float shore = all_water ? 0.0 : smoothstep(0.1, 0.45, g.a) * (1.0 - smoothstep(0.55, 0.9, g.a));
	vec3 wcol = water_colour * (0.9 + 0.2 * big);
	wcol = mix(wcol, vec3(0.42, 0.40, 0.36), shore * 0.6);             // wet mud along the edge

	ALBEDO = mix(land, wcol, water);
	ROUGHNESS = mix(0.92 + 0.06 * fine, 0.06, water);
	SPECULAR = 0.5;
	NORMAL_MAP = mix(texture(grain_normal, world.xz * 0.35).rgb, wave, water);
	NORMAL_MAP_DEPTH = mix(0.4, 0.9, water);
}
