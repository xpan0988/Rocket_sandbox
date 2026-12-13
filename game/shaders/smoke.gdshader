// Smoke, steam and vapour particles (docs/visual.md §6 "smoke"). Each puff is a billow of fBm noise, not a ball:
// the noise is sampled at a per-particle seed and rotation, its edge erodes as the puff ages so it thins into
// wisps, and it is lit from the noise surface by the sun, the sky ambient and up to eight plume lights.
// Fresh exhaust is still incandescent and cools from orange to grey (INSTANCE_CUSTOM.w, HDR gain).
// COLOR: albedo and opacity. INSTANCE_CUSTOM: x = life fraction, y = seed, z = kind (0 exhaust, 1 steam, 2 vapour),
// w = incandescence.
shader_type canvas_item;
#include "res://shaders/env.gdshaderinc"

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform vec4 plumes[8]; // screen px (x, y), radius px, intensity (0 = unused)
uniform int plume_count = 0;

varying vec4 custom;

void vertex() {
	custom = INSTANCE_CUSTOM;
}

float fbm(vec2 p) {
	return texture(noise, p).r * 0.72 + texture(noise, p * 2.13 + vec2(0.37, 0.71)).r * 0.28;
}

void fragment() {
	float life = custom.x, seed = custom.y, kind = custom.z, heat = custom.w;
	vec2 d = UV * 2.0 - 1.0;
	if (dot(d, d) > 1.0) discard;

	// Billow density: radial falloff carved by noise, with a noise-distorted outline so neighbouring puffs
	// merge into one body instead of reading as balls. Puffs grow lumpier and break up with age.
	float scale = kind == 2.0 ? 0.3 : 0.16;
	vec2 base = UV * scale + vec2(seed * 7.31, seed * 3.17) + vec2(0.0, life * 0.06);
	float n = fbm(base);
	float r = length(d) * (1.0 + (n - 0.5) * 0.9);
	float radial = 1.0 - smoothstep(0.05, 1.0, r);
	float dens = radial * (0.6 + 0.9 * (n - 0.5)) + radial * radial * 0.3;
	float erode = mix(0.02, 0.36, life) + (kind == 2.0 ? 0.12 : 0.0);
	float soft = 0.55;
	float alpha = smoothstep(erode, erode + soft, dens);
	if (alpha < 0.004) discard;

	// Surface normal from the density field (screen frame, y down) plus a gentle dome.
	float e = 0.02;
	float nx = fbm(base + vec2(e, 0.0)) - n;
	float ny = fbm(base + vec2(0.0, e)) - n;
	vec3 nrm = normalize(vec3(-nx * 9.0 + d.x * 0.7, -ny * 9.0 + d.y * 0.7, 1.0));

	vec2 sd = env_sun.zw;
	vec3 l = normalize(vec3(sd, 0.5));
	// Wrapped diffuse with a darker core on the side away from the sun (thick smoke shadows itself).
	float ndl = clamp(dot(nrm, l) * 0.6 + 0.4, 0.0, 1.0);
	float core = smoothstep(0.35, 1.0, dens);
	float shadow = mix(1.0, 0.55, core * clamp(-dot(d, sd) * 0.5 + 0.5, 0.0, 1.0));
	vec3 sun = env_sun_color.rgb * ndl * shadow;
	vec3 amb = env_ambient.rgb * (1.05 + 0.35 * (-nrm.y)) * mix(1.0, 0.8, core);
	vec3 light = sun * 0.95 + amb;

	// Plume light: strong only close to the flame, falling off quickly, facing matters.
	vec2 frag = FRAGCOORD.xy;
	for (int i = 0; i < 8; i++) {
		if (i >= plume_count) break;
		vec4 p = plumes[i];
		vec2 to = p.xy - frag;
		float dist = length(to);
		float fall = p.w / (1.0 + pow(dist / max(p.z * 0.55, 1.0), 2.0) * 1.6);
		float face = max(dot(nrm, normalize(vec3(to / max(dist, 1.0), 0.5))), 0.0) * 0.75 + 0.25;
		light += vec3(1.0, 0.52, 0.2) * fall * face * 1.4;
	}

	vec3 col = COLOR.rgb * light;
	// Incandescent fresh exhaust: emissive, hottest in the thick middle of the puff.
	if (heat > 0.001) {
		float glowing = heat * (0.35 + 0.65 * core);
		vec3 hot = mix(vec3(1.0, 0.42, 0.12), vec3(1.0, 0.74, 0.4), clamp(heat * 0.35, 0.0, 1.0));
		col += hot * glowing;
	}
	COLOR = vec4(col, COLOR.a * alpha);
}
