// The valley's ground: river mud under the water, wet mud and sand at the edge, red laterite on the cut banks and
// slopes, dark forest floor on the flats. Placeholder palette from the brief (Riverborn.md §10); Tom's call to change.
// Water level and shore distance come from the river field (FieldTextures.cs), so a rising river wets more bank.
shader_type spatial;
render_mode cull_back;

uniform sampler2D shape_tex : filter_linear, repeat_disable;   // eta, shore distance, ground, eddy
uniform vec2 field_origin = vec2(0.0);
uniform vec2 field_size = vec2(1.0);
uniform float field_cell = 1.0;
uniform float stage = 0.0;   // water level above normal: the wet line climbs with it

uniform vec3 mud : source_color = vec3(0.20, 0.16, 0.10);
uniform vec3 wet_mud : source_color = vec3(0.28, 0.20, 0.13);
uniform vec3 sand : source_color = vec3(0.62, 0.50, 0.33);
uniform vec3 laterite : source_color = vec3(0.56, 0.25, 0.13);
uniform vec3 forest_floor : source_color = vec3(0.17, 0.14, 0.08);
uniform vec3 moss : source_color = vec3(0.16, 0.24, 0.08);

varying vec3 v_world;
varying vec3 v_normal_w;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}
float fbm(vec2 p) { return 0.5 * vnoise(p) + 0.3 * vnoise(p * 2.1 + 3.7) + 0.2 * vnoise(p * 4.3 + 7.1); }

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_normal_w = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec2 fuv = ((v_world.xz - field_origin) / field_cell + 0.5) / field_size;
	bool in_field = all(greaterThan(fuv, vec2(0.0))) && all(lessThan(fuv, vec2(1.0)));
	vec4 sh = in_field ? texture(shape_tex, fuv) : vec4(-100.0, 500.0, 0.0, 0.0);
	float above = v_world.y - sh.r;        // height above the water surface (sh.r includes the stage)
	float shore = sh.g;                     // distance from the waterline (− in water)
	float slope = 1.0 - clamp(v_normal_w.y, 0.0, 1.0);
	float n1 = fbm(v_world.xz * 0.35), n2 = fbm(v_world.xz * 0.06 + 11.0);

	vec3 col = mix(forest_floor, moss, smoothstep(0.45, 0.75, n2) * 0.8);
	col = mix(col, laterite * (0.85 + 0.3 * n1), smoothstep(0.12, 0.32, slope + 0.1 * (n1 - 0.5)));
	// Sandy margins on gentle ground near the water (point bars).
	float sandy = (1.0 - smoothstep(4.0, 14.0, shore + 4.0 * n2)) * (1.0 - smoothstep(0.08, 0.25, slope)) * smoothstep(-0.6, 0.6, above + 0.8);
	col = mix(col, sand * (0.9 + 0.2 * n1), sandy);
	// Wet line: darker within a few decimetres above the water, mud below it.
	float wet = 1.0 - smoothstep(0.0, 0.45 + 0.2 * n1, above);
	col = mix(col, mix(wet_mud, col * 0.55, 0.3), wet);
	col = mix(col, mud * (0.8 + 0.4 * n1), 1.0 - smoothstep(-0.6, -0.05, above));

	ALBEDO = col;
	ROUGHNESS = mix(0.92, 0.4, wet);
	SPECULAR = 0.3;
}
