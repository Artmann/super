#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_nonuniform_qualifier : require

// One texture of a material from the material table over the screen, read at uvs from -1 to 2 so its edges show:
// the base colour texture, or the surface texture when the push constant asks. The GPU layer's tests draw with it.
layout(location = 0) in vec2 inUv;

#include "material_bindings.glsl"

#include "constants.glsl"
layout(CONSTANTS) uniform Constants {
    uint material;
    uint surface;
} constants;

layout(location = 0) out vec4 outColor;

void main() {
    Material m = materials[constants.material];
    vec2 uv = inUv * 3.0 - 1.0;
    outColor = constants.surface != 0u
        ? textureLod(MATERIAL_TEXTURE(m, surfaceTexture), uv, 0.0)
        : textureLod(MATERIAL_TEXTURE(m, baseColorTexture), uv, 0.0);
}
