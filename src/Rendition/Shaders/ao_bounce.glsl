// The light nearby surfaces bounce onto a point, found along the occlusion's slices, for ao.frag. It needs
// normalRoughnessAoTexture, historyTexture and towardsViewer() declared before it.

// Steps each way past the occlusion's radius, out to the bounce's.
const int BOUNCE_STEPS = 4;
// How deep every surface is taken to be, in metres. The depth buffer only holds its front.
const float BOUNCE_THICKNESS = 0.4;
// Surfaces fade out of the bounce over the last part of its radius.
const float BOUNCE_FALLOFF = 0.4;
// The brightest light a surface bounces, so the sun's glint off one pixel doesn't flash.
const float BOUNCE_MAX_RADIANCE = 16.0;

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
