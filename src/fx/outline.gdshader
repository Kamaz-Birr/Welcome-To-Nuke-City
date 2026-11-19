// Screen-space ink outlines, drawn by a full-screen quad parented to the camera.
//
// Lines appear where depth jumps (silhouettes) or the surface normal turns
// sharply (creases). Everything opaque gets them, so no asset needs its own
// outline geometry.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D depth_texture : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D normal_texture : hint_normal_roughness_texture, filter_nearest, repeat_disable;

uniform vec3 line_color : source_color = vec3(0.07, 0.05, 0.09);
uniform float thickness = 1.25;             // pixels at reference_height
uniform float reference_height = 720.0;     // lines keep the same weight at any resolution
uniform float depth_sensitivity = 0.12;     // relative depth jump that counts as an edge
uniform float normal_sensitivity = 0.35;    // 1 - cos(angle) between neighbouring normals
uniform float fade_start = 150.0;           // metres
uniform float fade_end = 500.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

vec3 view_normal(vec2 uv) {
	return normalize(texture(normal_texture, uv).xyz * 2.0 - 1.0);
}

void fragment() {
	vec2 uv = SCREEN_UV;
	vec2 px = thickness * (VIEWPORT_SIZE.y / reference_height) / VIEWPORT_SIZE;
	vec2 dx = vec2(px.x, 0.0);
	vec2 dy = vec2(0.0, px.y);

	float dc = texture(depth_texture, uv).r;
	float dl = texture(depth_texture, uv - dx).r;
	float dr = texture(depth_texture, uv + dx).r;
	float dd = texture(depth_texture, uv - dy).r;
	float du = texture(depth_texture, uv + dy).r;

	// Raw (reversed-Z) depth varies linearly across the screen on any flat
	// surface, so its second difference is ~0 on planes - including a ground
	// plane seen at a grazing angle - and only spikes at real silhouettes.
	float laplacian = abs(dl + dr - 2.0 * dc) + abs(du + dd - 2.0 * dc);
	float dmax = max(max(max(dl, dr), max(du, dd)), dc);
	float depth_edge = step(depth_sensitivity, laplacian / max(dmax, 1e-6));

	float normal_edge = 0.0;
	if (min(min(min(dl, dr), min(du, dd)), dc) > 0.0) {   // skip pixels touching the sky
		vec3 nc = view_normal(uv);
		float turn = max(
			max(1.0 - dot(nc, view_normal(uv - dx)), 1.0 - dot(nc, view_normal(uv + dx))),
			max(1.0 - dot(nc, view_normal(uv - dy)), 1.0 - dot(nc, view_normal(uv + dy))));
		normal_edge = step(normal_sensitivity, turn);
	}

	vec4 view = INV_PROJECTION_MATRIX * vec4(uv * 2.0 - 1.0, dmax, 1.0);
	float dist = -view.z / view.w;
	float fade = 1.0 - smoothstep(fade_start, fade_end, dist);

	ALBEDO = line_color;
	ALPHA = max(depth_edge, normal_edge) * fade;
}
