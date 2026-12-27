// Shadows of point and spot lights, from the shared atlas. Needs common.glsl,
// light_data.glsl, brdf.glsl and sampling.glsl.

layout(set = 0, binding = 6) uniform sampler2DShadow shadowAtlasCompare;
layout(set = 0, binding = 7) uniform sampler2D shadowAtlasDepth;

// How wide a light is taken to be for the softness of its shadows, per metre of its
// radius: 0.08 m at the default radius of 0.1 m, about a candle's flame or a lamp's bulb.
// A bigger light casts softer shadows.
const float SHADOW_WIDTH_PER_RADIUS = 0.8;
// Anti-aliasing averages the samples of many frames, so each frame takes fewer than it does without.
const int LOCAL_BLOCKER_SAMPLES = 12;
const int LOCAL_SHADOW_SAMPLES = 16;
const int AVERAGED_SAMPLES = 8;

// The tile that sees a point: a spot has one, and a point light six, one per face of a
// cube in the order +x, -x, +y, -y, +z, -z. Each face sees a little past its edges, so the
// filter round a point stays inside it.
int localShadowTile(LocalLight light, vec3 position) {
    int first = int(light.radianceShadow.w);
    if (first < 0 || light.directionCone.w > -1.5) {
        return first;
    }

    vec3 d = position - light.positionRange.xyz;
    vec3 a = abs(d);
    int face = a.x >= a.y && a.x >= a.z ? (d.x > 0.0 ? 0 : 1) : a.y >= a.z ? (d.y > 0.0 ? 2 : 3) : (d.z > 0.0 ? 4 : 5);
    return first + face;
}

// The distance from the light along its view that a reversed-Z depth stands for, and back.
float tileDistance(float stored, ShadowTile tile) {
    float n = tile.depth.x;
    float f = tile.depth.y;
    return n * f / (stored * (f - n) + n);
}

float tileDepth(float away, ShadowTile tile) {
    float n = tile.depth.x;
    float f = tile.depth.y;
    return n * (f - away) / (away * (f - n));
}

// A light's shadow at a point in the air. There's no
// surface to lift off, and the fog softens the edge over frames. Returns 1 for fully lit.
float localShadowInAir(LocalLight light, vec3 position) {
    int index = localShadowTile(light, position);
    if (index < 0) {
        return 1.0;
    }

    ShadowTile tile = shadowTiles[index];
    vec4 projected = tile.matrix * vec4(position, 1.0);
    float receiver = projected.w;
    if (receiver <= tile.depth.x) {
        return 1.0;
    }

    float atlasTexel = 1.0 / float(textureSize(shadowAtlasCompare, 0).x);
    float texelMetres = 2.0 * receiver / (tile.depth.z * tile.rect.z / atlasTexel);
    vec2 uv = tile.rect.xy + (projected.xy / receiver * 0.5 + 0.5) * tile.rect.zw;
    vec2 low = tile.rect.xy + 0.5 * atlasTexel;
    vec2 high = tile.rect.xy + tile.rect.zw - 0.5 * atlasTexel;
    float reference = tileDepth(max(receiver - 2.0 * texelMetres, tile.depth.x), tile);
#ifdef VOLUMETRIC_WRITER
    if (frame.volumetricGrid.w > 0.5) {
        // Sample a projected emitter footprint with two balanced pairs. Rotate
        // through eight orientations with the fog's existing temporal history.
        float radius = min(0.25 * SHADOW_WIDTH_PER_RADIUS * light.fade.y / texelMetres * atlasTexel, 0.02 * tile.rect.z);
        float angle = float(frame.frameNumber % 8) * (3.0 * PI / 16.0);
        vec2 axis = vec2(cos(angle), sin(angle)) * radius;
        vec2 across = vec2(-axis.y, axis.x);
        return 0.25 * (
            textureLod(shadowAtlasCompare, vec3(clamp(uv + axis, low, high), reference), 0.0)
          + textureLod(shadowAtlasCompare, vec3(clamp(uv - axis, low, high), reference), 0.0)
          + textureLod(shadowAtlasCompare, vec3(clamp(uv + across, low, high), reference), 0.0)
          + textureLod(shadowAtlasCompare, vec3(clamp(uv - across, low, high), reference), 0.0));
    }
#endif
    return textureLod(shadowAtlasCompare, vec3(clamp(uv, low, high), reference), 0.0);
}

#ifndef VOLUMETRIC_WRITER
// Where the shadow filters take their noise from: xy is the place and z the frame, from 0 to 63. A pixel's changes
// every frame, so temporal anti-aliasing averages the grain away.
vec3 pixelShadowNoise() {
    return vec3(gl_FragCoord.xy, float(frame.frameNumber % 64));
}

