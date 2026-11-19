// Generated concrete and asphalt (barriers, decks, pillars, other roads):
// the vertex colour, broken up by world-space grain so big flat faces don't
// read as plastic.
shader_type spatial;

uniform float roughness = 0.85;
uniform float grain_scale = 0.35;
uniform float bump = 0.35;
uniform sampler2D grain : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grain_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;

varying vec3 world;
varying vec3 world_normal;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = abs(normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz));
}

void fragment() {
	vec2 p = world_normal.y > 0.7 ? world.xz : (world_normal.x > world_normal.z ? world.zy : world.xy);
	float g = texture(grain, p * grain_scale).r;
	float big = texture(grain, p * grain_scale * 0.08).r;
	ALBEDO = COLOR.rgb * (0.82 + 0.22 * g) * (0.9 + 0.2 * big);
	ROUGHNESS = clamp(roughness + 0.12 * (g - 0.5), 0.0, 1.0);
	NORMAL_MAP = texture(grain_normal, p * grain_scale * 2.0).rgb;
	NORMAL_MAP_DEPTH = bump;
}
