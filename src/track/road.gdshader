// The racing surface: asphalt, lane lines, kerbs, the start/finish line and
// the grid boxes, all painted from the road mesh's coordinates.
//   UV.x   metres right of the centre line     UV.y   metres from the line
//   UV2.x  half the road's width               UV2.y  lane count
//   COLOR  r = kerb on the left, g = kerb on the right
shader_type spatial;
render_mode diffuse_toon, specular_toon;

uniform float lap_length = 9000.0;
uniform vec3 asphalt : source_color = vec3(0.29, 0.30, 0.34);
uniform vec3 paint : source_color = vec3(0.95, 0.94, 0.90);
uniform vec3 kerb_red : source_color = vec3(0.85, 0.10, 0.12);

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float stripe(float d, float half_width, float aa) {
	return 1.0 - smoothstep(half_width - aa, half_width + aa, abs(d));
}

void fragment() {
	float u = UV.x;
	float s = UV.y;
	float hw = UV2.x;
	float lanes = UV2.y;
	float aa = max(fwidth(u), 0.01);
	float aas = max(fwidth(s), 0.01);

	vec3 col = asphalt * (0.95 + 0.08 * hash(floor(vec2(u * 0.7, s * 0.35))));
	col *= 0.97 + 0.05 * step(0.82, hash(floor(vec2(u * 0.15, s * 0.05))));

	float m = stripe(abs(u) - (hw - 0.4), 0.075, aa);                 // edge lines
	float lane_w = min(3.5, (2.0 * hw - 0.8) / max(lanes, 1.0));
	float used = lane_w * lanes;
	for (int k = 1; k < 4; k++) {                                       // dashed lane lines
		if (float(k) < lanes) {
			float x = -used * 0.5 + float(k) * lane_w;
			m = max(m, stripe(u - x, 0.07, aa) * step(fract(s / 9.0), 0.34));
		}
	}
	col = mix(col, paint, m);

	float kerb = COLOR.r * step(u, -hw + 1.1) + COLOR.g * step(hw - 1.1, u);
	if (kerb > 0.5) {
		col = mix(kerb_red, paint, step(0.5, fract(s / 2.4)));
	}

	if (s < 1.6) {                                                      // chequered line
		col = mix(vec3(0.06), paint, mod(floor(u / 0.8) + floor(s / 0.8), 2.0));
	}

	float back = lap_length - s;                                        // the grid, behind it
	if (back > 4.0 && back < 60.0) {
		float slot = floor((back - 4.0) / 8.0);
		float cx = (mod(slot, 2.0) < 0.5 ? 1.0 : -1.0) * hw * 0.45;
		float db = back - (4.0 + slot * 8.0);
		float bar = stripe(db, 0.08, aas) * step(abs(u - cx), 1.25);
		float sides = stripe(abs(u - cx) - 1.25, 0.07, aa) * step(0.0, db) * step(db, 3.0);
		col = mix(col, paint, max(bar, sides));
	}

	ALBEDO = col;
	ROUGHNESS = 0.92;
	SPECULAR = 0.2;
}
