// Buildings: flat colour from the vertex, windows drawn from the wall
// coordinates, so 19,000 buildings need no textures.
//   UV.x   metres round the footprint    UV.y   metres up the wall
//   UV2.x  1 for towers (curtain walls)  UV2.y  the building's height
//   COLOR.a  1 on walls, 0 on roofs
shader_type spatial;
render_mode diffuse_toon, specular_toon;

uniform vec3 glass : source_color = vec3(0.20, 0.32, 0.44);
uniform vec3 glass_light : source_color = vec3(0.52, 0.72, 0.84);

void fragment() {
	vec3 col = COLOR.rgb;
	float run = UV.x;
	float y = UV.y;
	bool tower = UV2.x > 0.5;
	float height = UV2.y;
	if (COLOR.a > 0.5 && y > 0.0) {
		float floor_h = 3.2;
		float bay = tower ? 1.6 : 2.8;
		float fy = fract(y / floor_h);
		float fx = fract(run / bay);
		float win;
		float coverage;
		if (tower) {
			win = step(0.12, fy) * step(fy, 0.92) * step(0.06, fx) * step(fx, 0.94);
			coverage = 0.7;
		} else if (y < floor_h) {
			win = step(0.10, fy) * step(fy, 0.78) * step(0.08, fx) * step(fx, 0.92);   // shop fronts
			coverage = 0.57;
		} else {
			win = step(0.34, fy) * step(fy, 0.80) * step(0.22, fx) * step(fx, 0.78);
			coverage = 0.25;
		}
		win *= step(y, height - 0.9);                                    // the parapet
		// far away the grid would shimmer, so blend to its average
		float blur = smoothstep(0.25, 0.6, max(fwidth(run / bay), fwidth(y / floor_h)));
		win = mix(win, coverage * step(y, height - 0.9), blur);
		float cell = fract(sin(dot(floor(vec2(run / bay, y / floor_h)), vec2(12.9898, 78.233))) * 43758.5453);
		vec3 g = mix(glass, glass_light, 0.25 + 0.35 * cell * (1.0 - blur));
		col = mix(col, g, win);
		col *= mix(0.82, 1.0, smoothstep(0.0, 0.6, y));
	}
	ALBEDO = col;
	ROUGHNESS = COLOR.a > 0.5 ? 0.75 : 0.9;
}
