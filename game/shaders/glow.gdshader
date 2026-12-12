// Additive HDR glow (plasma, hot metal): vertex colours stay in 0..1 and `gain` lifts them above 1 for bloom.
shader_type canvas_item;
render_mode blend_add, unshaded;
uniform float gain = 3.0;
void fragment() {
	COLOR = vec4(COLOR.rgb * gain, COLOR.a); // add: dst + rgb·a
}
