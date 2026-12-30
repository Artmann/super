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
// The depth of the pixel each pixel of the occlusion was traced for, at the occlusion's size.
layout(set = 1, binding = 6) uniform sampler2D tracedDepthTexture;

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

// How far along the view the surface is that a pixel of the occlusion was traced for, under either projection: the one
// beside this frame's by some pixels of it each way, which pixel is on screen. The sky is as far as the depth can say.
// Past the edge there is none, and the screen's last pixel stands in.
float distanceAlong(ivec2 own, ivec2 beside, ivec2 pixel, ivec2 size) {
    ivec2 cell = own + beside;
    ivec2 inside = clamp(pixel + beside * temporal.scale, ivec2(0), size - 1);
    bool onTarget = all(greaterThanEqual(cell, ivec2(0))) && all(lessThan(cell, textureSize(tracedDepthTexture, 0)));
    float depth = max(onTarget ? texelFetch(tracedDepthTexture, cell, 0).r : texelFetch(depthTexture, inside, 0).r, 1e-7);
    vec2 ndc = (vec2(inside) + 0.5) / vec2(size) * 2.0 - 1.0;
    vec4 world = frame.inverseViewProjection * vec4(ndc, depth, 1.0);
    return gapBehind(frame.viewProjection, frame.viewProjection * (world / world.w), 1.0);
}

// Which of four pixels of history, by the depths they hold, are the surface at clip under the camera m. A depth of 0
// holds none.
bvec4 sameSurface(mat4 m, vec4 clip, vec4 depths, float tolerance) {
    vec4 gaps = abs(gapsBehind(m, vec4(clip.z), vec4(clip.w), depths));
    return bvec4(
        depths.x > 0.0 && gaps.x <= tolerance, depths.y > 0.0 && gaps.y <= tolerance,
        depths.z > 0.0 && gaps.z <= tolerance, depths.w > 0.0 && gaps.w <= tolerance);
}

// Averages the occlusion and the bounce over the last frames. Each frame traces a few rays a pixel, in new directions
// every time, so the average of eight frames is as smooth as eight times the rays, and ao_blur.frag is left little
// grain to blur away. History is followed to where the surface was last frame, and dropped where what was there is
// not this surface.
void main() {
    ivec2 own = ivec2(gl_FragCoord.xy);
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 pixel = temporal.scale > 1 ? tracedPixel(own, size, temporal.scale) : own;
    float depth = texelFetch(tracedDepthTexture, own, 0).r;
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
    float along = distanceAlong(own, ivec2(0), pixel, size);
    ivec2 right = ivec2(1, 0);
    ivec2 down = ivec2(0, 1);
    float slope = min(abs(distanceAlong(own, right, pixel, size) - along), abs(distanceAlong(own, -right, pixel, size) - along))
        + min(abs(distanceAlong(own, down, pixel, size) - along), abs(distanceAlong(own, -down, pixel, size) - along));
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
        // The depth each holds, 0 for one off the screen, and which of them were this surface. The gather's order is
        // turned into the loop's below: across and then down.
        vec4 oldDepths = textureGather(bounceHistory, vec2(corner + 1) / vec2(historySize), 3).wzxy;
        bvec2 starts = greaterThanEqual(corner, ivec2(0));
        bvec2 ends = lessThan(corner + 1, historySize);
        oldDepths *= vec4(starts.x && starts.y, ends.x && starts.y, starts.x && ends.y, ends.x && ends.y);
        bvec4 same = sameSurface(camera, previous, oldDepths, tolerance);

        // Below full resolution a pixel of the occlusion stands for a block of the screen, and traces a different pixel
        // of it each frame. Where the block takes in the edge of something in front, those pixels lie on two surfaces,
        // and the history holds whichever the last frame traced. It still counts while that surface is anywhere in the
        // block: dropped each time the traced pixel changed surface, such a block would never average, and where
        // everything is small on screen its occlusion would flicker with the frames. Most blocks lie on one surface
        // and need none of this.
        if (temporal.scale > 1 && same != greaterThan(oldDepths, vec4(0.0))) {
            // The block's pixels are followed back the way its traced pixel was, four at a time, as the z and w of
            // their clip positions, which is all that tells how far away they were.
            mat4 back = moved ? frame.inverseViewProjection : frame.previousViewProjection * frame.inverseViewProjection;
            vec2 unshifted = moved ? vec2(0.0) : frame.finish.zw;
            for (int k = 0; k < temporal.scale * temporal.scale / 4; k++) {
                ivec2 first = own * temporal.scale + 2 * ivec2(k & 1, k >> 1);
                vec4 depths = textureGather(depthTexture, vec2(first + 1) / vec2(size), 0);
                // In the order a gather gives them. One past the screen's edge is the pixel at the edge.
                vec4 x = (min(vec4(first.x) + vec4(0.0, 1.0, 1.0, 0.0), float(size.x - 1)) + 0.5) / float(size.x) * 2.0 - 1.0 + unshifted.x;
                vec4 y = (min(vec4(first.y) + vec4(1.0, 1.0, 0.0, 0.0), float(size.y - 1)) + 0.5) / float(size.y) * 2.0 - 1.0 + unshifted.y;
                vec4 z = back[0][2] * x + back[1][2] * y + back[2][2] * depths + back[3][2];
                vec4 w = back[0][3] * x + back[1][3] * y + back[2][3] * depths + back[3][3];
                if (moved) {
                    // This frame's own clip position, as it is for a point in the world.
                    z = depths / w;
                    w = 1.0 / w;
                }

                for (int i = 0; i < 4; i++) {
                    vec4 gaps = abs(gapsBehind(camera, z, w, vec4(oldDepths[i])));
                    // The sky is no surface.
                    bvec4 found = lessThanEqual(mix(vec4(tolerance + 1.0), gaps, greaterThan(depths, vec4(0.0))), vec4(tolerance));
                    same[i] = same[i] || (oldDepths[i] > 0.0 && any(found));
                }
            }
        }

        for (int i = 0; i < 4; i++) {
            if (!same[i]) {
                continue;
            }

            ivec2 offset = ivec2(i & 1, i >> 1);
            vec4 old = texelFetch(bounceHistory, corner + offset, 0);
            vec4 occlusion = texelFetch(occlusionHistory, corner + offset, 0);
            if (!isFinite(old) || !isFinite(occlusion)) {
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
