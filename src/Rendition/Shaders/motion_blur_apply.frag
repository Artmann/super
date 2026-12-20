#version 460
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif

// The last motion blur pass: copies the blurred picture back over the one it was gathered from, which can't be drawn
// into while it is read.

layout(set = 1, binding = 0) uniform sampler2D blurredTexture;

layout(location = 0) out vec4 outColor;

void main() {
    outColor = texelFetch(blurredTexture, ivec2(gl_FragCoord.xy), 0);
}
