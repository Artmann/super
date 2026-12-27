#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif
#include "sampling.glsl"
#include "screen_trace.glsl"

layout(set = 1, binding = 0) uniform sampler2D occlusionTexture; // a: how settled it is, from 0 to 1.
layout(set = 1, binding = 1) uniform sampler2D bounceTexture;
layout(set = 1, binding = 2) uniform sampler2D depthTexture; // The screen's, only for its size.
// The depth and the normal of the pixel each pixel of the occlusion was traced for, at the occlusion's size.
layout(set = 1, binding = 3) uniform sampler2D tracedDepthTexture;
layout(set = 1, binding = 4) uniform sampler2D tracedNormalTexture;

#include "constants.glsl"
layout(CONSTANTS) uniform Blur {
    ivec2 step; // One pixel of the occlusion along the way this pass blurs.
    int scale;  // Screen pixels per pixel of the occlusion, along each axis: 1, 2 or 4.
    int normals; // 1 to weigh a neighbour by its normal too; 0 without RenderEffects.DetailedOcclusion, by depth alone.
} blur;

layout(location = 0) out vec4 outOcclusion;
layout(location = 1) out vec4 outBounce;

// How far each way the blur reaches while the occlusion is one frame's grain, at full and below full resolution.
const int RADIUS = 3;
const int HALF_RADIUS = 1;

// How settled the occlusion has to be for the blur to reach one pixel less, and then one less again.
const float SETTLING = 0.25;
const float SETTLED = 0.75;

// Below full resolution the blur always reaches one pixel, which is two or four on screen, so its neighbours weigh
// this much once the occlusion has settled.
const float HALF_SETTLED_WEIGHT = 0.5;

// How far a neighbour may lie off the pixel's own surface and still share its occlusion: this share of the
// occlusion's radius, plus this much for each metre between the two, which forgives a normal map's tilt and the
// rounding of a curved surface.
const float PLANE_TOLERANCE = 0.05;
const float PLANE_SLOPE = 0.25;

// How fast a neighbour stops counting as its normal turns away from the pixel's: at 45 degrees it counts for 6%.
const float NORMAL_POWER = 8.0;

// The screen pixel a pixel of the occlusion was traced for this frame.
ivec2 screenPixel(ivec2 cell, ivec2 size) {
    return blur.scale > 1 ? tracedPixel(cell, size, blur.scale) : cell;
}

vec3 worldAt(ivec2 pixel, float depth, ivec2 size) {
    vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
    vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
    return world.xyz / world.w;
}

// How far the blur reaches each way: less as the occlusion settles, since ao_temporal.frag has then averaged most of
// the grain away already and a wide blur would only soften the creases.
int reach(float settled) {
    if (blur.scale > 1) {
        return HALF_RADIUS;
    }

    return settled >= SETTLED ? RADIUS - 2 : settled >= SETTLING ? RADIUS - 1 : RADIUS;
}

// One direction of a blur that stays on the pixel's own surface. A neighbour counts by how near it lies to the plane
// through the pixel, along the pixel's normal, and by how alike their normals are, so the occlusion of a stair's
// tread doesn't spread onto its riser or onto the tread below, however small the stair is on screen. Comparing depths
// alone can't tell those apart from far away.
void main() {
    ivec2 own = ivec2(gl_FragCoord.xy);
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 ownPixel = screenPixel(own, size);
    float depth = texelFetch(tracedDepthTexture, own, 0).r;
    if (depth == 0.0) {
        outOcclusion = vec4(0.5, 0.5, 1.0, 0.0);
        outBounce = vec4(0.0);
        return;
    }

    vec4 ownTap = texelFetch(occlusionTexture, own, 0);
    float settled = ownTap.a;
    vec3 position = worldAt(ownPixel, depth, size);
    vec3 normal = octahedralDecode(texelFetch(tracedNormalTexture, own, 0).xy);
    float tolerance = PLANE_TOLERANCE * frame.occlusion.x;
    float besideWeight = blur.scale > 1 ? mix(1.0, HALF_SETTLED_WEIGHT, settled) : 1.0;

    // With the bounce off its image is black, and the lighting doesn't read what this pass makes of it.
    bool bouncing = frame.occlusion.z > 0.0;
    ivec2 last = textureSize(occlusionTexture, 0) - 1;
    vec3 direction = vec3(0.0);
    float visibility = 0.0;
    vec3 bounce = vec3(0.0);
    float weights = 0.0;
    int radius = reach(settled);
    for (int i = -radius; i <= radius; i++) {
        ivec2 cell = clamp(own + i * blur.step, ivec2(0), last);
        ivec2 pixel = screenPixel(cell, size);
        float tapDepth = texelFetch(tracedDepthTexture, cell, 0).r;
        if (tapDepth == 0.0) {
            continue;
        }

        vec3 offset = worldAt(pixel, tapDepth, size) - position;
        float off = dot(offset, normal) / (tolerance + PLANE_SLOPE * length(offset));
        float weight = exp(-off * off);
        if (blur.normals != 0) {
            vec3 tapNormal = octahedralDecode(texelFetch(tracedNormalTexture, cell, 0).xy);
            weight *= pow(max(dot(normal, tapNormal), 0.0), NORMAL_POWER);
        }
        if (i != 0) {
            weight *= besideWeight;
        }

        vec4 tap = texelFetch(occlusionTexture, cell, 0);
        direction += octahedralDecode(tap.xy * 2.0 - 1.0) * weight;
        visibility += tap.z * weight;
        if (bouncing) {
            bounce += texelFetch(bounceTexture, cell, 0).rgb * weight;
        }
        weights += weight;
    }

    // The pixel's own tap always counts in full, so there is something to divide by.
    vec3 bent = dot(direction, direction) > 1e-12 ? normalize(direction) : octahedralDecode(ownTap.xy * 2.0 - 1.0);
    outOcclusion = vec4(octahedralEncode(bent) * 0.5 + 0.5, visibility / weights, settled);
    outBounce = vec4(bounce / weights, 1.0);
}
