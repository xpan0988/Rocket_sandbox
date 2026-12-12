// Part surfaces (docs/visual.md §6 "hull"). Geometry comes from PartArt in part-local metres through a
// per-part transform, so NORMAL is written in part space and Godot rotates it with the part.
// UV.x: position across the body, -1..1 (cylinder coordinate). UV.y: along metres + 500 + 1000 × material.
// UV.y < 100 marks ordinary canvas drawing (UI, outlines): passed through unlit.
// Ambient comes from the environment (or `studio_ambient` in the workshop); the sun and plume lights add
// through light(), so the side away from every light keeps only the sky's ambient.
shader_type canvas_item;
#include "res://shaders/env.gdshaderinc"

uniform vec4 studio_ambient = vec4(0.0); // a > 0: workshop lighting instead of the flight environment

varying vec3 v_alb;
varying float v_spec;
varying float v_shin;
varying float v_raw;
varying float v_wrap;

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = env_hash(i), b = env_hash(i + vec2(1.0, 0.0));
	float c = env_hash(i + vec2(0.0, 1.0)), d = env_hash(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void fragment() {
	v_raw = 0.0;
	if (UV.y < 100.0) {
		v_raw = 1.0;
		v_alb = COLOR.rgb; v_spec = 0.0; v_shin = 1.0; v_wrap = 0.0;
	} else {
		float mat = floor(UV.y / 1000.0);
		float along = UV.y - mat * 1000.0 - 500.0;
		float u = clamp(UV.x, -1.0, 1.0);
		// Fade sub-pixel detail out instead of letting it alias.
		float px = max(fwidth(along), 1e-4);
		float detail = clamp(1.5 - px * 12.0, 0.0, 1.0);

		vec3 n = vec3(0.0, u, sqrt(max(0.0, 1.0 - u * u)));
		vec3 alb = COLOR.rgb;
		float spec = 0.08, shin = 14.0, wrap = 0.0;

		if (mat < 0.5) { // paint: panel lines, a weld seam, soot and wear streaks
			float pl = abs(fract(along / 1.25 + 0.5) - 0.5) * 1.25;
			float groove = (1.0 - smoothstep(0.0, 0.03, pl)) * detail;
			alb *= 1.0 - 0.18 * groove;
			n.x += groove * 0.35 * sign(fract(along / 1.25 + 0.5) - 0.5);
			float weld = (1.0 - smoothstep(0.0, 0.025, abs(u - 0.42))) * detail;
			alb *= 1.0 - 0.1 * weld;
			float streak = vnoise(vec2(u * 14.0, along * 0.35)) * vnoise(vec2(u * 31.0 + 7.0, along * 0.8));
			alb *= 1.0 - 0.16 * streak * detail;
			alb *= 0.96 + 0.06 * vnoise(vec2(u * 6.0, along * 2.0));
			spec = 0.22; shin = 22.0;
		} else if (mat < 1.5 || (mat > 8.5 && mat < 9.5)) { // metal and tubes: brushed, sharper highlights
			alb *= 0.88 + 0.14 * vnoise(vec2(u * 3.0, along * 40.0)) * detail + 0.06;
			spec = 0.7; shin = 46.0;
		} else if (mat < 2.5) { // copper bell: warm, polished, heat-tinted bands
			float band = vnoise(vec2(0.0, along * 6.0));
			alb = mix(alb, alb * vec3(0.75, 0.62, 0.8), band * 0.4 * detail);
			spec = 1.0; shin = 60.0;
		} else if (mat < 3.5) { // ablative: mottled char, no shine
			float m = vnoise(vec2(u * 9.0, along * 9.0)) * 0.6 + vnoise(vec2(u * 31.0, along * 27.0)) * 0.4;
			alb *= 0.7 + 0.55 * m;
			n.xy += (vec2(vnoise(vec2(u * 20.0, along * 20.0)), vnoise(vec2(along * 20.0, u * 20.0))) - 0.5) * 0.5 * detail;
			spec = 0.0; shin = 4.0;
		} else if (mat < 4.5) { // fabric: soft, light bleeds round the edge
			n = normalize(vec3(n.x, n.y * 0.6, n.z + 0.4));
			alb *= 0.93 + 0.07 * vnoise(vec2(u * 18.0, along * 3.0));
			spec = 0.03; shin = 6.0; wrap = 0.5;
		} else if (mat < 5.5) { // glass window: dark with a sky reflection and a hard glint
			spec = 2.0; shin = 140.0;
			alb += env_ambient.rgb * 0.15;
		} else if (mat < 6.5) { // hazard stripes on separators
			float s = step(0.5, fract(along * 2.2 + u * 0.9));
			alb = mix(alb, vec3(0.08, 0.08, 0.09), s);
			spec = 0.15; shin = 18.0;
		} else if (mat < 7.5) { // frost over cryogenic propellant
			float f = vnoise(vec2(u * 6.0, along * 3.0)) * 0.7 + vnoise(vec2(u * 18.0, along * 9.0)) * 0.3;
			alb *= 0.95 + 0.07 * f;
			n.xy += (f - 0.5) * 0.15 * detail;
			spec = 0.1; shin = 10.0;
		} else { // dark inner surfaces, rubber
			spec = 0.05; shin = 8.0;
		}
		n = normalize(n);
		NORMAL = n;
		v_alb = alb; v_spec = spec; v_shin = shin; v_wrap = wrap;

		// Ambient: sky from above the hull face, a dimmer ground bounce below, a touch of fresnel.
		vec3 amb = studio_ambient.a > 0.0 ? studio_ambient.rgb : env_ambient.rgb;
		float sky = 0.55 + 0.45 * n.z;
		vec3 col = alb * amb * sky;
		col += amb * 0.08 * pow(1.0 - n.z, 3.0) * (0.3 + spec);
		COLOR = vec4(col, COLOR.a);
	}
}

void light() {
	if (v_raw > 0.5) {
		LIGHT = vec4(0.0);
	} else {
		vec3 l = normalize(LIGHT_DIRECTION);
		float ndl = dot(NORMAL, l);
		float diff = max((ndl + v_wrap) / (1.0 + v_wrap), 0.0);
		vec3 h = normalize(l + vec3(0.0, 0.0, 1.0));
		float sp = pow(max(dot(NORMAL, h), 0.0), v_shin) * v_spec * step(0.0, ndl) * (v_shin + 8.0) / 40.0;
		vec3 lc = LIGHT_COLOR.rgb * LIGHT_ENERGY;
		LIGHT = vec4(lc * (v_alb * diff + vec3(sp)), LIGHT_COLOR.a);
	}
}
