// Base-world terrain look, made from scratch (no game textures):
// grass with large and small colour variation, dry patches, rock on steep slopes.
shader_type spatial;
render_mode cull_back;

uniform vec3 grass_dark : source_color = vec3(0.38, 0.40, 0.19);
uniform vec3 grass_light : source_color = vec3(0.58, 0.55, 0.30);
uniform vec3 grass_dry : source_color = vec3(0.66, 0.58, 0.36);
uniform vec3 rock : source_color = vec3(0.50, 0.50, 0.49);
uniform float rock_start = 0.09;   // 1 - normal.y where rock begins
uniform float rock_full = 0.20;    // ... and where it fully covers the grass

varying vec3 world_pos;
varying vec3 world_normal;

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x),
	           mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}

float fbm(vec2 p) {
	float v = 0.0, a = 0.5;
	for (int o = 0; o < 5; o++) {
		v += a * value_noise(p);
		p = p * 2.03 + vec2(17.1, 9.2);
		a *= 0.5;
	}
	return v;
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec2 p = world_pos.xz;
	float broad = fbm(p * 0.02);
	float mid = fbm(p * 0.15);
	float fine = fbm(p * 1.7);

	vec3 grass = mix(grass_dark, grass_light, smoothstep(0.3, 0.7, broad * 0.7 + mid * 0.3));
	grass = mix(grass, grass_dry, smoothstep(0.55, 0.75, fbm(p * 0.008 + 3.7)) * 0.7);

	float slope = 1.0 - world_normal.y;
	float rockiness = smoothstep(rock_start, rock_full, slope + (mid - 0.5) * 0.10);
	vec3 rock_col = rock * (0.75 + 0.45 * fbm(p * 0.6 + world_pos.y * 0.3));

	vec3 col = mix(grass, rock_col, rockiness);
	col *= 0.88 + 0.24 * fine;

	ALBEDO = col;
	ROUGHNESS = 0.95;
	SPECULAR = 0.2;
}
