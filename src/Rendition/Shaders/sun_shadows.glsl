// The sun's shadow for the lighting pass: which cascade a point falls in, the soft shadow from its map, and the
// contact shadow the maps are too coarse for. Part of lighting.frag, which declares the textures it reads first.

const int BLOCKER_SAMPLES = 16;
const int SHADOW_SAMPLES = 24;
// The blocker search reaches at most this far across the ground, in metres, whatever the cascade covers. Its sixteen
// taps are spread over the whole disc, so a wider one puts them further apart than a crate or a person is wide: they
// then step over the blocker at some turns of the filter and not at others, and its shadow comes out speckled.
const float MAX_SEARCH_METRES = 0.75;

// Contact shadows walk this many steps towards the sun, and count a surface as in the way
// when the ray passes more than this many metres behind it.
const int CONTACT_STEPS = 12;
const float CONTACT_THICKNESS = 0.02;
// A surface more than this far in front of the ray is a nearer object passing in front, not
// something touching, and the shadow maps already cover it.
const float CONTACT_DEPTH_LIMIT = 0.15;

// How far inside a cascade's map the point is, as a share of the map from its nearest
// edge, leaving room for the filter: below 0 is outside.
float cascadeMargin(int c, vec3 position, float inset) {
    vec4 projected = frame.shadowMatrices[c] * vec4(position, 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    vec2 margins = min(uv - inset, 1.0 - inset - uv);
    return projected.z > 0.0 && projected.z < 1.0 ? min(margins.x, margins.y) : -1.0;
}

// The first cascade whose map holds the point with room for the filter around it, or -1
// when none does. Near the edge of its map a point hands over to the next cascade, more
// often the nearer it is, so the line where the sharpness changes melts into noise that
// anti-aliasing smooths. In the last map, edge says how far into that band it is.
int shadowCascade(vec3 position, float inset, vec3 noiseAt, out float edge) {
    edge = 0.0;
    float band = frame.shadowFade.z;
    for (int c = 0; c < frame.shadowCascades; c++) {
        float margin = cascadeMargin(c, position, inset);
        if (margin <= 0.0) {
            continue;
        }

        float handOver = 1.0 - clamp(margin / band, 0.0, 1.0);
        if (c + 1 == frame.shadowCascades) {
            edge = handOver;
            return c;
        }

        bool next = handOver > 0.0 && shadowNoise(noiseAt, 37.0) < handOver
            && cascadeMargin(c + 1, position, inset) > 0.0;
        return next ? c + 1 : c;
    }
    return -1;
}

// How far shadows have faded out at a point, from 0 to 1: with distance from the camera,
// so they end smoothly rather than at a line, and at the edge of the last map.
float shadowFadeOut(vec3 position, float edge) {
    float distance = length(position - frame.cameraPosition.xyz);
    float far = frame.shadowFade.x < frame.shadowFade.y
        ? smoothstep(frame.shadowFade.x, frame.shadowFade.y, distance) : 0.0;
    return max(far, smoothstep(0.0, 1.0, edge));
}

// Soft shadow that is sharp where an object touches the surface and blurs with
// distance, like a real studio light. Without soft (RenderEffects.SoftShadows), four compares half a texel each way,
// each filtered by the hardware, so the edge blurs over a texel or so. Returns 1 for fully lit.
float shadowVisibility(vec3 position, vec3 n, vec3 l, vec3 noiseAt, bool soft) {
    float lightAngle = frame.parameters.z;
    float nDotL = clamp(dot(n, l), 0.05, 1.0);
    float texel = 1.0 / float(textureSize(shadowDepthTexture, 0).x);

    float edge;
    int cascade = shadowCascade(position, 2.0 * texel, noiseAt, edge);
    if (cascade < 0) {
        return 1.0;
    }

    float fadeOut = shadowFadeOut(position, edge);
    if (fadeOut >= 1.0) {
        return 1.0;
    }

    // Moving the point two texels off its surface stops it shadowing itself.
    float normalOffset = 4.0 * frame.shadowRadii[cascade] * texel;
    vec4 projected = frame.shadowMatrices[cascade] * vec4(position + n * normalOffset * (1.0 - nDotL), 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    float depth = projected.z;
    if (depth <= 0.0 || depth >= 1.0) {
        return 1.0;
    }

    // One unit across the map covers as far as depthScale units of depth do, so a slope's
    // bias is the sample offset times the slope, times depthScale.
    float depthScale = frame.shadowDepthScales[cascade];
    float slope = min(sqrt(1.0 - nDotL * nDotL) / nDotL, 2.0);
    float layer = float(cascade);
    if (!soft) {
        float near = depth + (2.0 + 0.5 * slope) * texel * depthScale;
        float lit = 0.0;
        for (int i = 0; i < 4; i++) {
            vec2 offset = vec2((i & 1) == 0 ? -0.5 : 0.5, (i & 2) == 0 ? -0.5 : 0.5) * texel;
            lit += texture(shadowCompareTexture, vec4(uv + offset, layer, near));
        }
        return mix(lit * 0.25, 1.0, fadeOut);
    }

    float rotation = shadowNoise(noiseAt, 0.0) * 2.0 * PI;
    // The map is two radii across, so this turns the limit in metres into a share of the map.
    float searchLimit = MAX_SEARCH_METRES / (2.0 * frame.shadowRadii[cascade]);
    float searchRadius = max(min(lightAngle * 0.2, searchLimit), 2.0 * texel);
    float blockerDepth = depth + (2.0 * texel + searchRadius * slope) * depthScale;

    // A sun so small that the search spans only two texels each way, as a sun of size 0 does: every tap below reads a
    // texel less than two from the point's own, so the 6 x 6 round it hold all they can find. Most of a sunlit picture
    // has no blocker that near, and nine gathers find that out for less than the sixteen taps would. Where one of the
    // 36 is a blocker, the search runs as before.
    if (searchRadius <= 2.0 * texel) {
        float size = float(textureSize(shadowDepthTexture, 0).x);
        vec2 first = floor(uv * size) - 2.0;
        float nearest = 0.0;
        for (int y = 0; y < 3; y++) {
            for (int x = 0; x < 3; x++) {
                // Each gather reads the 2 x 2 texels round the corner it is centred on.
                vec4 four = textureGather(shadowDepthTexture, vec3((first + vec2(2 * x + 1, 2 * y + 1)) / size, layer), 0);
                nearest = max(nearest, max(max(four.x, four.y), max(four.z, four.w)));
            }
        }
        if (nearest <= blockerDepth) {
            return 1.0;
        }
    }

    // Reversed-Z: blockers sit nearer the light, which means a larger depth.
    float blockerSum = 0.0;
    int blockers = 0;
    for (int i = 0; i < BLOCKER_SAMPLES; i++) {
        vec2 offset = diskSample(i, BLOCKER_SAMPLES, rotation) * searchRadius;
        float stored = texture(shadowDepthTexture, vec3(uv + offset, layer)).r;
        if (stored > blockerDepth) {
            blockerSum += stored;
            blockers++;
        }
    }
    if (blockers == 0) {
        return 1.0;
    }

    float penumbra = clamp((blockerSum / float(blockers) - depth) / depthScale * lightAngle, 1.5 * texel, searchRadius);
    float reference = depth + (2.0 * texel + penumbra * slope) * depthScale;
    float visibility = 0.0;
    for (int i = 0; i < SHADOW_SAMPLES; i++) {
        vec2 offset = diskSample(i, SHADOW_SAMPLES, rotation) * penumbra;
        visibility += texture(shadowCompareTexture, vec4(uv + offset, layer, reference));
    }
    return mix(visibility / float(SHADOW_SAMPLES), 1.0, fadeOut);
}

// Light blocked by something touching the surface, nearer than the shadow maps' texels can
// tell: walks frame.shadowFade.w metres towards the light, seeing each step where the camera
// sees it, and darkens the light where the step is behind what the camera sees there. A
// surface far more in front of the ray than the ray is long is a nearer object passing
// across it, not something touching, so it doesn't count. Hits near the ray's end fade, as
// does the whole effect towards the edge of the first cascade, past which it isn't drawn.
// Returns 1 for fully lit.
float contactShadow(vec3 position, vec3 n, vec3 l, vec3 noiseAt) {
    float reach = frame.shadowFade.w;
    if (reach <= 0.0) {
        return 1.0;
    }

    // The first cascade's map spans its radius each way from its centre.
    vec4 inFirst = frame.shadowMatrices[0] * vec4(position, 1.0);
    float strength = 1.0 - smoothstep(0.9, 1.0, length(inFirst.xy));
    if (strength <= 0.0) {
        return 1.0;
    }

    float stepLength = reach / float(CONTACT_STEPS);
    float noise = shadowNoise(noiseAt, 71.0);
    vec3 start = position + n * 0.005;
    for (int i = 0; i < CONTACT_STEPS; i++) {
        float travelled = (float(i) + noise) * stepLength;
        vec4 clip = frame.viewProjection * vec4(start + l * travelled, 1.0);
        if (clip.w <= 0.0) {
            break;
        }

        vec2 uv;
        float gap = depthGap(depthTexture, clip, uv);
        if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) {
            break;
        }

        if (gap > CONTACT_THICKNESS && gap < CONTACT_DEPTH_LIMIT) {
            float blocked = 1.0 - smoothstep(0.75, 1.0, travelled / reach);
            return 1.0 - blocked * strength;
        }
    }
    return 1.0;
}
