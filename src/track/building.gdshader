// Buildings: plaster and concrete walls from the vertex colour, glass windows
// drawn from the wall coordinates (they reflect the sky and, through SSR, the
// street), and glass curtain walls on the towers.
//   UV.x   metres round the footprint    UV.y   metres up the wall
//   UV2.x  1 for towers (curtain walls)  UV2.y  the building's height
//   COLOR.a  1 on walls, 0 on roofs
shader_type spatial;

uniform sampler2D grain : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 glass : source_color = vec3(0.10, 0.13, 0.16);          // a dark room behind the pane
uniform vec3 glass_sky : source_color = vec3(0.42, 0.52, 0.62);      // the sky caught in it
uniform vec3 blinds : source_color = vec3(0.62, 0.60, 0.55);
uniform vec3 tower_glass : source_color = vec3(0.24, 0.38, 0.42);
uniform vec3 frame : source_color = vec3(0.30, 0.30, 0.31);

void fragment() {
	vec3 col = COLOR.rgb;
	float run = UV.x;
	float y = UV.y;
	bool tower = UV2.x > 0.5;
	float height = UV2.y;
	float g = texture(grain, vec2(run, y) * 0.31).r;
	float rough = 0.86 + 0.08 * g;
	float metal = 0.0;
	if (COLOR.a > 0.5) {
		col *= 0.9 + 0.16 * g;
		// weathering: rain streaks down from the roof line, grime near the street
		float streak = texture(grain, vec2(run * 0.9, y * 0.02)).r;
		col *= 1.0 - 0.14 * smoothstep(0.45, 0.8, streak) * smoothstep(height, height - 8.0, y);
		col *= mix(0.62, 1.0, smoothstep(0.0, 1.2, y));
		if (!tower && y > 3.2 && y < height - 0.9) {                     // floor slabs
			col *= 1.0 - 0.12 * step(fract(y / 3.2), 0.07);
		}
		if (y > 0.0) {
			float floor_h = 3.2;
			float bay = tower ? 1.6 : 2.8;
			float fy = fract(y / floor_h);
			float fx = fract(run / bay);
			float win;
			float edge;
			float coverage;
			if (tower) {
				win = step(0.1, fy) * step(fy, 0.9) * step(0.04, fx) * step(fx, 0.96);
				edge = 0.0;
				coverage = 0.78;
			} else if (y < floor_h) {
				win = step(0.08, fy) * step(fy, 0.78) * step(0.08, fx) * step(fx, 0.92);   // shop fronts
				edge = step(0.06, fy) * step(fy, 0.8) * step(0.06, fx) * step(fx, 0.94);
				coverage = 0.57;
			} else {
				win = step(0.36, fy) * step(fy, 0.8) * step(0.24, fx) * step(fx, 0.76);
				edge = step(0.33, fy) * step(fy, 0.83) * step(0.21, fx) * step(fx, 0.79);
				coverage = 0.24;
			}
			float below_parapet = step(y, height - 0.9);
			win *= below_parapet;
			edge *= below_parapet;
			// far away the grid would shimmer, so it blends to its average
			float blur = smoothstep(0.25, 0.6, max(fwidth(run / bay), fwidth(y / floor_h)));
			win = mix(win, coverage * below_parapet, blur);
			edge = mix(edge, 0.0, blur);
			float cell = fract(sin(dot(floor(vec2(run / bay, y / floor_h)), vec2(12.9898, 78.233))) * 43758.5453);
			vec3 frame_col = mix(col * 0.75, frame, 0.5);
			col = mix(col, frame_col, max(edge - win, 0.0));
			// each pane: some sky in the glass, a dark room or drawn blinds behind it,
			// brighter towards the top where it catches more sky
			vec3 room = cell > 0.82 ? blinds : glass * (0.7 + 0.6 * cell);
			vec3 pane = tower ? tower_glass * (0.85 + 0.3 * cell)
				: mix(room, glass_sky, 0.35 + 0.3 * fy);
			if (tower) {
				col = mix(col * 0.55, pane, win);                          // spandrels between the glass
			} else {
				col = mix(col, pane, win);
			}
			rough = mix(rough, 0.04 + 0.05 * cell, win);
			metal = mix(metal, tower ? 0.55 : 0.0, win);
		}
	} else {
		col *= 0.88 + 0.2 * g;                                             // roofs
		rough = 0.7 + 0.2 * g;
	}
	ALBEDO = col;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = 0.5;
}
