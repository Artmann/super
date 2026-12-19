#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "motion_blur.glsl"
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif

// The first motion blur pass, one pixel for each 8x8 block of the scene: the longest streak in the block, so the gather
// knows how far to look without reading every pixel's motion.

layout(set = 1, binding = 0) uniform sampler2D depthTexture;
layout(set = 1, binding = 1) uniform sampler2D motionTexture; // see Passes/Motion.cs

layout(location = 0) out vec2 outStreak;

void main() {
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 base = ivec2(gl_FragCoord.xy) * 8;
    vec2 longest = vec2(0.0);
    for (int y = 0; y < 8; y++) {
        for (int x = 0; x < 8; x++) {
            ivec2 pixel = min(base + ivec2(x, y), size - 1);
            vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
            float depth = texelFetch(depthTexture, pixel, 0).r;
            longest = longer(longest, streak(uv, texelFetch(motionTexture, pixel, 0).xy, depth));
        }
    }

    outStreak = longest;
}
