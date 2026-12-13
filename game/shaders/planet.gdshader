// Planet disc seen from far away (docs/visual.md §4): a sphere viewed along its pole, so the disc's rim is the
// 2D world's equator. Land and sea come from the kernel's TerrainHeight sampled into `terrain` (planet-fixed
// longitude 0..2π); the rim is exactly the kernel profile, the interior sweeps the same profile with latitude.
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

uniform sampler2D terrain : filter_linear_mipmap, repeat_enable;   // R = TerrainHeight / Terrain, mipmapped
uniform sampler2D clouds : filter_linear_mipmap, repeat_enable;
uniform float rim_px = 6.0;

varying vec2 px;
void vertex() { px = VERTEX; }

float profile(float lon, float lod) {
	return textureLod(terrain, vec2(lon / (2.0 * ENV_PI), 0.5), lod).r;
}

// The rim (lat = 0) is exactly the kernel profile; it is the only surface the 2D world has. Inward the disc is
// a pole view with no physical counterpart, so the profile hands over within a thin band to a 2D continent field
// in planet-fixed coordinates: a few large, blocky continents and wide oceans with one clear coastline, not
// high-frequency noise. The heavily low-passed rim profile biases the field so coasts continue inward.
float height_at(float lon, float lat, vec2 p) {
	float w = smoothstep(0.0, 0.16, lat);
	float rim = profile(lon, 0.0);
	// Domain-warped low-frequency noise: ~4–6 continents across the disc.
	vec2 c = p * 0.42 + vec2(0.37, 0.61);
	vec2 warp = vec2(textureLod(clouds, c * 0.7 + vec2(0.5, 0.1), 0.0).r, textureLod(clouds, c * 0.7 + vec2(0.2, 0.7), 0.0).r) - 0.5;
	c += warp * 0.18;
	float n = textureLod(clouds, c, 1.5).r * 0.8 + textureLod(clouds, c * 2.1 + vec2(0.17, 0.83), 1.0).r * 0.2;
	float broad = profile(lon, 7.0);
	float field = (n - 0.56) * 4.5 + broad * 0.35 * (1.0 - smoothstep(0.1, 0.9, lat));
	return mix(rim, field, w);
}

void fragment() {
	vec2 q = (px - env_disc.xy) / env_disc.z;
	q.y = -q.y; // y up
	float r = length(q);
	float rim = max(env_planet.z / env_planet.x * 0.9, rim_px / env_disc.z);
	if (r > 1.0 + rim * 1.5) discard;
	vec2 dir = q / max(r, 1e-6);
	vec2 sun = vec2(sin(env_sun.x), cos(env_sun.x));
	float ndl_rim = dot(dir, sun);
	float globe = env_disc.w;
	vec4 outc;

	if (r > 1.0) {
		// Atmosphere rim: blue on the day side, orange-red where the terminator meets the limb.
		float hgt = (r - 1.0) / rim;
		float dens = exp(-hgt * 3.2);
		vec3 day = env_sky(hgt * env_planet.z * 0.4, 0.05, ndl_rim, 0.0) * 1.6;
		float term = exp(-pow(ndl_rim / 0.22, 2.0));
		vec3 col = day + vec3(1.0, 0.42, 0.16) * term * 0.55 * smoothstep(-0.35, 0.1, ndl_rim);
		outc = vec4(col * dens, clamp(dens * (0.25 + 0.75 * smoothstep(-0.3, 0.2, ndl_rim)), 0.0, 1.0) * globe);
	} else {
		float z = sqrt(max(0.0, 1.0 - r * r));
		vec3 n = vec3(dir * r, z);
		float lat = acos(clamp(r, 0.0, 1.0));
		float lon = atan(dir.x, dir.y) + env_cam.z;
		float ndl = dot(n.xy, sun);
		vec2 pf = r * vec2(sin(lon), cos(lon)); // planet-fixed disc position
		float hgt = height_at(lon, lat, pf);

		// Surface albedo
		vec3 col;
		bool water = hgt < 0.0;
		if (water) {
			float depth = clamp(-hgt, 0.0, 1.0);
			// A narrow shelf along the coast, then uniform deep ocean.
			col = mix(vec3(0.06, 0.26, 0.33), vec3(0.016, 0.075, 0.17), smoothstep(0.0, 0.18, depth));
		} else {
			// Broad climate zones (a very low-frequency field), not elevation speckle: forest, grassland, desert,
			// with bare rock only on the highest ground.
			float e = clamp(hgt, 0.0, 1.0);
			float dry = textureLod(clouds, pf * 0.3 + vec2(0.13, 0.47), 3.0).r;
			col = mix(vec3(0.13, 0.27, 0.11), vec3(0.27, 0.33, 0.15), smoothstep(0.35, 0.55, dry));
			col = mix(col, vec3(0.46, 0.39, 0.25), smoothstep(0.58, 0.72, dry));
			col = mix(col, vec3(0.40, 0.38, 0.36), smoothstep(0.85, 1.0, e) * 0.7);
		}

		// Sunlight: colour from the air column at the surface, so the terminator warms.
		vec3 sunl = env_sunlight(0.0, ndl);
		vec3 lit = col * (sunl * max(ndl, 0.0) + vec3(0.01, 0.012, 0.02));

		// Ocean glint: a small, soft sun reflection (below the bloom threshold) where the sea faces it.
		if (water) {
			vec3 hv = normalize(vec3(sun, 0.0) + vec3(0.0, 0.0, 1.0));
			float nh = max(dot(n, hv), 0.0);
			// Kept away from the limb, where a grazing glint read as a stray white dot.
			lit += sunl * (pow(nh, 90.0) * 0.07 + pow(nh, 16.0) * 0.012) * step(0.0, ndl) * smoothstep(0.2, 0.5, z);
		}

		// Clouds rotating with the planet, drifting a little faster.
		float drift = env_time.x * 2e-6;
		vec2 cuv = vec2((lon + drift) / (2.0 * ENV_PI) * 3.0, lat / ENV_PI * 2.0);
		float cn = texture(clouds, cuv).r * 0.7 + texture(clouds, cuv * 3.1 + 0.3).r * 0.3;
		float cov = max(0.35, env_cloud.x * 0.8);
		float cl = smoothstep(1.0 - cov, 1.0 - cov + 0.3, cn);
		vec3 ccol = sunl * max(ndl, 0.0) * 1.05 + vec3(0.02, 0.025, 0.035);
		lit = mix(lit, ccol, cl * 0.92);

		// Limb haze (aerial perspective toward the rim) and the cross-section colour used when close in.
		float fres = pow(1.0 - z, 3.0);
		vec3 haze = env_sky(0.0, 0.05, ndl_rim, 0.0) * 1.3;
		lit = mix(lit, haze, fres * 0.85 * smoothstep(-0.25, 0.1, ndl_rim));

		vec3 section = vec3(0.17, 0.15, 0.15) * (env_ambient.rgb * 2.0 + max(ndl_rim, 0.0) * env_luma(sunl) * 0.25);
		outc = vec4(mix(section, lit, globe), 1.0);
	}
	COLOR = outc;
}
