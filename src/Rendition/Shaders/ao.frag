#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "brdf.glsl"
#include "sampling.glsl"
#include "screen_trace.glsl"
#include "numbers.glsl"

layout(set = 1, binding = 0) uniform sampler2D depthTexture;
layout(set = 1, binding = 1) uniform sampler2D normalRoughnessAoTexture;
layout(set = 1, binding = 2) uniform sampler2DArray shadowDepthTexture;
// Last frame's lit picture, which the bounce reads the light of nearby surfaces from.
layout(set = 1, binding = 3) uniform sampler2D historyTexture;

#include "constants.glsl"
layout(CONSTANTS) uniform Occlusion {
    int scale; // Screen pixels per pixel of the target, along each axis: 1, 2 or 4.
    int slices; // How many slices this frame traces round a pixel, 1 or 2; see AoSlices in OcclusionStage.cs.
    int overheadTaps; // How many of OVERHEAD_SAMPLES this frame takes: 2, 4 or 8; see AoOverheadTaps there.
    int steps; // Each way along a slice: 8, or 4 without RenderEffects.DetailedOcclusion.
} occlusion;

// xy: the bent normal in view space, octahedral and moved into 0 to 1; z: visibility.
layout(location = 0) out vec4 outOcclusion;
// rgb: the light nearby surfaces bounce onto the point, as the average over its hemisphere, cosine weighted.
layout(location = 1) out vec4 outBounce;

// Steps each way past the occlusion's radius, out to the bounce's.
const int BOUNCE_STEPS = 4;
// How deep every surface is taken to be, in metres. The depth buffer only holds its front.
const float BOUNCE_THICKNESS = 0.4;
// Surfaces fade out of the bounce over the last part of its radius.
const float BOUNCE_FALLOFF = 0.4;
// The brightest light a surface bounces, so the sun's glint off one pixel doesn't flash.
const float BOUNCE_MAX_RADIANCE = 16.0;

// Surfaces fade out of the search over the last part of the radius, so the occlusion
// doesn't stop at a hard edge.
const float FALLOFF_START = 0.6;

// Share of the shadow map to search around a point, and how close a blocker can be
// before it counts as the surface itself.
const float OVERHEAD_RADIUS = 0.08;
const float OVERHEAD_BIAS = 0.008;
const float OVERHEAD_STRENGTH = 0.75;
const int OVERHEAD_SAMPLES = 8; // Points over the disc, of which a frame takes occlusion.overheadTaps.

vec3 worldPosition(vec2 uv, float depth) {
    vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
    return world.xyz / world.w;
}

vec3 viewPosition(vec2 uv, float depth) {
    return (frame.view * vec4(worldPosition(uv, depth), 1.0)).xyz;
}

// From a point in view space towards the viewer, along the ray that sees it. The rays all run through one point: the
// eye under perspective and, with its w at 0, the way the rays run under an orthographic view. See main.
vec3 towardsViewer(vec4 rays, vec3 position) {
    return normalize(rays.xyz - position * rays.w);
}

