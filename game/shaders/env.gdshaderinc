// Shared environment state (docs/visual.md). Written once per frame by Env.cs.
global uniform vec4 env_view;      // camera screen px (x, y), px per metre, view up angle (world)
global uniform vec4 env_cam;       // camera altitude m, delta (local up vs screen up), planet-fixed lon offset, along-track cloud coord
global uniform vec4 env_planet;    // radius, scale height, atmosphere height, terrain amplitude
global uniform vec4 env_disc;      // planet centre px (x, y), radius px, map factor
global uniform vec4 env_sun;       // sun angle from screen up (toward right), mu at focus, screen dir (x, y down)
global uniform vec4 env_sun_color; // direct sunlight at focus (HDR rgb), cloud transmission
global uniform vec4 env_ambient;   // ambient rgb, night factor at camera
global uniform vec4 env_cloud;     // cover, base m, thickness m, fog
global uniform vec4 env_weather;   // haze, rain, lightning flash, wind m/s
global uniform vec4 env_time;      // sim time s, real time s, seed, height scale (H / 8.5 km)
global uniform vec4 env_tint;      // light tint rgb, light scale

const float ENV_PI = 3.14159265;
const float ENV_PERIOD = 40000.0; // metres of along-track noise per texture repeat (Env.TexturePeriod)

// Metre offset of a canvas point from the camera, in the screen frame (x right, y up).
vec2 env_offset(vec2 p) {
	return vec2(p.x - env_view.x, env_view.y - p.y) / env_view.z;
}

// Altitude of a canvas point and the angle (from screen up, toward right) of its local up direction.
// Written so that altitude stays precise near the ground even for an Earth-sized radius.
void env_geo(vec2 p, out float alt, out float theta) {
	vec2 o = env_offset(p);
	float a = env_planet.x + env_cam.x;
	float sd = sin(env_cam.y);
	float h2 = sin(env_cam.y * 0.5);
	float qr = a * sd + o.x;
	float qu_rel = -2.0 * a * h2 * h2 + o.y;
	float qu = a + qu_rel;
	float len = sqrt(qu * qu + qr * qr);
	alt = env_cam.x + qu_rel + qr * qr / (len + qu);
	theta = atan(qr, qu);
}

// Cosine of the sun's zenith angle for a point whose local up is at screen angle theta.
float env_mu(float theta) { return cos(env_sun.x - theta); }

float env_rho(float h) {
	return h >= env_planet.z ? 0.0 : exp(-max(h, 0.0) / env_planet.y) * smoothstep(env_planet.z, env_planet.z * 0.85, h);
}

float env_ch(float h, float mu) {
	float x = max((env_planet.x + h) / env_planet.y, 700.0);
	return 1.0 / (max(mu, 0.0) + 1.0 / sqrt(ENV_PI * x * 0.5));
}

// Air column (in sea-level vertical columns) toward a direction with cos zenith mu; -1 when the planet blocks it.
float env_column(float h, float mu) {
	if (mu >= 0.0) return env_rho(h) * env_ch(h, mu);
	float ht = (env_planet.x + max(h, 0.0)) * sqrt(1.0 - mu * mu) - env_planet.x;
	if (ht < -env_planet.y * 0.3) return -1.0;
	return max(0.0, 2.0 * env_rho(max(ht, 0.0)) * env_ch(max(ht, 0.0), 0.0) - env_rho(h) * env_ch(h, -mu));
}

// Direct sunlight reaching a point (rgb, roughly 1 at noon at sea level), before clouds.
vec3 env_sunlight(float h, float mu) {
	float col = env_column(h, mu);
	if (col < 0.0) return vec3(0.0);
	float aero = 0.02 + 0.1 * env_weather.x + 0.15 * env_cloud.w;
	vec3 t = exp(-(vec3(0.040, 0.072, 0.155) + aero) * col);
	float ht = (env_planet.x + max(h, 0.0)) * sqrt(max(0.0, 1.0 - mu * mu)) - env_planet.x;
	float lit = mu >= 0.0 ? 1.0 : smoothstep(-env_planet.y * 0.3, env_planet.y * 0.6, ht);
	return t * lit * vec3(1.087, 1.152, 1.283) * env_tint.rgb * env_tint.a;
}

// Sky radiance seen from altitude h looking up at cos zenith mu_v, with the sun at cos zenith mu_s.
// cos_sun is the cosine between the view and sun directions (forward Mie glow).
vec3 env_sky(float h, float mu_v, float mu_s, float cos_sun) {
	// Looking up, most scattering happens higher in the column, where sunlight is less reddened.
	vec3 sun = env_sunlight(h + env_planet.y * clamp(mu_v, 0.0, 1.0) * 1.2, mu_s);
	// Light from the upper air still reaches a point after its own sunset: twilight.
	vec3 high = env_sunlight(h + env_planet.y * 1.5, mu_s) * 0.35;
	float view = env_rho(h) * env_ch(h, max(mu_v, 0.015));
	float haze = 0.02 + 0.12 * env_weather.x;
	vec3 beta = vec3(0.058, 0.135, 0.331);
	vec3 ray = (1.0 - exp(-beta * view)) * (0.75 + 0.25 * cos_sun * cos_sun);
	float mie_g = 0.76;
	float mie_ph = (1.0 - mie_g * mie_g) / pow(1.0 + mie_g * mie_g - 2.0 * mie_g * cos_sun, 1.5) * 0.08;
	vec3 mie = vec3(1.0 - exp(-haze * view)) * mie_ph;
	// Night sky glow (airglow, starlight scattered by the air): a little brighter than the night-lit ground,
	// so terrain and vessels stand out as silhouettes after dark.
	vec3 night = vec3(0.011, 0.016, 0.034) * (0.3 + 0.7 * env_rho(h));
	return (sun + high * (1.0 - smoothstep(-0.05, 0.2, mu_s))) * (ray * 0.95 + mie) + night;
}

// Horizon colour at altitude h: what distant scenery fades into (aerial perspective).
vec3 env_horizon(float h, float mu_s, float cos_sun) {
	return env_sky(max(h, 0.0), 0.03, mu_s, cos_sun);
}

// Fraction of light from a distant object at distance d (m) that survives the air at altitude h.
float env_aerial(float h, float d) {
	float k = (1.0 / 18000.0) * (0.4 + 1.5 * env_weather.x + 6.0 * env_cloud.w) / env_time.w;
	return exp(-k * d * env_rho(h));
}

float env_luma(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }

float env_hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}
