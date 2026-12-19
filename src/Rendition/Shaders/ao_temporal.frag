#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to fullscreen.vert's outputs by register, so its unread uv is declared ahead of the position.
layout(location = 0) in vec2 fullscreenUv;
#endif
#include "sampling.glsl"
#include "screen_trace.glsl"
#include "numbers.glsl"

layout(set = 1, binding = 0) uniform sampler2D occlusionTexture;  // This frame's, as ao.frag traced it.
layout(set = 1, binding = 1) uniform sampler2D bounceTexture;
layout(set = 1, binding = 2) uniform sampler2D occlusionHistory;  // What this pass wrote last frame.
layout(set = 1, binding = 3) uniform sampler2D bounceHistory;
layout(set = 1, binding = 4) uniform sampler2D depthTexture;
layout(set = 1, binding = 5) uniform sampler2D motionTexture;     // see Passes/Motion.cs

#include "constants.glsl"
layout(CONSTANTS) uniform Temporal {
    int scale;        // Screen pixels per pixel of the occlusion, along each axis: 1, 2 or 4.
    int historyValid; // 1 when the history holds last frame's occlusion.
} temporal;

// xy: the bent normal; z: visibility; a: how many frames it is the average of, as a share of occlusionFrames().
layout(location = 0) out vec4 outOcclusion;
// rgb: the bounced light; a: the depth of the pixel it was traced for, which next frame checks its history by.
layout(location = 1) out vec4 outBounce;

// How far history may lie in front of or behind the surface and still be the same surface: this share of the
// occlusion's radius, and this many times what the surface's distance changes by from one pixel to the next.
const float DISTANCE_TOLERANCE = 0.05;
const float SLOPE_TOLERANCE = 2.0;

// The most a pixel's slope may count for, as a share of its distance, so something a pixel thin doesn't accept the
// wall far behind it.
const float SLOPE_LIMIT = 0.02;

// How far history's visibility may lie outside what the pixels around trace this frame before it is pulled back in.
// The rays of one frame are too few to say more than that, so history is never given up for straying.
const float VISIBILITY_MARGIN = 0.1;

// See taa.frag.
const float MOTION_TOLERANCE = 0.01;
const float MOTION_PRECISION = 1.0 / 512.0;

// How far along the view the surface in a pixel of the screen is, under either projection. The sky is as far as the
// depth can say.
float distanceAlong(ivec2 pixel, ivec2 size) {
    ivec2 inside = clamp(pixel, ivec2(0), size - 1);
    float depth = max(texelFetch(depthTexture, inside, 0).r, 1e-7);
    vec2 ndc = (vec2(inside) + 0.5) / vec2(size) * 2.0 - 1.0;
    vec4 world = frame.inverseViewProjection * vec4(ndc, depth, 1.0);
    return gapBehind(frame.viewProjection, frame.viewProjection * (world / world.w), 1.0);
}

