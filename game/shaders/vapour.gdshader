// Transonic condensation collar (docs/visual.md §6): the "vapour cone" that forms where the flow expands around the
// vehicle's widest station just below Mach 1 and the shock behind it recompresses. Seen side-on it is a shell of
// fog with a sharp leading face at the shock, densest toward the outer surface, streaked along the flow and
// fading aft in ragged threads. Lit by the sun and the sky, never emissive.
// UV.x: distance aft of the shock station in vehicle radii. UV.y: distance across the axis in vehicle radii.
// COLOR.a: strength (0..1). COLOR.r: per-vehicle seed.
shader_type canvas_item;
render_mode unshaded;
#include "res://shaders/env.gdshaderinc"

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;

void fragment() {
	float strength = COLOR.a, seed = COLOR.r;
	float x = UV.x, y = UV.y, r = abs(y);
	float tm = TIME;

	// The shock face wobbles a little; the shell opens aft.
	float wobble = (texture(noise, vec2(y * 0.35 + seed, tm * 0.9)).r - 0.5) * 0.22;
	float xs = x - wobble;
	float shell = 1.05 + 0.85 * pow(max(xs, 0.0), 0.75);
	float s = r / shell;

	float front = smoothstep(-0.04, 0.06, xs);
	float inside = 1.0 - smoothstep(0.86, 1.0, s);
	float profile = mix(0.35, 1.0, smoothstep(0.2, 0.95, s));
	// Streaks along the flow, drifting aft; ragged decay downstream.
	float streak = texture(noise, vec2(xs * 0.1 - tm * 1.6, y * 0.6 + seed * 3.1)).r;
	float fineS = texture(noise, vec2(xs * 0.3 - tm * 2.4, y * 1.4 + seed)).r;
	float decay = smoothstep(0.0, 0.35, exp(-xs / 1.1) + (streak - 0.5) * 0.45 - 0.08);
	float dens = front * inside * profile * decay * (0.55 + 0.6 * streak) * (0.9 + 0.2 * fineS);
	// The shock rim: a thin brighter, denser line on the leading face.
	float rim = exp(-pow(xs / 0.05, 2.0)) * inside * smoothstep(0.1, 0.9, s) * 0.8;
	float alpha = clamp((dens * 2.2 + rim * 1.6) * strength, 0.0, 0.9);
	if (alpha < 0.003) discard;

	// Lighting: fine droplets scatter forward, so the side toward the sun is a little brighter.
	vec2 sd = env_sun.zw;
	float toward = clamp(dot(normalize(vec2(UV.y, -UV.x) + vec2(1e-4)), sd) * 0.5 + 0.5, 0.0, 1.0);
	vec3 col = env_sun_color.rgb * (0.65 + 0.35 * toward) + env_ambient.rgb * 1.5;
	col = min(col, vec3(1.0));
	COLOR = vec4(col, alpha);
}
