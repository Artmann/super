#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "sky.glsl"
#include "fog.glsl"
#include "fog_scatter.glsl"

// The last fog scattering pass, at the scene's full size, blended over the picture: each pixel takes the blurred
// light in place of its own by how much fog lies in front of it. It replaces light rather than adding it, so
// fog softens what's behind it and doesn't brighten the picture.

layout(location = 0) in vec2 inUv;

layout(set = 1, binding = 0) uniform sampler2D blurTexture;
layout(set = 1, binding = 1) uniform sampler2D depthTexture;

layout(location = 0) out vec4 outColor;

// Must match FogScatterConstants in Passes/FogScatterPass.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Scatter {
    float strength; // The share of the light the fog turned aside that reaches the camera blurred.
    float unused0;
    float unused1;
    float unused2;
} scatter;

// Under this much fog in the blur, dividing by it says nothing.
const float LEAST_SHARE = 1e-4;

void main() {
    // The blur is a quarter of the scene's size. Four taps half a texel out hide its pixels.
    vec2 texel = 0.5 / vec2(textureSize(blurTexture, 0));
    vec4 blur = (texture(blurTexture, inUv + texel) + texture(blurTexture, inUv - texel)
        + texture(blurTexture, inUv + vec2(texel.x, -texel.y)) + texture(blurTexture, inUv + vec2(-texel.x, texel.y))) * 0.25;
    if (blur.a < LEAST_SHARE) {
        outColor = vec4(0.0);
        return;
    }

    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float share = scatter.strength * scatteredShare(inUv, texelFetch(depthTexture, pixel, 0).r);
    // Premultiplied: the picture keeps 1 - share of itself.
    outColor = vec4(blur.rgb / blur.a * share, share);
}
