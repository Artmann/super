#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "sampling.glsl"
#include "motion_blur.glsl"

// The third motion blur pass, at the picture's size: spreads each point along its streak, after McGuire et al.,
// "A Reconstruction Filter for Plausible Motion Blur" (2012). It samples along the longest streak among the tiles
// round this pixel, so a fast thing smears over the still background beside it, and weighs each sample by whether
// its streak reaches here and whether it is in front, so a still thing in front stays sharp over a moving one behind.

layout(location = 0) in vec2 inUv;

layout(set = 1, binding = 0) uniform sampler2D colorTexture;  // linear
layout(set = 1, binding = 1) uniform sampler2D depthTexture;  // nearest
layout(set = 1, binding = 2) uniform sampler2D motionTexture; // nearest, see Passes/Motion.cs
layout(set = 1, binding = 3) uniform sampler2D tileTexture;   // nearest

layout(location = 0) out vec4 outColor;

const int SAMPLES = 16;

// 1 when a is in front of b by more than a little, 0 when behind, a ramp between.
float inFront(float a, float b, float soft) {
    return clamp(1.0 - (a - b) / soft, 0.0, 1.0);
}

// 1 while a streak half as long as reach covers a sample this far away, falling to 0 past it.
float cone(float away, float reach) {
    return clamp(1.0 - away / reach, 0.0, 1.0);
}

// 1 inside a streak's half length, with a soft edge, so two points that both move cover each other.
float cylinder(float away, float reach) {
    return 1.0 - smoothstep(0.95 * reach, 1.05 * reach, away);
}

// The longest streak among the 3x3 tiles round this pixel.
vec2 nearbyStreak(vec2 uv) {
    ivec2 tiles = textureSize(tileTexture, 0);
    ivec2 here = ivec2(uv * frame.screen.xy / blur.tileSize);
    vec2 longest = vec2(0.0);
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            ivec2 tile = clamp(here + ivec2(x, y), ivec2(0), tiles - 1);
            longest = longer(longest, texelFetch(tileTexture, tile, 0).xy);
        }
    }

    return longest;
}

void main() {
    vec4 color = texture(colorTexture, inUv);
    vec2 nearby = nearbyStreak(inUv);
    float reach = 0.5 * length(nearby);
    if (reach < 0.5) {
        outColor = color;
        return;
    }

    float centerDepth = texture(depthTexture, inUv).r;
    float centerDistance = blurDistance(inUv, centerDepth);
    float centerReach = max(0.5 * length(streak(inUv, texture(motionTexture, inUv).xy, centerDepth)), 0.5);

    float weight = 1.0 / centerReach;
    vec3 sum = color.rgb * weight;
    float jitter = interleavedGradientNoise(gl_FragCoord.xy) - 0.5;
    vec2 scenePixel = 1.0 / frame.screen.xy;

    for (int i = 0; i < SAMPLES; i++) {
        // Evenly from one end of the streak to the other, both ways from here, skipping the middle.
        float t = mix(-1.0, 1.0, (float(i) + 0.5 + jitter) / float(SAMPLES));
        vec2 offset = nearby * 0.5 * t;
        vec2 uv = inUv + offset * scenePixel;
        float away = length(offset);
        if (away < 0.5 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) {
            continue;
        }

        float sampleDepth = texture(depthTexture, uv).r;
        float sampleDistance = blurDistance(uv, sampleDepth);
        float sampleReach = max(0.5 * length(streak(uv, texture(motionTexture, uv).xy, sampleDepth)), 0.5);
        float soft = max(0.05 * min(centerDistance, sampleDistance), 0.01);
        float front = inFront(sampleDistance, centerDistance, soft);
        float back = inFront(centerDistance, sampleDistance, soft);

        // The sample in front, smeared here by its own streak; the sample behind, seen through this point's streak;
        // and both moving, covering each other.
        float share = front * cone(away, sampleReach)
            + back * cone(away, centerReach)
            + cylinder(away, sampleReach) * cylinder(away, centerReach) * 2.0;
        sum += texture(colorTexture, uv).rgb * share;
        weight += share;
    }

    outColor = vec4(sum / weight, color.a);
}
