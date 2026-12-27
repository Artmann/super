// The soft light reaching a surface: the bake's probes inside a fresh baked space, the live light probes, and the sky
// where no probe can see. The lighting pass and reflection probe captures both light surfaces with it.
//
// Needs common.glsl, sampling.glsl and probes.glsl first, and two things from the includer: irradianceTexture, the
// environment's irradiance cube, and the drawn bake's probe atlases. On the desktop those are in textures[], the
// material table's textures, as the bake's lightmaps are. The web has no arrays of bindings, so there the includer sets
// BAKED_PROBE_SET and BAKED_PROBE_BINDING, where the two atlases go, and BAKED_PROBE_SAMPLER, a linear sampler of its
// own to read them with.
#ifndef SOFT_LIGHT_GLSL
#define SOFT_LIGHT_GLSL

// A shader built in parts leaves out the light its frame hasn't (lighting_cuts.glsl).
#ifdef LIGHTING_CUTS
#define HAS_LIGHT_PROBES LIGHT_PROBES
#define HAS_BAKED_PROBES BAKED_LIGHTING
#define HAS_SKY_DIRECTIONS ENVIRONMENT_LIGHT
#else
#define HAS_LIGHT_PROBES true
#define HAS_BAKED_PROBES true
#define HAS_SKY_DIRECTIONS true
#endif

#ifdef SUPER_WEB
#ifndef BAKED_PROBE_SET
#error "The web's soft light needs BAKED_PROBE_SET, BAKED_PROBE_BINDING and BAKED_PROBE_SAMPLER for the bake's atlases."
#endif
layout(set = BAKED_PROBE_SET, binding = BAKED_PROBE_BINDING) uniform texture2D bakedIrradianceAtlas;
layout(set = BAKED_PROBE_SET, binding = BAKED_PROBE_BINDING + 1) uniform texture2D bakedDepthAtlas;
#define BAKED_IRRADIANCE sampler2D(bakedIrradianceAtlas, BAKED_PROBE_SAMPLER)
#define BAKED_DEPTH sampler2D(bakedDepthAtlas, BAKED_PROBE_SAMPLER)
#else
#define BAKED_IRRADIANCE TABLE_TEXTURE(int(frame.bakedSpaceMin.w + 0.5))
#define BAKED_DEPTH TABLE_TEXTURE(int(frame.bakedSpaceMax.w + 0.5))
#endif

// Whether a probe of the bake sits inside something solid, as probeInside tells for the live probes.
bool bakedProbeInside(int probe) {
    int width = textureSize(BAKED_DEPTH, 0).x;
    return texelFetch(BAKED_DEPTH, probeTileCorner(probe, PROBE_DEPTH_TEXELS + 2, width), 0).g < 0.0;
}

// A bake's probes' light at a point, the same blend of the eight round it as probeSum, or -1 where none of them can see
// it. A bake lays its tiles out in BakedProbeAtlas.Columns columns of one layer, from first, spacing metres apart,
// counts along each axis, and every probe in it was captured. Read at level 0 explicitly, since a bake's atlases sit in
// the material table, whose sampler filters anisotropically, and derivatives jump wherever neighbouring pixels read
// different tiles. The atlases are read where they're used, as the web can only build a texture's sampler there.
vec3 bakedProbeIrradiance(vec3 first, float spacing, ivec3 counts, vec3 p, vec3 n, vec3 v) {
    vec3 biased = p + spacing * 0.2 * (0.75 * n + 0.25 * v);
    ivec3 base = clamp(ivec3(floor((biased - first) / spacing)), ivec3(0), counts - 2);

    ivec2 irradianceSize = textureSize(BAKED_IRRADIANCE, 0);
    ivec2 depthSize = textureSize(BAKED_DEPTH, 0);
    vec3 sum = vec3(0.0);
    float total = 0.0;
    for (int corner = 0; corner < 8; corner++) {
        ivec3 cell = base + ivec3(corner & 1, (corner >> 1) & 1, (corner >> 2) & 1);
        vec3 probePosition = first + vec3(cell) * spacing;

        vec3 offset = abs(biased - probePosition) / spacing;
        vec3 along = max(1.0 - offset, 0.0);
        float trilinear = along.x * along.y * along.z;
        if (trilinear <= 0.0) {
            continue;
        }

        int probe = cell.x + counts.x * (cell.y + counts.y * cell.z);
        if (bakedProbeInside(probe)) {
            continue;
        }

        vec3 fromProbe = biased - probePosition;
        float distanceToProbe = length(fromProbe);
        float visible = 1.0;
        if (distanceToProbe > 1e-5) {
            vec2 depthUv = probeTileUv(probe, fromProbe / distanceToProbe, PROBE_DEPTH_TEXELS, depthSize);
            visible = probeVisible(textureLod(BAKED_DEPTH, depthUv, 0.0).rg, distanceToProbe);
        }

        float weight = trilinear * probeFacing(probePosition, p, n) * visible;
        vec2 irradianceUv = probeTileUv(probe, n, PROBE_IRRADIANCE_TEXELS, irradianceSize);
        sum += textureLod(BAKED_IRRADIANCE, irradianceUv, 0.0).rgb * weight;
        total += weight;
    }

    return total < PROBE_MIN_WEIGHT ? vec3(-1.0) : sum / total;
}