// The camera can't see the underside of a car, but the light can. The shadow map's
// first cascade shows how much stands over a point, which dims the soft light
// reaching the ground.
//
// A frame that is averaged with those before it takes only some of the disc's points: every few, starting at a
// different one each frame, which turn picks from 0 to 1, so the average still gathers all of them.
float overheadOcclusion(vec3 position, vec3 n, float rotation, float turn) {
    // With no sun shadow this frame, the map and its matrix still hold the last frame that had one.
    if (frame.shadowCascades == 0) {
        return 0.0;
    }

    vec4 projected = frame.shadowMatrices[0] * vec4(position + n * frame.parameters.w, 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    if (projected.z <= 0.0 || projected.z >= 1.0) {
        return 0.0;
    }

    // The light rarely looks straight down, so a surface's depth changes across the map.
    // Following its slope stops a flat floor from counting as its own blocker. The slope comes from two directions
    // along the surface: the map scales its depth and its width apart, so a normal can't be carried through its matrix.
    vec3 tangent = normalize(cross(n, abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
    mat3 toMap = mat3(frame.shadowMatrices[0]);
    vec3 facing = normalize(cross(toMap * tangent, toMap * cross(n, tangent)));
    vec2 slope = -facing.xy * 2.0 / (sign(facing.z) * max(abs(facing.z), 0.02));

    int every = OVERHEAD_SAMPLES / occlusion.overheadTaps;
    int first = min(int(turn * float(every)), every - 1);
    float blocked = 0.0;
    for (int i = first; i < OVERHEAD_SAMPLES; i += every) {
        vec2 offset = diskSample(i, OVERHEAD_SAMPLES, rotation) * OVERHEAD_RADIUS;
        vec2 sampleUv = uv + offset;
        bool insideMap = all(greaterThan(sampleUv, vec2(0.0))) && all(lessThan(sampleUv, vec2(1.0)));

        // The map holds 0 where nothing was drawn. Near its far limit the surface's expected
        // depth can dip below that, and empty space must not count as a blocker.
        float surfaceDepth = max(projected.z + dot(offset, slope) + OVERHEAD_BIAS * frame.shadowDepthScales.x, 0.0);
        if (insideMap && texture(shadowDepthTexture, vec3(sampleUv, 0.0)).r > surfaceDepth) {
            blocked += 1.0;
        }
    }
    return blocked / float(occlusion.overheadTaps) * max(n.y, 0.0);
}

// The sectors from a to b, both 0 to 1 across the hemisphere, as bits of a mask of 32. Any sliver gets one.
uint sectorBits(float a, float b) {
    uint start = uint(clamp(a * 32.0, 0.0, 31.0));
    uint count = uint(clamp(ceil((b - a) * 32.0), 0.0, 32.0));
    if (count == 0u) {
        return 0u;
    }
    uint run = count >= 32u ? 0xFFFFFFFFu : (1u << count) - 1u;
    return run << start;
}

// Screen-space indirect light with visibility bitmasks (Therrien et al., "Screen Space Indirect Lighting with
// Visibility Bitmask", 2023). A slice's half circle above the point is cut into 32 sectors, spaced so each gets the
// same share of the cosine. A surface found along the slice covers the sectors between its front and its back,
// BOUNCE_THICKNESS behind, and lights the point through those of them nothing nearer covers already, with the light
// it had last frame. Steps go from near to far, so a near surface hides one behind it.
void gatherBounce(
    vec2 uv, vec3 sampleWorld, vec3 sampleView, vec3 position, vec4 rays, vec3 v, float side, float normalAngle,
    float bounceRadius, inout uint occupied, inout vec3 light) {
    vec3 delta = sampleView - position;
    float distance = length(delta);
    if (distance < 1e-4 || distance > bounceRadius) {
        return;
    }

    // Its back lies further along the ray that found it.
    vec3 back = sampleView - towardsViewer(rays, sampleView) * BOUNCE_THICKNESS - position;
    float front = side * acos(clamp(dot(delta / distance, v), -1.0, 1.0)) - normalAngle;
    float behind = side * acos(clamp(dot(normalize(back), v), -1.0, 1.0)) - normalAngle;
    vec2 sectors = sin(clamp(vec2(front, behind), -0.5 * PI, 0.5 * PI)) * 0.5 + 0.5;
    uint bits = sectorBits(min(sectors.x, sectors.y), max(sectors.x, sectors.y)) & ~occupied;
    occupied |= bits;
    if (bits == 0u) {
        return;
    }

    // A surface lights the point only from its front. One in the same plane as the point is the point's own.
    vec3 sampleNormal = mat3(frame.view) * octahedralDecode(texture(normalRoughnessAoTexture, uv).xy);
    float facing = clamp((dot(sampleNormal, -delta / distance) - 0.05) * 4.0, 0.0, 1.0);
    vec4 previous = frame.previousViewProjection * vec4(sampleWorld, 1.0);
    vec2 historyUv = previous.xy / previous.w * 0.5 + 0.5;
    if (facing <= 0.0 || any(lessThan(historyUv, vec2(0.0))) || any(greaterThan(historyUv, vec2(1.0)))) {
        return;
    }

    float fade = clamp((bounceRadius - distance) / (BOUNCE_FALLOFF * bounceRadius), 0.0, 1.0);
    vec3 radiance = texture(historyTexture, historyUv).rgb;
    // Last frame's light, where a pixel that isn't a number would be bounced onto its neighbours, and from them onto
    // theirs, frame after frame. So one that isn't a number counts as none.
    radiance = hasNaN(radiance) ? vec3(0.0) : min(radiance, vec3(BOUNCE_MAX_RADIANCE));
    light += radiance * (float(bitCount(bits)) / 32.0 * facing * fade);
}

// How far a distance at a point looks on screen, in pixels, at most a quarter of the screen's height.
float onScreen(vec3 world, vec2 uv, vec2 size, float distance) {
    vec3 toCamera = normalize(frame.cameraPosition.xyz - world);
    vec3 side = normalize(cross(toCamera, vec3(0.01, 1.0, 0.0)));
    vec4 edge = frame.viewProjection * vec4(world + side * distance, 1.0);
    return min(length((edge.xy / edge.w * 0.5 + 0.5 - uv) * size), size.y * 0.25);
}

// Ground-truth ambient occlusion (Jimenez et al., "Practical Real-Time Strategies for
// Accurate Indirect Occlusion", 2016). The hemisphere above a point is cut into slices
// that face the camera. Along each, the highest surface within the radius on either side
// is its horizon, and the arc between the two horizons, weighted by the cosine to the
// normal, is how much of the sky's light reaches the point. The same arcs give the bent
// normal: the average direction the point still sees the sky in.
//
// At half resolution each pixel here stands for a block of four on screen, and at quarter resolution for a block of
// sixteen. It works out the occlusion of one of them, a different one each frame, exactly as it would at full
// resolution.
//
// The same slices find the bounce, with gatherBounce(), from the occlusion's steps and BOUNCE_STEPS more out to the
// bounce's radius.
void main() {
    vec2 size = vec2(textureSize(depthTexture, 0));
    ivec2 cell = ivec2(gl_FragCoord.xy);
    ivec2 pixel = occlusion.scale > 1 ? tracedPixel(cell, ivec2(size), occlusion.scale) : cell;
    vec2 inUv = (vec2(pixel) + 0.5) / size;

    outBounce = vec4(0.0);
    float depth = texelFetch(depthTexture, pixel, 0).r;
    if (depth == 0.0) {
        outOcclusion = vec4(0.5, 0.5, 1.0, 1.0);
        return;
    }

    float radius = frame.occlusion.x;
    float strength = frame.occlusion.y;
    float bounceStrength = frame.occlusion.z;
    float bounceRadius = frame.occlusion.w;
    bool bouncing = bounceStrength > 0.0;

    vec4 unprojected = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, depth, 1.0);
    vec3 world = unprojected.xyz / unprojected.w;
    vec3 worldNormal = octahedralDecode(texelFetch(normalRoughnessAoTexture, pixel, 0).xy);
    vec3 position = (frame.view * vec4(world, 1.0)).xyz;
    vec3 n = normalize(mat3(frame.view) * worldNormal);
    // Two depths of one pixel differ by a multiple of the projection's depth axis unprojected, so that is the point
    // every ray runs through, whatever the projection: an orthographic view's rays have no eye to meet at, and a
    // sheared view's don't run the way the camera faces. A nearer depth is a greater one, and the sign of the pixel's
    // own w says which way that is.
    vec4 rays = frame.view * (frame.inverseViewProjection * vec4(0.0, 0.0, 1.0, 0.0)) * sign(unprojected.w);
    vec3 v = towardsViewer(rays, position);

    // How big the radii look on screen at this distance.
    float screenRadius = onScreen(world, inUv, size, radius);
    float bounceScreenRadius = bouncing ? onScreen(world, inUv, size, bounceRadius) : 0.0;
    int bounceSteps = bounceScreenRadius > screenRadius ? BOUNCE_STEPS : 0;
    vec3 bounce = vec3(0.0);

    // One number turns the slices, the other shifts the steps along them.
    float noise = frameNoise(gl_FragCoord.xy, frame.frameNumber);
    float stepNoise = fract(interleavedGradientNoise(gl_FragCoord.yx + 47.0) + float(frame.frameNumber % 64) * 0.7548777);
    float falloffRange = max((1.0 - FALLOFF_START) * radius, 1e-4);

    float visibility = 0.0;
    float open = 0.0;
    vec3 bentNormal = vec3(0.0);
    for (int slice = 0; slice < occlusion.slices; slice++) {
        float angle = (float(slice) + noise) / float(occlusion.slices) * PI;
        vec2 omega = vec2(cos(angle), sin(angle));

        // The slice's direction in view space, found by stepping across the screen at this
        // depth, so it follows whichever way the screen's axes point.
        vec3 along = viewPosition(inUv + omega / size, depth) - position;
        vec3 direction = normalize(along - dot(along, v) * v);
        vec3 axis = cross(direction, v);
        vec3 projectedNormal = n - axis * dot(n, axis);
        float projectedLength = length(projectedNormal);
        if (projectedLength < 1e-4) {
            continue;
        }

        // Angles are measured from the view vector, positive towards the slice's direction.
        float cosN = clamp(dot(projectedNormal, v) / projectedLength, -1.0, 1.0);
        float normalAngle = (dot(projectedNormal, direction) < 0.0 ? -1.0 : 1.0) * acos(cosN);

        // x: the side towards the direction, y: the side away. With nothing in the way, a
        // horizon lies along the surface.
        vec2 lowest = vec2(cos(normalAngle + 0.5 * PI), cos(normalAngle - 0.5 * PI));
        vec2 horizonCos = lowest;
        uint occupied = 0u;
        vec3 sliceBounce = vec3(0.0);
        for (int s = 0; s < occlusion.steps + bounceSteps; s++) {
            // Steps bunch up near the point, where small creases matter most, but each
            // moves at least a pixel further. The bounce's go on from the occlusion's radius to its own.
            float reach;
            if (s < occlusion.steps) {
                float t = (float(s) + stepNoise) / float(occlusion.steps);
                reach = max(t * t * screenRadius, float(s) + 1.0);
            } else {
                float t = (float(s - occlusion.steps) + stepNoise) / float(bounceSteps);
                reach = mix(screenRadius, bounceScreenRadius, t * t);
            }
            vec2 offset = omega * reach / size;
            for (int sideIndex = 0; sideIndex < 2; sideIndex++) {
                vec2 uv = sideIndex == 0 ? inUv + offset : inUv - offset;
                if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) {
                    continue;
                }

                // At its pixel's centre, where the depth was drawn: read between centres, a slope seen at a slant
                // comes out a little off its own plane, and flat ground shades itself.
                ivec2 samplePixel = clamp(ivec2(uv * size), ivec2(0), ivec2(size) - 1);
                uv = (vec2(samplePixel) + 0.5) / size;
                float sampleDepth = texelFetch(depthTexture, samplePixel, 0).r;
                if (sampleDepth == 0.0) {
                    continue;
                }

                vec3 sampleWorld = worldPosition(uv, sampleDepth);
                vec3 sampleView = (frame.view * vec4(sampleWorld, 1.0)).xyz;
                if (bouncing) {
                    gatherBounce(uv, sampleWorld, sampleView, position, rays, v, sideIndex == 0 ? 1.0 : -1.0, normalAngle,
                        bounceRadius, occupied, sliceBounce);
                }
                if (s >= occlusion.steps) {
                    continue;
                }

                vec3 delta = sampleView - position;
                float distance = length(delta);
                float sampleCos = dot(delta, v) / max(distance, 1e-5);
                float weight = clamp((radius - distance) / falloffRange, 0.0, 1.0);
                horizonCos[sideIndex] = max(horizonCos[sideIndex], mix(lowest[sideIndex], sampleCos, weight));
            }
        }
        bounce += sliceBounce * projectedLength;

        // Neither horizon can be further than a right angle from the normal.
        float h1 = normalAngle + min(acos(horizonCos.x) - normalAngle, 0.5 * PI);
        float h0 = normalAngle + max(-acos(horizonCos.y) - normalAngle, -0.5 * PI);

        float sinN = sin(normalAngle);
        float arc0 = (cosN + 2.0 * h0 * sinN - cos(2.0 * h0 - normalAngle)) * 0.25;
        float arc1 = (cosN + 2.0 * h1 * sinN - cos(2.0 * h1 - normalAngle)) * 0.25;
        visibility += projectedLength * (arc0 + arc1);
        // What the slice would let through with nothing in the way: more than 1 where the normal leans along it, and
        // less across it.
        open += projectedLength * (cosN + normalAngle * sinN);

        // The cosine-weighted average direction across the visible arc, within the slice.
        float t0 = (6.0 * sin(h0 - normalAngle) - sin(3.0 * h0 - normalAngle)
            + 6.0 * sin(h1 - normalAngle) - sin(3.0 * h1 - normalAngle)
            + 16.0 * sinN - 3.0 * (sin(h0 + normalAngle) + sin(h1 + normalAngle))) / 12.0;
        float t1 = (-cos(3.0 * h0 - normalAngle) - cos(3.0 * h1 - normalAngle)
            + 8.0 * cosN - 3.0 * (cos(h0 + normalAngle) + cos(h1 + normalAngle))) / 12.0;
        bentNormal += (direction * t0 + v * t1) * projectedLength;
    }

    // As a share of what the same slices would let through in the open, so open ground reads 1 whichever way this
    // frame's slices turned.
    visibility = open > 1e-4 ? clamp(visibility / open, 0.0, 1.0) : 1.0;
    bentNormal = dot(bentNormal, bentNormal) > 1e-8 ? normalize(bentNormal) : n;

    // The shade times the strength, which may be more than 1, then raised to the contrast: below 1 it deepens faint
    // shade more than deep shade.
    float contrast = frame.shadowSettings.z > 0.0 ? frame.shadowSettings.z : 1.0;
    visibility = 1.0 - pow(clamp((1.0 - visibility) * strength, 0.0, 1.0), contrast);
    visibility *= 1.0 - OVERHEAD_STRENGTH * overheadOcclusion(world, worldNormal, noise * 2.0 * PI, stepNoise);
    // Alpha is how settled the occlusion is, which ao_blur.frag reads: nothing yet, until ao_temporal.frag has
    // gathered frames of it.
    outOcclusion = vec4(octahedralEncode(bentNormal) * 0.5 + 0.5, visibility, 0.0);
    outBounce = vec4(bounce / float(occlusion.slices) * bounceStrength, 1.0);
}