// Averages the occlusion and the bounce over the last frames. Each frame traces a few rays a pixel, in new directions
// every time, so the average of eight frames is as smooth as eight times the rays, and ao_blur.frag is left little
// grain to blur away. History is followed to where the surface was last frame, and dropped where what was there is
// not this surface.
void main() {
    ivec2 own = ivec2(gl_FragCoord.xy);
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 pixel = temporal.scale > 1 ? tracedPixel(own, size, temporal.scale) : own;
    float depth = texelFetch(depthTexture, pixel, 0).r;
    vec4 traced = texelFetch(occlusionTexture, own, 0);
    // ao.frag writes black while the bounce is off.
    vec3 bounce = frame.occlusion.z > 0.0 ? texelFetch(bounceTexture, own, 0).rgb : vec3(0.0);
    // One pixel that isn't a number would stay in the history and spread from it to its neighbours, frame after frame,
    // so it is taken as open and unlit.
    if (!isFinite(traced)) {
        traced = vec4(0.5, 0.5, 1.0, 0.0);
    }
    if (!isFinite(bounce)) {
        bounce = vec3(0.0);
    }

    if (depth == 0.0) {
        outOcclusion = vec4(0.5, 0.5, 1.0, 0.0);
        outBounce = vec4(0.0);
        return;
    }

    // The pixel's distance along the view, and how much it changes to the next pixel of the occlusion. Each way takes
    // the smaller change of its two sides, so a pixel at the edge of an object measures the object and not the drop
    // to the wall behind it.
    vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
    vec2 ndc = uv * 2.0 - 1.0;
    vec4 world = frame.inverseViewProjection * vec4(ndc, depth, 1.0);
    vec4 now = frame.viewProjection * (world / world.w);
    float along = distanceAlong(pixel, size);
    ivec2 right = ivec2(temporal.scale, 0);
    ivec2 down = ivec2(0, temporal.scale);
    float slope = min(abs(distanceAlong(pixel + right, size) - along), abs(distanceAlong(pixel - right, size) - along))
        + min(abs(distanceAlong(pixel + down, size) - along), abs(distanceAlong(pixel - down, size) - along));
    float steepest = SLOPE_LIMIT * abs(along);
    if (!(slope < steepest)) { // Written so a slope that isn't a number is limited too.
        slope = steepest;
    }

    // History has no anti-aliasing shift of its own, so this frame's comes out of the lookup, as in taa.frag: a still
    // camera then reads each pixel's own history exactly.
    vec4 locked = frame.inverseViewProjection * vec4(ndc + frame.finish.zw, depth, 1.0);
    vec4 previous = frame.previousViewProjection * locked;
    vec2 shift = previous.xy / previous.w * 0.5 + 0.5 - uv;
    bool lost = temporal.historyValid == 0 || previous.w <= 0.0;
    mat4 camera = frame.previousViewProjection;
    bool moved = false;

    // A surface that moved by itself follows its motion vector, and is taken to be as far away as it is now.
    vec2 motion = texelFetch(motionTexture, pixel, 0).xy;
    vec4 surface = frame.previousViewProjection * world;
    vec2 cameraMotion = (surface.xy / surface.w - (ndc - frame.finish.zw)) * 0.5 * vec2(size);
    if (surface.w > 0.0 && length(motion - cameraMotion) > MOTION_TOLERANCE + MOTION_PRECISION * length(cameraMotion)) {
        shift = motion / vec2(size);
        previous = now;
        camera = frame.viewProjection;
        moved = true;
        lost = temporal.historyValid == 0;
    }

    // Below full resolution a pixel of the occlusion stands for a block of the screen, and traces a different pixel of
    // it each frame. Where the block takes in the edge of something in front, those pixels lie on two surfaces, and
    // the history holds whichever the last frame traced. It still counts while that surface is anywhere in the block:
    // dropped each time the traced pixel changed surface, such a block would never average, and where everything is
    // small on screen its occlusion would flicker with the frames. The block's other pixels are followed back the way
    // its traced pixel was. A block is at most 4 by 4.
    vec4 blockPrevious[16];
    int blockPixels = 0;
    for (int y = 0; y < temporal.scale; y++) {
        for (int x = 0; x < temporal.scale; x++) {
            ivec2 other = min(own * temporal.scale + ivec2(x, y), size - 1);
            float otherDepth = texelFetch(depthTexture, other, 0).r;
            if (other == pixel || otherDepth == 0.0) {
                continue;
            }

            vec2 otherNdc = (vec2(other) + 0.5) / vec2(size) * 2.0 - 1.0;
            vec4 otherWorld = frame.inverseViewProjection * vec4(otherNdc + (moved ? vec2(0.0) : frame.finish.zw), otherDepth, 1.0);
            blockPrevious[blockPixels++] = moved ? frame.viewProjection * (otherWorld / otherWorld.w) : frame.previousViewProjection * otherWorld;
        }
    }

    // The four pixels of history around where the surface was, each counted only if it was this surface, or below full
    // resolution another in the block.
    ivec2 historySize = textureSize(occlusionHistory, 0);
    vec2 spot = (vec2(own) + 0.5) + shift * vec2(historySize) - 0.5;
    ivec2 corner = ivec2(floor(spot));
    vec2 part = spot - vec2(corner);
    float tolerance = DISTANCE_TOLERANCE * frame.occlusion.x + SLOPE_TOLERANCE * slope;
    vec3 direction = vec3(0.0);
    vec3 visibilityAndFrames = vec3(0.0);
    vec3 bounced = vec3(0.0);
    float weights = 0.0;
    // Written so a spot that isn't a number is lost too.
    if (!lost && all(greaterThan(spot, vec2(-1.0))) && all(lessThan(spot, vec2(historySize)))) {
        for (int i = 0; i < 4; i++) {
            ivec2 offset = ivec2(i & 1, i >> 1);
            ivec2 cell = corner + offset;
            if (any(lessThan(cell, ivec2(0))) || any(greaterThanEqual(cell, historySize))) {
                continue;
            }

            vec4 old = texelFetch(bounceHistory, cell, 0);
            vec4 occlusion = texelFetch(occlusionHistory, cell, 0);
            if (old.a <= 0.0 || !isFinite(old) || !isFinite(occlusion)) {
                continue;
            }

            bool same = abs(gapBehind(camera, previous, old.a)) <= tolerance;
            for (int k = 0; k < blockPixels && !same; k++) {
                same = abs(gapBehind(camera, blockPrevious[k], old.a)) <= tolerance;
            }
            if (!same) {
                continue;
            }

            vec2 each = mix(1.0 - part, part, vec2(offset));
            float weight = each.x * each.y;
            direction += octahedralDecode(occlusion.xy * 2.0 - 1.0) * weight;
            visibilityAndFrames += vec3(occlusion.z, occlusion.a, 0.0) * weight;
            bounced += old.rgb * weight;
            weights += weight;
        }
    }

    vec3 bent = octahedralDecode(traced.xy * 2.0 - 1.0);
    float visibility = traced.z;
    float frames = 1.0;
    if (weights > 1e-3) {
        // What moved since last frame changes the occlusion of surfaces that held still, such as the floor a figure
        // walks across. History far from anything the pixels around trace now is pulled back.
        float lowest = 1.0;
        float highest = 0.0;
        ivec2 last = textureSize(occlusionTexture, 0) - 1;
        for (int y = -1; y <= 1; y++) {
            for (int x = -1; x <= 1; x++) {
                float around = texelFetch(occlusionTexture, clamp(own + ivec2(x, y), ivec2(0), last), 0).z;
                lowest = min(lowest, around);
                highest = max(highest, around);
            }
        }

        float remembered = visibilityAndFrames.x / weights;
        float kept = clamp(remembered, lowest - VISIBILITY_MARGIN, highest + VISIBILITY_MARGIN);

        // More is smoother, and slower to follow a light or a figure that moves.
        float most = occlusionFrames(temporal.scale);
        frames = min(visibilityAndFrames.y / weights * most + 1.0, most);
        float share = 1.0 / frames;
        visibility = mix(kept, visibility, share);
        bounce = mix(bounced / weights, bounce, share);
        vec3 blended = mix(direction / weights, bent, share);
        if (dot(blended, blended) > 1e-12) {
            bent = normalize(blended);
        }
    }

    outOcclusion = vec4(octahedralEncode(bent) * 0.5 + 0.5, visibility, frames / occlusionFrames(temporal.scale));
    outBounce = vec4(bounce, depth);
}
