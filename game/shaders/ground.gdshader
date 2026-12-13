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
	float n3 = texture(noise, vec2(s, depth) / 2.5).r; // close-up grain (isotropic, ~0.3 m): pebbles, roots
	// Strata, top down: turf, dark topsoil, pale clay, gravel, then banded sedimentary rock and deep basement.
	// Boundaries wobble with the along-track noise; each layer is a little darker than the one above it.
	float d = depth + (n1 - 0.5) * 3.0 + (n2 - 0.5) * 0.6;
	vec3 grass = mix(vec3(0.20, 0.33, 0.13), vec3(0.31, 0.43, 0.17), n2);
	vec3 topsoil = mix(vec3(0.25, 0.18, 0.12), vec3(0.31, 0.22, 0.14), n3);
	vec3 clay = mix(vec3(0.42, 0.33, 0.22), vec3(0.48, 0.38, 0.25), n2);
	vec3 gravel = mix(vec3(0.33, 0.31, 0.28), vec3(0.47, 0.44, 0.40), step(0.62, n3));
	float band = sin(d * 0.35 + n1 * 4.0) * 0.5 + 0.5;
	vec3 rock = mix(vec3(0.30, 0.27, 0.25), vec3(0.40, 0.35, 0.29), band) * (0.85 + 0.3 * n2);
	vec3 deep = vec3(0.15, 0.14, 0.14);
	vec3 col = mix(grass, topsoil, smoothstep(0.25, 0.45, d));
	col = mix(col, clay, smoothstep(1.4, 1.8, d));
	col = mix(col, gravel, smoothstep(3.6, 4.0, d));
	col = mix(col, rock, smoothstep(6.5, 7.5, d));
	col = mix(col, deep, smoothstep(250.0 * k, 1600.0 * k, d));
	// Pebbles and specks in the soil layers, thin dark seams between layers.
	col *= 1.0 - 0.18 * smoothstep(0.7, 0.9, n3) * smoothstep(0.4, 1.0, d) * (1.0 - smoothstep(6.0, 8.0, d));
	float seam = 0.0;
	for (int i = 0; i < 4; i++) {
		float z = i == 0 ? 0.35 : i == 1 ? 1.6 : i == 2 ? 3.8 : 7.0;
		seam = max(seam, 1.0 - smoothstep(0.0, 0.08, abs(d - z)));
	}
	col *= 1.0 - 0.3 * seam;
	// A bright, ragged turf edge on top.
	col = mix(col, grass * 1.25, (1.0 - smoothstep(0.0, 0.12 + 0.1 * n3, depth)) * 0.6);
	// Light: the surface layer faces the sky and the sun; deeper is a cut face lit only by ambient.
	vec3 sun = env_sunlight(max(alt, 0.0), mu) * max(mu, 0.0);
	float top = 1.0 - smoothstep(0.0, 3.0, depth);
	// The surface layer also sees the whole sky: at night that keeps the terrain outline readable.
	vec3 light = env_ambient.rgb * (1.6 + 1.4 * top) + sun * mix(0.5, 1.0, top);
	// The cut face darkens with depth (less sky reaches into it), strongly over the first tens of metres.
	light *= mix(1.0, 0.32, smoothstep(0.5, 40.0, depth));
	// Wet ground shines a little under rain.
	col *= 1.0 - 0.25 * env_weather.y * top;
	col = col * light + sun * top * env_weather.y * 0.08;
	// Aerial perspective across the visible arc, and fog near the ground.
	float dist = abs(theta - env_cam.y) * env_planet.x;
	float aer = env_aerial(max(alt, 0.0), dist + 400.0);
	col = mix(env_horizon(max(alt, 0.0), mu, 0.0), col, aer);
	COLOR = vec4(col, fade);
}
