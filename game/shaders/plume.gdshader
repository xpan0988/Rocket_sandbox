// Exhaust plume (docs/visual.md §6 "plume"). One strip per firing engine, drawn by PlumeLayer.
// UV.x: distance from the nozzle exit in exit radii. UV.y: distance across the axis in exit radii.
// COLOR: r = throttle power, g = ambient / sea-level pressure, b = kind + 0.49 × seed (kind 0 liquid, 1 solid),
// a = length / 64 (exit radii).
// Structure, from the nozzle down: a white potential core whose length grows with ambient pressure; in dense air a
// Mach disk and a train of shock diamonds; a turbulent shear layer whose edge grows ragged downstream, where
// fuel-rich kerosene exhaust afterburns orange with the air; a tail that breaks into tongues. In thin air the jet
// opens into a wide, faint bell. Solid motors are brighter and whiter with glittering particulate.
// Output is HDR and additive, so only the hot parts bloom.
shader_type canvas_item;
render_mode blend_add, unshaded;

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;

float hash(float x) { return fract(sin(x * 91.345) * 47453.5453); }

void fragment() {
	float power = COLOR.r, ratio = clamp(COLOR.g, 0.0, 1.0);
	float solid = step(0.999, COLOR.b);
	float seed = fract(COLOR.b) * 2.04;
	float L = COLOR.a * 64.0;
	float a = UV.x, y = UV.y, r = abs(y);
	float t = clamp(a / L, 0.0, 1.0);
	float thin = 1.0 - ratio;
	float vac = smoothstep(0.75, 0.99, thin);
	float tm = TIME;

	// Turbulence: domain-warped noise advected away from the nozzle, faster near the core.
	vec2 q = vec2(a * 0.2 - tm * (7.0 + 4.0 * exp(-r)), y * 0.55) + vec2(seed * 3.7, seed * 1.3);
	vec2 warp = vec2(texture(noise, q * 0.45 + vec2(0.0, tm * 0.25)).r, texture(noise, q * 0.45 + vec2(0.43, -tm * 0.2)).r) - 0.5;
	float n = texture(noise, q + warp * 0.7).r * 0.62 + texture(noise, q * 2.3 + warp).r * 0.38;
	float fine = texture(noise, q * 5.1 + warp * 1.4 + vec2(-tm * 2.0, 0.0)).r;

	// Envelope: slight necking at sea level (over-expanded), opening into a wide bell in thin air.
	float w = 1.0 - 0.22 * ratio * sin(min(a / 3.0, 3.14159))
		+ thin * (0.8 + 4.5 * thin) * pow(t, 0.55)
		+ 0.35 * t;
	// Shear layer: the edge is displaced by eddies that grow downstream.
	float rr = r / w + (n - 0.5) * (0.18 + 0.85 * t) + (fine - 0.5) * 0.12 * t;
	// Dense air: a defined jet edge. Vacuum: no edge at all, density falls off smoothly from the axis.
	float body = (1.0 - smoothstep(mix(0.5, 0.0, vac), 1.0, rr)) * mix(1.0, exp(-rr * rr * 2.2), vac);
	// Tail break-up into tongues rather than a smooth fade.
	float tail = smoothstep(0.0, 0.22, (1.0 - t) * 1.15 + (n - 0.5) * 0.7 + (fine - 0.5) * 0.3 - 0.12);

	// Potential core: long and bright in dense air, short in vacuum; longer for solids.
	float coreLen = mix(2.5, 8.0, ratio) * (1.0 + 0.4 * solid);
	float coreW = 0.4 * (1.0 - 0.45 * min(a / coreLen, 1.0)) + 0.05;
	float core = exp(-pow(r / coreW, 2.0)) * exp(-a / coreLen);

	// Mach disk and shock diamonds in dense air (strong for liquid engines, faint in particle-laden solid flames).
	float cell = 2.6 * (0.5 + 0.5 * ratio);
	float ph = a / cell;
	float k = abs(fract(ph) - 0.5);
	float diamond = smoothstep(0.08, 0.0, r - (0.5 - k) * 0.9);
	float disk = exp(-pow((fract(ph) - 0.08) / 0.07, 2.0)) * (1.0 - smoothstep(0.32, 0.5, r));
	float shocks = (diamond * 0.6 + disk * 1.3) * exp(-ph * 0.3) * smoothstep(0.35, 0.8, ratio) * step(0.55, ph) * (1.0 - 0.7 * solid);

	// Afterburning: kerosene's fuel-rich exhaust burns with the air in the mixing layer.
	float mixing = smoothstep(0.25, 0.85, rr) * (1.0 - smoothstep(0.85, 1.1, rr));
	float afterburn = (1.0 - solid) * ratio * mixing * smoothstep(0.04, 0.3, t) * (0.4 + 1.1 * n);

	// Solid motors: glittering aluminium particulate through the whole flame.
	float glitter = solid * smoothstep(0.72, 0.86, fine) * body * (1.0 - t);

	vec3 coreCol = mix(mix(vec3(1.0, 0.93, 0.8), vec3(0.85, 0.82, 1.0), vac), vec3(1.0, 0.97, 0.9), solid);
	vec3 bodyCol = mix(mix(vec3(1.0, 0.58, 0.2), vec3(0.5, 0.42, 0.95), vac), vec3(1.0, 0.8, 0.5), solid);
	// Kept below the core so the core, the shock train and the turbulence read through the bloom.
	float bodyI = mix(0.85, 1.5, solid) * mix(1.0, mix(0.3, 0.45, solid), vac);

	vec3 col = bodyCol * body * tail * bodyI * (0.3 + 1.0 * n) * (0.85 + 0.3 * fine);
	col += vec3(1.0, 0.36, 0.08) * afterburn * tail * 1.4;
	col += coreCol * core * mix(2.6, 4.0, solid) * mix(1.0, 0.5, vac);
	col += vec3(1.0, 0.94, 0.8) * shocks * 3.0;
	col += vec3(1.0, 0.95, 0.85) * glitter * 3.0;
	// Flicker: combustion instability, a few percent per frame.
	col *= power * (0.93 + 0.07 * hash(floor(tm * 30.0) + seed * 17.0));
	COLOR = vec4(col, 1.0);
}
