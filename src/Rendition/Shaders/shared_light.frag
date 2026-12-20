#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif
#include "brdf.glsl"
#include "sampling.glsl"
#include "light_data.glsl"
#include "local_shadows.glsl"
#include "lighting_cuts.glsl"

// The point and spot lights' diffuse light at half resolution, summed before the lighting, which shares each sum
// between the pixels lit at the same place (LocalLightResolution.Half). Each pixel here stands for a block of four on
// screen and sums the lights for one of them. rgb is the light and a the share of it from lights without a shadow map,
// or for foliage 2 and the share of it on the surface's face, or -1 where the pixel has no sum to share. See
// shared_light.glsl.

layout(set = 1, binding = 0) uniform sampler2D depthTexture;
layout(set = 1, binding = 1) uniform sampler2D normalRoughnessAoTexture;
layout(set = 1, binding = 2) uniform sampler2D bakedTexture;
layout(set = 1, binding = 3) uniform sampler2D emissiveClearcoatTexture;

#define SHARED_LIGHT_WRITER
#include "shared_light.glsl"

layout(location = 0) out vec4 outShared;

void main() {
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 pixel = sharedLightPixel(ivec2(gl_FragCoord.xy), size);

    // Reversed-Z: a depth of 0 is the far plane, so nothing was drawn here. A lightmapped pixel weighs each light by
    // its baked shadow mask, which a sum can't carry, so it is lit on its own.
    float depth = texelFetch(depthTexture, pixel, 0).r;
    vec4 baked = texelFetch(bakedTexture, pixel, 0);
    if (depth == 0.0 || baked.a > 0.0) {
        outShared = NOT_SHARED;
        return;
    }

    vec3 n = octahedralDecode(texelFetch(normalRoughnessAoTexture, pixel, 0).xy);
    vec3 position;
    vec3 litPosition = sharedLitPosition(pixel, size, depth, baked, position);
    // The shadow filters' noise holds still from frame to frame: the pixels that share this sum change together,
    // which no anti-aliasing averages, so noise that moved would make each block flicker.
    vec3 noiseAt = sharedShadowNoise(litPosition);

    // Foliage is marked by a negative clearcoat, which is its translucency.
    float through = max(-texelFetch(emissiveClearcoatTexture, pixel, 0).a, 0.0);
    vec3 shadowed;
    vec3 open;
    vec3 onFace;
    localDiffuseLight(clusterAt(vec2(pixel) + 0.5, position), litPosition, n, noiseAt, through,
        normalize(frame.cameraPosition.xyz - position), shadowed, open, onFace);
    outShared = through > 0.0 ? packSharedFoliageLight(shadowed + open, onFace) : packSharedLight(shadowed, open);
}
