// Distant ridges (docs/visual.md §4): two silhouettes with parallax and aerial perspective. Their profile is
// the kernel terrain (same texture as the planet) sampled further along the track and exaggerated, so coasts and
// seas in the distance match the kind of land the kernel generates.
shader_type canvas_item;
render_mode unshaded;

#include "res://shaders/env.gdshaderinc"

uniform sampler2D terrain : filter_linear, repeat_enable;
uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform float sink = 0.12;        // baseline follows the eye: 0 = stays at eye level, 1 = fixed to the ground
uniform float height_px = 150.0;  // silhouette height on screen
uniform float width_px = 3000.0;  // screen pixels per radian of ridge longitude
uniform float far_m = 25000.0;
uniform float fade = 1.0;
uniform float base_lon = 0.0;     // ridge longitude at the camera, wrapped on the CPU in double

varying vec2 px;
void vertex() { px = VERTEX; }

void fragment() {
	if (fade < 0.01) discard;
	float alt, theta;
	env_geo(px, alt, theta);
	// Horizontal: fixed screen-space frequency, scrolling with the camera's ground track.
	float lon = base_lon + (px.x - env_view.x) / width_px;
	float t = textureLod(terrain, vec2(lon / (2.0 * ENV_PI), 0.5), 4.5).r;
	float rough = texture(noise, vec2(lon / (2.0 * ENV_PI) * 20.0, 0.31 + sink)).r;
	float fine = texture(noise, vec2(lon / (2.0 * ENV_PI) * 160.0, 0.77 + sink)).r;
	float land = smoothstep(-0.1, 0.2, t);
	float shape = land * (0.25 + 0.75 * clamp(t * 1.4, 0.0, 1.0)) * (0.55 + 0.7 * rough) + 0.05 * fine + 0.04;
	// Vertical: baseline at a fraction of the eye height (perspective toward the horizon).
	float base = env_cam.x * (1.0 - sink);
	float top_px = height_px * shape;
	float above_px = (alt - base) * env_view.z;
	if (above_px > top_px) discard;

	float mu = env_mu(theta);
	vec3 sun = env_sunlight(max(alt, 0.0), mu);
	float t2 = textureLod(terrain, vec2((lon + 0.006) / (2.0 * ENV_PI), 0.5), 4.5).r;
	float slope = clamp((t2 - t) * 25.0, -1.0, 1.0);
	float face = clamp(0.5 + 0.5 * slope * sign(sin(env_sun.x - theta)), 0.15, 1.0);
	vec3 rock = mix(vec3(0.17, 0.22, 0.15), vec3(0.28, 0.26, 0.24), smoothstep(0.3, 0.8, t));
	vec3 col = rock * (sun * max(mu, 0.0) * face * 0.9 + env_ambient.rgb * 1.3);
	float aer = env_aerial(max(alt, 0.0), far_m);
	col = mix(env_horizon(max(alt, 0.0), mu, 0.0), col, aer);
	col += vec3(0.9, 0.92, 1.0) * sun * max(mu, 0.0) * smoothstep(0.8, 0.95, t) * smoothstep(0.75, 1.0, above_px / max(top_px, 1.0)) * 0.3 * aer;
	float edge = clamp(top_px - above_px, 0.0, 1.0);
	COLOR = vec4(col, edge * fade);
}
