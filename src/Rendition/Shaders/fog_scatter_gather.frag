#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "numbers.glsl"
#include "sky.glsl"
#include "fog.glsl"
#include "fog_scatter.glsl"

// The first fog scattering pass, at half size: the light of the four scene pixels under each, times the share
// the fog turned aside, with that share in alpha. Blurred like this, a clear thing near the camera weighs
// nothing, so its colour never bleeds into the fog behind it.

#ifdef SUPER_D3D12
layout(location = 0) in vec2 fullscreenUv;
#endif

layout(set = 1, binding = 0) uniform sampler2D sceneTexture;
layout(set = 1, binding = 1) uniform sampler2D depthTexture;

layout(location = 0) out vec4 outColor;

// As bloom_down.frag's, but before the share, so a bright light in thin fog is held back too.
const vec3 BRIGHTEST = vec3(20.0);

void main() {
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 base = ivec2(gl_FragCoord.xy) * 2;
    vec4 sum = vec4(0.0);
    for (int i = 0; i < 4; i++) {
        ivec2 pixel = min(base + ivec2(i & 1, i >> 1), size - 1);
        vec3 color = texelFetch(sceneTexture, pixel, 0).rgb;
        if (!hasNaN(color)) {
            vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
            float share = scatteredShare(uv, texelFetch(depthTexture, pixel, 0).r);
            sum += vec4(min(color, BRIGHTEST) * share, share);
        }
    }

    outColor = sum * 0.25;
}
