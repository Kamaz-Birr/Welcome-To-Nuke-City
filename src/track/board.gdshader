// Arrow boards at the corners: white chevrons on red, pointing the way the
// circuit turns (+x on the panel's UV; the left-pointing board's mesh is
// mapped the other way round). The back of the panel is plain grey metal.
shader_type spatial;
render_mode cull_disabled;

uniform vec3 back_colour : source_color = vec3(0.70, 0.05, 0.07);
uniform vec3 mark_colour : source_color = vec3(0.94, 0.94, 0.91);
uniform vec3 rear_colour : source_color = vec3(0.42, 0.43, 0.45);

void fragment() {
	if (!FRONT_FACING) {
		ALBEDO = rear_colour;
		ROUGHNESS = 0.6;
		METALLIC = 0.5;
	} else {
		vec2 uv = UV;
		float x = fract(uv.x * 2.0);
		float d = abs(uv.y - 0.5);
		float centre = 0.62 - 0.62 * d;                  // a ">" with its tip to +x
		float aa = fwidth(x) * 1.5;
		float c = 1.0 - smoothstep(0.13 - aa, 0.13 + aa, abs(x - centre));
		c *= step(0.08, uv.y) * step(uv.y, 0.92);
		float frame = 1.0 - step(0.035, uv.y) * step(uv.y, 0.965) * step(0.018, uv.x) * step(uv.x, 0.982);
		ALBEDO = mix(back_colour, mark_colour, max(c, frame));
		ROUGHNESS = 0.4;
		EMISSION = mix(back_colour, mark_colour, max(c, frame)) * 0.05;   // retro-reflective, a little
	}
}
