// Road surfaces: asphalt with aggregate grain, rubbered-in wheel tracks and
// lane lines; on the circuit also kerbs, the start/finish line and the grid.
//   UV.x   metres right of the centre line     UV.y   metres from the line
//   UV2.x  half the road's width (the surface runs on past it, under the barriers)
//   UV2.y  lane count
//   COLOR  r = kerb on the left, g = kerb on the right
shader_type spatial;

uniform float lap_length = 9000.0;
uniform bool circuit = true;        // off for the other painted roads: no kerbs, line or grid
uniform sampler2D grain : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grain_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 asphalt : source_color = vec3(0.20, 0.20, 0.21);
uniform vec3 paint : source_color = vec3(0.86, 0.85, 0.82);
uniform vec3 kerb_red : source_color = vec3(0.70, 0.07, 0.08);
uniform vec3 gutter : source_color = vec3(0.52, 0.51, 0.48);

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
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

	float blotch = texture(grain, world.xz * 0.045).r;
	float fine = texture(grain, world.xz * 0.9).r;
	vec3 col = asphalt * (0.9 + 0.14 * blotch) * (0.94 + 0.1 * fine);
	float rough = 0.84 + 0.1 * fine;

	// rubber laid down in each lane's wheel tracks: darker, a touch smoother
	float lane_w = min(3.5, (2.0 * hw - 0.8) / max(lanes, 1.0));
	float used = lane_w * lanes;
	float lane_pos = fract((u + used * 0.5) / lane_w) * lane_w - lane_w * 0.5;
	float tracks = smoothstep(0.55, 0.1, abs(abs(lane_pos) - 0.85));
	col *= 1.0 - 0.22 * tracks * step(abs(u), used * 0.5);
	rough -= 0.08 * tracks;

	float m = stripe(abs(u) - (hw - 0.4), 0.075, aa);                 // edge lines
	for (int k = 1; k < 4; k++) {                                       // dashed lane lines
		if (float(k) < lanes) {
			float x = -used * 0.5 + float(k) * lane_w;
			m = max(m, stripe(u - x, 0.07, aa) * step(fract(s / 9.0), 0.34));
		}
	}
	float paint_wear = 0.85 + 0.15 * fine;
	col = mix(col, paint * paint_wear, m);
	rough = mix(rough, 0.6, m);
	float normal_depth = mix(0.3, 0.15, m);

	float kerb = COLOR.r * step(u, -hw + 1.1) + COLOR.g * step(hw - 1.1, u);
	if (circuit && kerb > 0.5) {
		col = mix(kerb_red, paint, step(0.5, fract(s / 2.4))) * paint_wear;
		rough = 0.5;
		normal_depth = 0.3;
	}

	if (circuit && s < 1.6) {                                           // chequered line
		col = mix(vec3(0.03), paint, mod(floor(u / 0.8) + floor(s / 0.8), 2.0)) * paint_wear;
		rough = 0.55;
	}

	float back = lap_length - s;                                        // the grid, behind it
	if (circuit && back > 4.0 && back < 60.0) {
		float slot = floor((back - 4.0) / 8.0);
		float cx = (mod(slot, 2.0) < 0.5 ? 1.0 : -1.0) * hw * 0.45;
		float db = back - (4.0 + slot * 8.0);
		float bar = stripe(db, 0.08, aas) * step(abs(u - cx), 1.25);
		float sides = stripe(abs(u - cx) - 1.25, 0.07, aa) * step(0.0, db) * step(db, 3.0);
		col = mix(col, paint * paint_wear, max(bar, sides));
	}

	if (abs(u) > hw) {                                                  // the strip under the barrier
		col = gutter * (0.85 + 0.25 * fine);
		rough = 0.9;
	}

	ALBEDO = col;
	ROUGHNESS = clamp(rough, 0.0, 1.0);
	SPECULAR = 0.5;
	NORMAL_MAP = texture(grain_normal, world.xz * 1.6).rgb;
	NORMAL_MAP_DEPTH = normal_depth;
}
