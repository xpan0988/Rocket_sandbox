// Full-screen sky: approximate Rayleigh + Mie scattering, warm sunrise and sunset, sun disc,
// the planet's shadow on the upper air, overcast greying and stars (docs/visual.md §4).
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

varying vec2 px;

void vertex() { px = VERTEX; }

vec3 stars(vec2 p) {
	// Stars are fixed in the inertial frame: rotate the screen offset by the view's up angle.
	float c = cos(env_view.w), s = sin(env_view.w);
	vec2 o = p - env_view.xy;
	vec2 q = vec2(c * o.x + s * o.y, -s * o.x + c * o.y) / 3.2;
	vec3 col = vec3(0.0);
	for (int layer = 0; layer < 2; layer++) {
		float cell = layer == 0 ? 14.0 : 31.0;
		vec2 g = floor(q / cell);
		vec2 f = fract(q / cell);
		float h = env_hash(g + float(layer) * 17.0);
		if (h > (layer == 0 ? 0.93 : 0.8)) {
			vec2 at = vec2(env_hash(g + 3.1), env_hash(g + 7.7)) * 0.8 + 0.1;
			float d = length((f - at) * cell);
			float size = layer == 0 ? 0.55 : 0.9 + 0.8 * pow(env_hash(g + 1.3), 4.0);
			float b = exp(-d * d / (size * size)) * (layer == 0 ? 0.6 : 1.6) * (0.4 + 0.6 * env_hash(g + 9.1));
			vec3 tint = mix(vec3(0.75, 0.85, 1.0), vec3(1.0, 0.85, 0.7), env_hash(g + 4.4));
			col += tint * b;
		}
	}
	return col;
}

void fragment() {
	float alt, theta;
	env_geo(px, alt, theta);
	float h = max(alt, 0.0);
	float mu_s = env_mu(theta);

	// A side-on backdrop: points above the screen centre are seen looking further up.
	float up = clamp((env_view.y - px.y) / max(env_view.y, 1.0), -0.3, 1.2);
	float mu_v = clamp(0.035 + 0.5 * up, 0.015, 0.9);

	// Sun disc on a virtual dome around the screen centre, in the sun's screen direction.
	vec2 sun_dir = normalize(env_sun.zw + vec2(1e-5));
	float dome = env_view.y * 0.78;
	vec2 sun_px = env_view.xy + sun_dir * dome;
	float ang = length(px - sun_px) / dome; // ~radians on the dome
	float cos_sun = cos(clamp(ang, 0.0, ENV_PI));

	vec3 sky = env_sky(h, mu_v, mu_s, cos_sun);

	// Overcast: below and inside the deck the sky turns a flat grey lit by what the clouds let through.
	float cover = env_cloud.x;
	float below = 1.0 - smoothstep(env_cloud.y, env_cloud.y + env_cloud.z, h);
	vec3 day = env_sunlight(env_cloud.y + env_cloud.z, mu_s);
	vec3 grey = vec3(0.55, 0.58, 0.62) * env_luma(day) * (0.35 + 0.4 * (1.0 - cover)) + vec3(0.01, 0.012, 0.02);
	sky = mix(sky, grey, below * smoothstep(0.45, 1.0, cover) * 0.9);

	// Fog thickens the low sky toward a soft white.
	float fog = env_cloud.w * env_rho(h) * (1.0 - smoothstep(0.0, 0.6, up));
	sky = mix(sky, env_horizon(h, mu_s, cos_sun) * 1.1 + vec3(0.02), clamp(fog, 0.0, 0.9));

	// Sun disc and halo, blocked when the planet stands between camera and sun.
	float cam_mu = cos(env_sun.x - env_cam.y);
	vec3 sun_light = env_sunlight(env_cam.x, cam_mu);
	float disc = smoothstep(0.022, 0.016, ang);
	float halo = exp(-ang * 9.0) * 0.6 + exp(-ang * 30.0) * 1.2;
	float clouded = mix(1.0, 0.15, below * cover);
	sky += sun_light * (disc * 60.0 + halo) * clouded;

	float dark = clamp(1.0 - env_luma(sky) * 9.0, 0.0, 1.0);
	sky += stars(px) * dark * (1.0 - below * cover);

	// Lightning lights the whole sky through the clouds.
	sky += vec3(0.6, 0.65, 0.85) * env_weather.z * below * 0.6;

	COLOR = vec4(sky, 1.0);
}
