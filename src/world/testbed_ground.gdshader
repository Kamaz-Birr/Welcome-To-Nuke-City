// Testbed ground: red laterite earth in a big checker (so speed reads from the
// chase camera), a painted straight running away from the spawn, and a skidpad.
shader_type spatial;
render_mode diffuse_toon, specular_toon;

uniform vec3 earth : source_color = vec3(0.66, 0.44, 0.31);
uniform vec3 earth_alt : source_color = vec3(0.61, 0.40, 0.28);
uniform vec3 asphalt : source_color = vec3(0.23, 0.23, 0.26);
uniform vec3 paint_white : source_color = vec3(0.93, 0.92, 0.88);
uniform vec3 paint_yellow : source_color = vec3(1.0, 0.76, 0.0);

uniform float road_half_width = 10.0;
uniform float road_start = 40.0;      // world z where the straight begins (behind the spawn)
uniform float road_end = -1100.0;     // and where it ends
uniform float start_line = -8.0;
uniform vec2 skidpad_centre = vec2(-80.0, -220.0);
uniform float skidpad_radius = 40.0;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

// 1 inside a band of half-width w around d = 0, antialiased.
float band(float d, float w) {
	float aa = fwidth(d);
	return 1.0 - smoothstep(w - aa, w + aa, abs(d));
}

void fragment() {
	vec2 p = world_pos.xz;

	vec2 cell = floor(p / 20.0);
	vec3 col = mod(cell.x + cell.y, 2.0) < 0.5 ? earth : earth_alt;
	vec2 g = abs(fract(p / 10.0 + 0.5) - 0.5) * 10.0;
	col = mix(col, col * 0.85, max(band(g.x, 0.06), band(g.y, 0.06)));

	if (abs(p.x) < road_half_width && p.y < road_start && p.y > road_end) {
		col = asphalt;
		float edge = band(abs(p.x) - (road_half_width - 0.6), 0.15);
		float centre = band(p.x, 0.12) * step(0.5, fract(p.y / 12.0));
		float markers = band(mod(p.y - start_line + 50.0, 100.0) - 50.0, 0.3) * step(p.y, start_line);
		col = mix(col, paint_white, max(max(edge, centre), max(markers * 0.6, band(p.y - start_line, 0.5))));
	}

	float r = length(p - skidpad_centre);
	if (r < skidpad_radius + 10.0) {
		col = mix(asphalt, paint_yellow, band(r - skidpad_radius, 0.25));
	}

	ALBEDO = col;
	ROUGHNESS = 0.95;
	SPECULAR = 0.1;
}
