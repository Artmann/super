#version 460
#extension GL_EXT_multiview : require

// mip_down.frag for every layer of a mip at once, through multiview: gl_ViewIndex is the layer drawn, and the one read
// in the mip above. Only where the device has multiview; see MipDraws.

layout(location = 0) in vec2 inUv;

// Every layer of the mip above.
layout(set = 0, binding = 0) uniform sampler2DArray sourceTexture;

layout(location = 0) out vec4 outColor;

// Sampled linearly at the centre of a pixel of the smaller mip, this is the average of the 2x2 texels above it, as
// mip_down.frag gives.
void main() {
    outColor = texture(sourceTexture, vec3(inUv, float(gl_ViewIndex)));
}
