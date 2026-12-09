// Base-world terrain look, made from scratch (no game textures):
// grass with large and small colour variation, dry patches, rock on steep slopes, lower ground a little darker.
// Gradient noise with a rotation per octave and a domain warp keeps the patterns from lining up on a square grid.
shader_type spatial;
render_mode cull_back;

uniform vec3 grass_dark : source_color = vec3(0.38, 0.40, 0.19);
uniform vec3 grass_light : source_color = vec3(0.58, 0.55, 0.30);
uniform vec3 grass_dry : source_color = vec3(0.66, 0.58, 0.36);
uniform vec3 rock : source_color = vec3(0.50, 0.50, 0.49);
uniform float rock_start = 0.09;   // 1 - normal.y where rock begins
uniform float rock_full = 0.20;    // ... and where it fully covers the grass
uniform float height_low = -31.4;  // metres: lowest ground of the level (set by Landscape.cs)
uniform float height_high = 0.0;   // metres: highest ground
uniform float low_darkening = 0.22; // how much darker the lowest ground is than the highest

varying vec3 world_pos;
varying vec3 world_normal;

vec2 grad(vec2 i) {
	float a = fract(sin(dot(i, vec2(127.1, 311.7))) * 43758.5453) * 6.2831853;
	return vec2(cos(a), sin(a));
}

// gradient (Perlin-style) noise, 0..1
float gnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float a = dot(grad(i), f);
	float b = dot(grad(i + vec2(1.0, 0.0)), f - vec2(1.0, 0.0));
	float c = dot(grad(i + vec2(0.0, 1.0)), f - vec2(0.0, 1.0));
	float d = dot(grad(i + vec2(1.0, 1.0)), f - vec2(1.0, 1.0));
	return 0.5 + 0.7 * mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

const mat2 ROT = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));   // ~37 degrees between octaves

float fbm(vec2 p) {
	float v = 0.0, a = 0.5;
	for (int o = 0; o < 5; o++) {
		v += a * gnoise(p);
		p = ROT * p * 2.03 + vec2(17.1, 9.2);
		a *= 0.5;
	}
	return v / 0.97;
}

// fbm with its input bent by another fbm: organic shapes instead of blobs on a grid
float warped(vec2 p) {
	vec2 q = vec2(fbm(p + vec2(3.1, 7.4)), fbm(p + vec2(8.3, 2.8)));
	return fbm(p + 1.6 * q);
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec2 p = world_pos.xz;
	float broad = warped(p * 0.02);
	float mid = warped(p * 0.15);
	float fine = fbm(p * 1.7);

	vec3 grass = mix(grass_dark, grass_light, smoothstep(0.3, 0.7, broad * 0.7 + mid * 0.3));
	grass = mix(grass, grass_dry, smoothstep(0.55, 0.75, warped(p * 0.008 + 3.7)) * 0.7);

	float slope = 1.0 - world_normal.y;
	float rockiness = smoothstep(rock_start, rock_full, slope + (mid - 0.5) * 0.10);
	vec3 rock_col = rock * (0.75 + 0.45 * fbm(p * 0.6 + world_pos.y * 0.3));

	vec3 col = mix(grass, rock_col, rockiness);
	col *= 0.88 + 0.24 * fine;

	// close-up detail at blade and clump size (10-50 cm), so the ground reads at human scale; it fades out where a
	// pixel covers more than a few centimetres (no shimmer in the distance)
	float px = length(fwidth(p));
	float near = 1.0 - smoothstep(0.02, 0.12, px);
	float blades = gnoise(ROT * vec2(p.x * 14.0, p.y * 4.5)) * 0.6 + gnoise(p * 3.1 + 5.3) * 0.4;
	col *= mix(1.0, 0.86 + 0.28 * blades, near * (1.0 - rockiness * 0.6));

	// lower ground a little darker than higher ground
	float range = height_high - height_low;
	float h = range < 1.0 ? 1.0 : clamp((world_pos.y - height_low) / range, 0.0, 1.0);   // flat levels: no darkening
	col *= 1.0 - low_darkening * (1.0 - smoothstep(0.0, 1.0, h));

	ALBEDO = col;
	ROUGHNESS = 0.95;
	SPECULAR = 0.2;
}
