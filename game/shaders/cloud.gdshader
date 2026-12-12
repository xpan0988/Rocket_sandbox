// Cloud deck in side view (docs/visual.md §4–5). One shader for the layer behind the vessels and the thinner
// layer in front of them. Density comes from seamless noise in (along-track metres, altitude); light is marched
// toward the sun for self-shadowing; silver edges when the sun is low. Everything follows env_cloud.
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform bool front = false;
uniform float fade = 1.0;

varying vec2 px;
void vertex() { px = VERTEX; }

float density(float s, float alt) {
	float base = env_cloud.y, thick = env_cloud.z;
	float k = env_time.w;
	float u = s / ENV_PERIOD;
	// Tops billow, bases are flatter.
	float tops = texture(noise, vec2(u * 6.0, 0.13)).r;
	// Cauliflower turrets at the scale of a rocket climbing out (features of ~100–300 m; the noise texture
	// holds about ten features per repeat).
	float turret = texture(noise, vec2(u * 14.0, 0.53)).r * 0.7 + texture(noise, vec2(u * 40.0, 0.29)).r * 0.3;
	float top = base + thick * (0.86 + 0.2 * tops) + min(thick * 0.18, 260.0 * k) * (turret - 0.5) * 2.0;
	float bottom = base + thick * 0.06 * texture(noise, vec2(u * 11.0, 0.71)).r;
	float vy = (alt - bottom) / max(top - bottom, 1.0);
	float shape = smoothstep(0.0, 0.12, vy) * smoothstep(1.0, 0.93, vy);
	vec2 uv = vec2(u * 9.0, alt / (2400.0 * k));
	float n = texture(noise, uv).r * 0.62 + texture(noise, uv * vec2(3.0, 2.6) + vec2(0.37, 0.11)).r * 0.28
			+ texture(noise, uv * vec2(8.0, 7.0) + vec2(0.71, 0.4)).r * 0.1;
	float cover = env_cloud.x * (front ? 0.75 : 1.0);
	float d = smoothstep(1.0 - cover - 0.02, 1.0 - cover + 0.28, n * (0.55 + 0.6 * shape) + cover * 0.25 * shape);
	// Wisps at rocket scale: small octaves that only erode, so the deck keeps its large shape.
	vec2 wuv = vec2(u * 90.0, alt / (180.0 * k));
	float wisp = texture(noise, wuv).r * 0.65 + texture(noise, wuv * vec2(5.0, 4.0) + 0.5).r * 0.35;
	d *= mix(1.0, smoothstep(0.25, 0.75, wisp), 0.55 * (1.0 - d * 0.6));
	return d * shape;
}

void fragment() {
	if (env_cloud.x < 0.01 || fade < 0.01) discard;
	float alt, theta;
	env_geo(px, alt, theta);
	float base = env_cloud.y, thick = env_cloud.z;
	if (alt < base - 50.0 || alt > base + thick * 1.1) discard;
	float drift = env_time.x * env_weather.w * (front ? 1.25 : 1.0);
	float s = env_cam.w + (theta - env_cam.y) * env_planet.x - drift + (front ? 9137.0 : 0.0);
	float d = density(s, alt);
	if (d < 0.004) discard;

	// March toward the sun (local frame: right, up).
	float mu = env_mu(theta);
	vec2 sdir = vec2(sin(env_sun.x - theta), mu);
	float step_m = thick * 0.16;
	float od = 0.0;
	for (int i = 1; i <= 5; i++) {
		vec2 p = sdir * step_m * float(i);
		od += density(s + p.x, alt + p.y);
	}
	float tr = exp(-od * 1.4);
	vec3 sun = env_sunlight(alt, mu);
	float low = 1.0 - smoothstep(0.0, 0.35, mu);
	vec3 amb = env_sky(alt, 0.5, mu, 0.0) * 1.2 + vec3(env_luma(env_sunlight(alt + env_cloud.z, mu))) * max(mu, 0.0) * 0.35 + env_ambient.rgb * 0.6;
	// Dark bellies under thick cloud, bright tops, silver lining on thin edges at low sun.
	float belly = smoothstep(base + thick * 0.5, base, alt);
	vec3 col = sun * tr * (1.0 + 0.6 * low * (1.0 - d)) + amb * (1.25 - 0.45 * belly * env_cloud.x);
	col = mix(col, col * vec3(0.62, 0.66, 0.74), belly * smoothstep(0.6, 1.0, env_cloud.x));
	col += vec3(0.75, 0.8, 1.0) * env_weather.z * (1.0 - tr) * 1.4; // lightning inside the cloud
	float a = clamp(d * (front ? 1.15 : 1.6), 0.0, 1.0) * fade;

	// Distant cloud fades into the horizon colour.
	float dist = abs(theta - env_cam.y) * env_planet.x;
	float aer = env_aerial(alt, dist * 2.0);
	col = mix(env_horizon(alt, mu, 0.0), col, aer);
	COLOR = vec4(col, a);
}
