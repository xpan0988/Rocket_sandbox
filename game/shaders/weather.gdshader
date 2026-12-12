// Screen-space weather overlay (docs/visual.md §5): rain streaks under the cloud base, ground fog,
// and the lightning flash. Reads only the shared environment.
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

uniform float fade = 1.0;

varying vec2 px;
void vertex() { px = VERTEX; }

float rain_layer(vec2 p, float scale, float speed, float slant) {
	vec2 q = p / scale;
	q.x += q.y * slant;
	q.y -= env_time.y * speed;
	vec2 cell = floor(vec2(q.x * 1.0, q.y * 0.05));
	float h = env_hash(cell);
	float x = fract(q.x) - 0.5 - (h - 0.5) * 0.6;
	float y = fract(q.y * 0.05 + h);
	float streak = smoothstep(0.035, 0.0, abs(x)) * smoothstep(0.0, 0.15, y) * smoothstep(0.55, 0.15, y);
	return streak * step(0.55, h);
}

void fragment() {
	float alt, theta;
	env_geo(px, alt, theta);
	float mu = env_mu(theta);
	vec3 col = vec3(0.0);
	float a = 0.0;
	// Rain: only below the cloud base, fading with camera altitude.
	float rain = env_weather.y * (1.0 - smoothstep(env_cloud.y * 0.9, env_cloud.y, alt)) * (1.0 - env_disc.w);
	if (rain > 0.01) {
		float slant = clamp(env_weather.w * 0.02, -0.5, 0.5);
		float r = rain_layer(px, 9.0, 3.0, slant) * 0.55 + rain_layer(px + 37.0, 5.0, 4.4, slant * 1.2) * 0.35;
		vec3 lit = env_horizon(max(alt, 0.0), mu, 0.0) * 1.2 + env_ambient.rgb;
		col += lit * r;
		a += r * rain * 0.5;
	}
	// Ground fog: a soft layer hugging the surface.
	float fog = env_cloud.w * exp(-max(alt, 0.0) / (220.0 * env_time.w)) * (1.0 - env_disc.w);
	if (fog > 0.003) {
		vec3 fc = env_horizon(max(alt, 0.0), mu, 0.0) * 1.05 + env_ambient.rgb * 0.5;
		col = mix(col, fc, fog);
		a = max(a, fog * 0.85);
	}
	// Lightning flash brightens everything slightly.
	a = max(a, env_weather.z * 0.18 * (1.0 - env_disc.w));
	col += vec3(0.8, 0.85, 1.0) * env_weather.z * 0.4;
	COLOR = vec4(col, clamp(a, 0.0, 1.0) * fade);
}
