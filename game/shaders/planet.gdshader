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
// a pole view with no physical counterpart, so the profile (low-passed, gently warped) hands over to a 2D
// continent field in planet-fixed coordinates. A 1D profile swept by 2D noise draws contour rings; this does not.
float height_at(float lon, float lat, vec2 p) {
	float w = smoothstep(0.02, 0.4, lat);
	float warp = w * 0.35 * (textureLod(clouds, vec2(lon / (2.0 * ENV_PI) * 2.0, lat * 0.4), 2.0).r - 0.5);
	float rim = profile(lon + warp, w * 5.0);
	vec2 c = p * 0.85 + vec2(0.37, 0.61);
	float n = textureLod(clouds, c, 0.0).r * 0.5 + textureLod(clouds, c * 2.3 + vec2(0.17, 0.83), 0.0).r * 0.3
		+ textureLod(clouds, c * 5.7 + vec2(0.71, 0.29), 0.0).r * 0.2;
	float field = (n - 0.5) * 3.2;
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
			col = mix(vec3(0.07, 0.32, 0.38), vec3(0.015, 0.09, 0.2), smoothstep(0.0, 0.5, depth));
		} else {
			float e = clamp(hgt, 0.0, 1.0);
			col = mix(vec3(0.16, 0.30, 0.12), vec3(0.36, 0.31, 0.20), smoothstep(0.25, 0.7, e));
			col = mix(col, vec3(0.42, 0.40, 0.38), smoothstep(0.75, 0.95, e));
			col = mix(col, vec3(0.55, 0.50, 0.36), smoothstep(0.02, 0.0, e) * 0.6); // beaches
		}

		// Sunlight: colour from the air column at the surface, so the terminator warms.
		vec3 sunl = env_sunlight(0.0, ndl);
		vec3 lit = col * (sunl * max(ndl, 0.0) + vec3(0.01, 0.012, 0.02));

		// Ocean glint
		if (water) {
			vec3 hv = normalize(vec3(sun, 0.0) + vec3(0.0, 0.0, 1.0));
			float nh = max(dot(n, hv), 0.0);
			lit += sunl * (pow(nh, 220.0) * 1.2 + pow(nh, 30.0) * 0.05) * step(0.0, ndl);
		}

		// City lights on the night side, on land, in clusters.
		if (!water) {
			// Small soft points, clustered along coasts, scaled to stay sub-pixel-ish on screen.
			vec2 cq = vec2(lon * 140.0, lat * 140.0);
			vec2 cell = floor(cq);
			vec2 at = vec2(env_hash(cell + 1.7), env_hash(cell + 5.3));
			float d = length(fract(cq) - at);
			float city = smoothstep(0.18, 0.0, d) * step(0.72, env_hash(cell));
			float coast = 1.0 - smoothstep(0.0, 0.35, hgt);
			float lights = city * (0.35 + 0.65 * coast) * smoothstep(0.6, 0.0, lat);
			lit += vec3(1.0, 0.72, 0.42) * lights * 1.2 * smoothstep(0.0, -0.18, ndl);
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