// The noise for a surface lit somewhere other than where it is, in place of the pixel's: every pixel lit at that place
// then turns its filter the same way and gets the same shadow. Places within a few millimetres count as one, since
// each pixel works the place out from its own depth. It holds still from frame to frame: the pixels of a block change
// together, which no anti-aliasing averages, so noise that moved would make the block flicker.
vec3 sharedShadowNoise(vec3 litPosition) {
    vec3 cell = mod(floor(litPosition * 256.0 + 0.5), 1024.0);
    return vec3(cell.x + cell.y * 37.0, cell.z + cell.y * 17.0, 0.0);
}

float shadowNoise(vec3 noiseAt, float offset) {
    return frameNoise(noiseAt.xy + offset, int(noiseAt.z));
}

// Soft shadow that is sharp where an object touches the surface and blurs with distance,
// as the suns' is: blockers are found first, and how far they are from the surface sets
// the blur. The filter is turned by the noise at noiseAt, the pixel unless the surface is lit elsewhere. Without soft,
// four compares half a texel each way, as the suns' fixed filter. Returns 1 for fully lit.
float localShadow(LocalLight light, vec3 position, vec3 n, vec3 l, vec3 noiseAt, bool soft) {
    int index = localShadowTile(light, position);
    if (index < 0) {
        return 1.0;
    }

    ShadowTile tile = shadowTiles[index];
    float atlasTexel = 1.0 / float(textureSize(shadowAtlasDepth, 0).x);
    float tileTexels = tile.rect.z / atlasTexel;
    float nDotL = clamp(dot(n, l), 0.05, 1.0);
    float slope = min(sqrt(1.0 - nDotL * nDotL) / nDotL, 2.0);

    // Moving the point a texel or two off its surface stops it shadowing itself.
    float away = (tile.matrix * vec4(position, 1.0)).w;
    float texelMetres = 2.0 * away / (tile.depth.z * tileTexels);
    vec4 projected = tile.matrix * vec4(position + n * texelMetres * 1.5, 1.0);
    float receiver = projected.w;
    vec2 uv = tile.rect.xy + (projected.xy / receiver * 0.5 + 0.5) * tile.rect.zw;
    vec2 low = tile.rect.xy + 0.5 * atlasTexel;
    vec2 high = tile.rect.xy + tile.rect.zw - 0.5 * atlasTexel;

    float uvPerMetre = tile.depth.z * tile.rect.z / (2.0 * receiver);
    float bias = texelMetres * (1.0 + 2.0 * slope);
    if (!soft) {
        float near = tileDepth(max(receiver - bias - 0.5 * atlasTexel / uvPerMetre * slope, tile.depth.x), tile);
        float lit = 0.0;
        for (int i = 0; i < 4; i++) {
            vec2 offset = vec2((i & 1) == 0 ? -0.5 : 0.5, (i & 2) == 0 ? -0.5 : 0.5) * atlasTexel;
            lit += texture(shadowAtlasCompare, vec3(clamp(uv + offset, low, high), near));
        }
        return lit * 0.25;
    }

    float lightSize = SHADOW_WIDTH_PER_RADIUS * light.fade.y;
    float searchRadius = clamp(2.0 * lightSize * uvPerMetre, 1.5 * atlasTexel, 0.05 * tile.rect.z);
    float rotation = shadowNoise(noiseAt, 0.0) * 2.0 * PI;

    bool averaged = frame.mipBias < 0.0; // Only while anti-aliasing is on.
    int searches = averaged ? AVERAGED_SAMPLES : LOCAL_BLOCKER_SAMPLES;
    float blockerSum = 0.0;
    int blockers = 0;
    for (int i = 0; i < searches; i++) {
        vec2 offset = diskSample(i, searches, rotation) * searchRadius;
        float stored = texture(shadowAtlasDepth, clamp(uv + offset, low, high)).r;
        float blocker = tileDistance(stored, tile);
        if (stored > 0.0 && blocker < receiver - bias - searchRadius / uvPerMetre * slope) {
            blockerSum += blocker;
            blockers++;
        }
    }
    if (blockers == searches) {
        return 0.0;
    }
    if (blockers == 0) {
        return 1.0;
    }

    float blocker = blockerSum / float(blockers);
    float penumbra = clamp(0.5 * lightSize * (receiver - blocker) / blocker * uvPerMetre, atlasTexel, searchRadius);
    float reference = tileDepth(max(receiver - bias - penumbra / uvPerMetre * slope, tile.depth.x), tile);
    int samples = averaged ? AVERAGED_SAMPLES : LOCAL_SHADOW_SAMPLES;
    float visibility = 0.0;
    for (int i = 0; i < samples; i++) {
        vec2 offset = diskSample(i, samples, rotation) * penumbra;
        visibility += texture(shadowAtlasCompare, vec3(clamp(uv + offset, low, high), reference));
    }
    return visibility / float(samples);
}
#endif
