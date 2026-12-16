#version 460

layout(location = 0) in vec2 inUv;

// The mip above, for halving, or a picture of the same size, for copying.
#ifdef SUPER_D3D12
// Direct3D 12's plain 2D view can't pick a layer, so a view of one face of a cube is a 2D array of one layer, which a
// Texture2D declaration doesn't match. Declared as an array, every view reads right: the backend gives a plain 2D view
// an array descriptor of its one layer for a binding the shader reads as an array.
layout(set = 0, binding = 0) uniform sampler2DArray sourceTexture;
#else
layout(set = 0, binding = 0) uniform sampler2D sourceTexture;
#endif

layout(location = 0) out vec4 outColor;

// Sampled linearly at the centre of a pixel of the smaller mip, this is the average of the 2x2 texels above it, as a
// linear blit gives, and at odd sizes it weighs the texels the same way the blit does.
void main() {
#ifdef SUPER_D3D12
    outColor = texture(sourceTexture, vec3(inUv, 0.0));
#else
    outColor = texture(sourceTexture, inUv);
#endif
}
