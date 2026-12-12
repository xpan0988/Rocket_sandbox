// Exhaust plume (docs/visual.md §6 "plume"). One strip per firing engine, drawn by PlumeLayer.
// UV.x: distance from the nozzle exit in exit radii. UV.y: distance across the axis in exit radii.
// COLOR: r = throttle power, g = ambient / sea-level pressure, b = kind (0 liquid, 1 solid), a = length / 64 (exit radii).
// Output is HDR and additive, so the hot core blooms; colour is physical-ish: kerosene-orange at sea level,
// faint blue-violet and wide in vacuum, a white-yellow solid motor flame with dense particulate.
shader_type canvas_item;
render_mode blend_add, unshaded;

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform float seed = 0.0;

void fragment() {
	float power = COLOR.r, ratio = clamp(COLOR.g, 0.0, 1.0), solid = COLOR.b;
	float L = COLOR.a * 64.0;
	float a = UV.x, r = abs(UV.y);
	float t = clamp(a / L, 0.0, 1.0);
	float thin = 1.0 - ratio;
	float tm = TIME * 1.0;

	// Turbulence scrolling away from the nozzle (faster than the eye can follow, so it reads as flicker).
	vec2 q = vec2(a * 0.11 - tm * 6.5 + seed, UV.y * 0.22 + seed * 0.37);
	float n = texture(noise, q).r * 0.6 + texture(noise, q * 2.7 + vec2(-tm * 3.0, 0.31)).r * 0.4;

	// Envelope: slight necking at sea level (over-expanded), opening into a wide bell in thin air.
	float w = 1.0 - 0.22 * ratio * sin(min(a / 3.0, 3.14159))
		+ thin * (0.8 + 4.5 * thin) * pow(t, 0.55)
		+ 0.35 * t;
	w *= 0.92 + 0.16 * n;
	float body = 1.0 - smoothstep(0.55 * w, 1.05 * w, r);
	float fade = 1.0 - smoothstep(0.25, 1.0, t + (n - 0.5) * 0.3);

	// Hot core: short, white, narrows downstream.
	float core = exp(-r * r / (0.14 + 0.08 * t)) * exp(-a * (0.55 - 0.25 * solid));

	// Shock diamonds: repeated expansion cells in dense air, fading downstream.
	float cell = 2.4 * (0.55 + 0.45 * ratio);
	float ph = a / cell;
	float k = abs(fract(ph) - 0.5);
	float diamond = smoothstep(0.1, 0.0, r - (0.5 - k) * 0.85) * exp(-ph * 0.33) * smoothstep(0.25, 0.75, ratio) * step(0.3, ph);

	vec3 liquid = mix(vec3(1.0, 0.45, 0.14), vec3(0.45, 0.38, 1.0), smoothstep(0.4, 0.95, thin));
	vec3 hot = mix(vec3(1.0, 0.9, 0.7), vec3(0.85, 0.8, 1.0), smoothstep(0.5, 1.0, thin));
	vec3 bodyCol = mix(liquid, vec3(1.0, 0.62, 0.28), solid);
	float bodyI = mix(1.7, 2.6, solid) * (1.0 - 0.75 * smoothstep(0.5, 1.0, thin) * (1.0 - solid));
	vec3 col = bodyCol * body * fade * bodyI * (0.55 + 0.45 * n);
	col += hot * core * mix(2.2, 3.5, solid);
	col += vec3(1.0, 0.92, 0.75) * diamond * 2.2;
	col *= power;
	COLOR = vec4(col, 1.0);
}