// How much a point takes the baked space's probes over the live light, while the frame draws its fresh bake's probes: 1
// deep inside the box, falling to 0 at its faces over one probe spacing in from each, the product of each axis's
// smoothstep, and 0 outside the box or with no bake. A moving thing that crosses the box then blends from one light into
// the other with no jump. With the band off for a test (w 2), 1 anywhere in the box. Either way it is scaled by how far
// the bake has faded in (frame.bakedFade.x), so a bake that arrives on screen fades in instead of popping.
float bakedProbeWeight(vec3 position) {
    if (frame.bakedProbeCounts.w < 0.5) {
        return 0.0;
    }

    vec3 inside = min(position - frame.bakedSpaceMin.xyz, frame.bakedSpaceMax.xyz - position);
    if (any(lessThan(inside, vec3(0.0)))) {
        return 0.0;
    }

    if (frame.bakedProbeCounts.w > 1.5) {
        return frame.bakedFade.x;
    }

    vec3 band = smoothstep(vec3(0.0), vec3(frame.bakedProbeMin.w), inside);
    return band.x * band.y * band.z * frame.bakedFade.x;
}

// The soft light from the live frame: the live light probes, as probeIrradiance orders them, the view's fixed grid,
// then the cascades round the camera; then the sky, where none of the probes can see the point.
vec3 liveSoftLight(vec3 position, vec3 direction, vec3 v) {
    if (HAS_LIGHT_PROBES && (frame.lightProbeCounts.w > 0.5 || frame.probeCascadeCounts.w > 0.5)) {
        vec3 fromProbes = probeIrradiance(position, direction, v);
        if (fromProbes.x >= 0.0) {
            return fromProbes;
        }
    }

    vec3 sky = HAS_SKY_DIRECTIONS ? skyIrradiance(irradianceTexture, direction) : frame.flatIrradiance.rgb;
    return sky * frame.backgroundRadiance.a;
}

// The soft light reaching a point from around a direction, in the lit image's units. Inside a fresh baked space, the
// bake's probes, which hold its Baked lights the live frame leaves out, blended by bakedProbeWeight with the live soft
// light, which alone lights everywhere else; where none of the bake's probes sees the point, the live light alone.
// Lightmapped pixels take theirs from the lightmap instead, or in a chunk's edge band blend the two, so this lights
// dynamic objects and surfaces without a lightmap.
vec3 softLight(vec3 position, vec3 direction, vec3 v) {
    float weight = HAS_BAKED_PROBES ? bakedProbeWeight(position) : 0.0;
    vec3 fromBake = vec3(0.0);
    if (weight > 0.0) {
        fromBake = bakedProbeIrradiance(frame.bakedProbeMin.xyz, frame.bakedProbeMin.w,
            ivec3(frame.bakedProbeCounts.xyz + 0.5), position, direction, v);
        if (fromBake.x < 0.0) {
            weight = 0.0;
        } else if (weight >= 1.0) {
            return fromBake;
        }
    }

    vec3 live = liveSoftLight(position, direction, v);
    return weight > 0.0 ? mix(live, fromBake, weight) : live;
}

#endif
