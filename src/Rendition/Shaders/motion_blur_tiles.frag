#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "motion_blur.glsl"
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif

// The second motion blur pass, one pixel for each tile: the longest streak of the 8x8 blocks under it. A streak is at
// most two tiles long, half each way, so the gather finds every streak that reaches a pixel in the tiles round its own.

layout(set = 1, binding = 0) uniform sampler2D blockTexture;

layout(location = 0) out vec2 outStreak;

void main() {
    ivec2 size = textureSize(blockTexture, 0);
    int blocks = int(blur.tileSize) / 8;
    ivec2 base = ivec2(gl_FragCoord.xy) * blocks;
    vec2 longest = vec2(0.0);
    for (int y = 0; y < blocks; y++) {
        for (int x = 0; x < blocks; x++) {
            ivec2 block = base + ivec2(x, y);
            if (all(lessThan(block, size))) {
                longest = longer(longest, texelFetch(blockTexture, block, 0).xy);
            }
        }
    }

    outStreak = longest;
}
