// Smoke and steam particles (docs/visual.md §6 "smoke"): soft spheres lit by the sun, the sky ambient and
// up to eight plume lights. Albedo and opacity come from the particle colour.
shader_type canvas_item;
#include "res://shaders/env.gdshaderinc"

uniform vec4 plumes[8]; // screen px (x, y), radius px, intensity (0 = unused)
uniform int plume_count = 0;

void fragment() {
	vec2 d = UV * 2.0 - 1.0;
	float rr = dot(d, d);
	float mask = texture(TEXTURE, UV).a;
	if (mask < 0.003) discard;
	// Billow normal of a soft sphere, screen frame (y down).
	vec3 n = normalize(vec3(d, sqrt(max(0.0, 1.0 - min(rr, 1.0))) + 0.35));
	vec2 sd = env_sun.zw;
	vec3 l = normalize(vec3(sd, 0.45));
	float ndl = max(dot(n, l), 0.0) * 0.75 + 0.25;
	// Self-shadowing: denser puffs keep a darker core on the side away from the sun.
	vec3 sun = env_sun_color.rgb * ndl;
	vec3 amb = env_ambient.rgb * (1.1 + 0.3 * (-n.y));
	vec3 light = sun * 0.9 + amb;
	vec2 frag = FRAGCOORD.xy;
	for (int i = 0; i < 8; i++) {
		if (i >= plume_count) break;
		vec4 p = plumes[i];
		vec2 to = p.xy - frag;
		float dist = length(to);
		float fall = p.w / (1.0 + (dist * dist) / (p.z * p.z));
		float face = max(dot(n, normalize(vec3(to / max(dist, 1.0), 0.6))), 0.0) * 0.7 + 0.3;
		light += vec3(1.0, 0.5, 0.2) * fall * face * 2.2;
	}
	COLOR = vec4(COLOR.rgb * light, COLOR.a * mask);
}
