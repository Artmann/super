#version 460

// The unlit debug view, which the wireframe view shows its lines through: each pixel's base colour from the
// G-buffer, with no light on it, and NOTHING_DRAWN where nothing was drawn. The textures are the lighting pass's, at
// its bindings, so the pass needs no group of its own. See Passes/UnlitDebugPass.cs.

#ifdef SUPER_WEB
// As in lighting.frag: the sampler the web's lighting group has for the G-buffer, declared before the textures.
layout(set = 1, binding = 19) uniform sampler nearestSampler;
layout(set = 1, binding = 0) uniform texture2D baseColorMetallicTexture_image;
#define baseColorMetallicTexture sampler2D(baseColorMetallicTexture_image, nearestSampler)
#else
layout(set = 1, binding = 0) uniform sampler2D baseColorMetallicTexture;
#endif
layout(set = 1, binding = 2) uniform sampler2D depthTexture;

layout(location = 0) in vec2 inUv;

layout(location = 0) out vec4 outColor;

// The trace debug view's colour for a ray that hits nothing, so open sky reads as sky in both.
const vec3 NOTHING_DRAWN = vec3(0.25, 0.35, 0.55);

void main() {
    // Reversed-Z: a depth of 0 is the far plane, so nothing was drawn here.
    bool drawn = texture(depthTexture, inUv).r != 0.0;
    outColor = vec4(drawn ? texture(baseColorMetallicTexture, inUv).rgb : NOTHING_DRAWN, 1.0);
}
