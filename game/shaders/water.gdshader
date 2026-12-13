// Water where Simulation.SurfaceAt reports Depth > 0 (docs/visual.md §4). CPU strip between sea level and
// the seabed; UV.x = along-track metres (wrapped), UV.y = metres below sea level, UV2 unused.
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform float fade = 1.0;

varying vec2 px;
void vertex() { px = VERTEX; }

void fragment() {
	float alt, theta;
	env_geo(px, alt, theta);
	float mu = env_mu(theta);
	float s = UV.x, depth = max(UV.y, 0.0);
	float t = env_time.y;
	float wind = 0.4 + abs(env_weather.w) * 0.08;
	// Ripples along the surface: two scrolling noise octaves.
	float w1 = texture(noise, vec2(s / ENV_PERIOD * 400.0 + t * 0.02 * wind, 0.4)).r;
	float w2 = texture(noise, vec2(s / ENV_PERIOD * 1500.0 - t * 0.05 * wind, 0.8)).r;
	float ripple = (w1 * 0.6 + w2 * 0.4);
	vec3 sun = env_sunlight(0.0, mu);
	vec3 skyc = env_horizon(0.0, mu, 0.0);
	// Body colour by depth, lit from above.
	vec3 shallow = vec3(0.06, 0.28, 0.30), deepc = vec3(0.01, 0.06, 0.12);
	float dd = smoothstep(0.0, 60.0 * env_time.w, depth);
	vec3 body = mix(shallow, deepc, dd);
	vec3 light = env_ambient.rgb * 2.2 + sun * max(mu, 0.0) * 0.6;
	vec3 col = body * light * mix(1.0, 0.35, smoothstep(0.0, 25.0, depth));
	// Surface film: sky reflection (Fresnel at grazing view) and the sun's glitter path.
	float px_m = 1.0 / env_view.z;
	float surf = 1.0 - smoothstep(0.0, max(px_m * 6.0, 0.6), depth);
	float glint = pow(clamp(ripple * 1.3 - 0.25, 0.0, 1.0), 6.0) * smoothstep(-0.05, 0.3, mu);
	// The film reflects at least the ambient sky glow, so the surface stays visible at night (visual.md §2.4),
	// and a thin crisp line marks the waterline at any zoom.
	col = mix(col, max(skyc, env_ambient.rgb * 0.9) * (0.7 + 0.3 * ripple), surf * 0.75);
	col += env_ambient.rgb * 0.7 * (1.0 - smoothstep(0.0, px_m * 2.5, depth));
	col += sun * glint * surf * 3.0;
	// Light shafts under the surface when the sun is high.
	float shaft = texture(noise, vec2(s / ENV_PERIOD * 160.0 + depth * 0.004, t * 0.01)).r;
	col += sun * max(mu, 0.0) * smoothstep(0.55, 0.9, shaft) * (1.0 - dd) * 0.05;
	// Raindrops dimple the film.
	col *= 1.0 - env_weather.y * 0.15 * surf;
	float dist = abs(theta - env_cam.y) * env_planet.x;
	float aer = env_aerial(0.0, dist + 400.0);
	col = mix(skyc, col, aer);
	COLOR = vec4(col, fade * mix(0.92, 1.0, dd));
}
