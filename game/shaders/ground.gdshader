// Near terrain cross-section (docs/visual.md §4). Drawn as a CPU strip from Simulation.SurfaceAt samples;
// UV.x = along-track metres (wrapped by ENV_PERIOD), UV.y = metres below the local surface.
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
	float k = env_time.w;
	float n1 = texture(noise, vec2(s / ENV_PERIOD * 40.0, depth / 90.0)).r;
	float n2 = texture(noise, vec2(s / ENV_PERIOD * 320.0, depth / 6.0)).r;
	// Strata: grass, soil, banded rock, deep rock. Boundaries wobble with noise.
	float d = depth + (n1 - 0.5) * 6.0;
	vec3 grass = mix(vec3(0.20, 0.33, 0.13), vec3(0.30, 0.42, 0.17), n2);
	vec3 soil = mix(vec3(0.33, 0.24, 0.15), vec3(0.42, 0.31, 0.19), n2);
	float band = sin(d * 0.045 + n1 * 3.0) * 0.5 + 0.5;
	vec3 rock = mix(vec3(0.27, 0.25, 0.24), vec3(0.36, 0.32, 0.28), band) * (0.85 + 0.3 * n2);
	vec3 deep = vec3(0.13, 0.12, 0.12);
	vec3 col = mix(grass, soil, smoothstep(0.6, 1.6, d));
	col = mix(col, rock, smoothstep(4.0, 12.0, d));
	col = mix(col, deep, smoothstep(250.0 * k, 1600.0 * k, d));
	// Light: the surface layer faces the sky and the sun; deeper is a cut face lit only by ambient.
	vec3 sun = env_sunlight(max(alt, 0.0), mu) * max(mu, 0.0);
	float top = 1.0 - smoothstep(0.0, 3.0, depth);
	vec3 light = env_ambient.rgb * 1.6 + sun * mix(0.5, 1.0, top);
	light *= mix(1.0, 0.55, smoothstep(2.0, 60.0, depth));
	// Wet ground shines a little under rain.
	col *= 1.0 - 0.25 * env_weather.y * top;
	col = col * light + sun * top * env_weather.y * 0.08;
	// Aerial perspective across the visible arc, and fog near the ground.
	float dist = abs(theta - env_cam.y) * env_planet.x;
	float aer = env_aerial(max(alt, 0.0), dist + 400.0);
	col = mix(env_horizon(max(alt, 0.0), mu, 0.0), col, aer);
	COLOR = vec4(col, fade);
}
