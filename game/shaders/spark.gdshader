// Additive HDR particles (docs/visual.md §1, Noita row): fireballs, ignition flashes, burning debris and re-entry
// streaks. Round puffs are noise-broken balls of flame; streaks (kind 1, drawn stretched along their motion) have a
// hot head and a tail. Output is premultiplied, scaled by INSTANCE_CUSTOM.w so only these exceed 1.0 and bloom.
// INSTANCE_CUSTOM: x = life fraction, y = seed, z = kind (0 round, 1 streak), w = HDR gain.
shader_type canvas_item;
render_mode blend_add, unshaded;

uniform sampler2D noise : filter_linear_mipmap, repeat_enable;

varying vec4 custom;

void vertex() {
	custom = INSTANCE_CUSTOM;
}

void fragment() {
	float life = custom.x, seed = custom.y, kind = custom.z, gain = max(custom.w, 1.0);
	vec2 d = UV * 2.0 - 1.0;
	float shape;
	if (kind == 1.0) {
		// Streak along +x: bright head at the front, tapering tail.
		float along = d.x * 0.5 + 0.5;
		float w = mix(0.25, 1.0, along);
		shape = exp(-pow(d.y / (0.45 * w), 2.0)) * smoothstep(0.0, 0.35, along) * (1.0 - smoothstep(0.85, 1.0, along));
		shape *= mix(0.35, 1.0, along * along);
	} else {
		float r = length(d);
		float n = texture(noise, UV * 0.35 + vec2(seed * 5.1, seed * 2.3 - TIME * 0.05)).r;
		shape = (1.0 - smoothstep(0.2, 1.0, r + (n - 0.5) * 0.55)) * (0.6 + 0.8 * n);
		shape += exp(-r * r * 12.0) * 0.6;
	}
	vec3 col = COLOR.rgb * shape * COLOR.a * gain;
	COLOR = vec4(col, 1.0);
}
