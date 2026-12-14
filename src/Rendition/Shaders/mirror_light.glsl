// How the planar reflection lights what it draws, shared by mirror.frag and by surface shaders built for the mirror
// (surface.glsl with SURFACE_MIRROR). Each surface is lit as a reflection probe's capture lights it, without the
// shine: the suns, through the frame's own cascades, and the point and spot lights from probe_light.glsl, then the soft
// light from soft_light.glsl. Include it after the material table's textures are declared. See PlanarStage.cs.
#ifndef MIRROR_LIGHT_GLSL
#define MIRROR_LIGHT_GLSL

// The mirror binds the light probes' atlases, the sun's cascades and the environment's irradiance in a set of its own.
#define PROBE_ATLAS_SET 2

#include "brdf.glsl"
#include "light_data.glsl"
#include "local_shadows.glsl"
#include "probes.glsl"
#include "water_absorption.glsl"

// The sun's cascades, as the lighting pass reads them. Reversed-Z, so a blocker nearer the sun stores more.
layout(set = PROBE_ATLAS_SET, binding = 14) uniform sampler2DArrayShadow mirrorSunShadow;
layout(set = PROBE_ATLAS_SET, binding = 15) uniform samplerCube irradianceTexture;

// The web binds the drawn bake's probe atlases beside the probes' own, with a linear sampler of their own (see
// soft_light.glsl). The desktop reads them from the material table's textures.
#ifdef SUPER_WEB
layout(set = PROBE_ATLAS_SET, binding = 18) uniform sampler bakedProbeSampler;
#define BAKED_PROBE_SET PROBE_ATLAS_SET
#define BAKED_PROBE_BINDING 16
#define BAKED_PROBE_SAMPLER bakedProbeSampler
#endif
#include "soft_light.glsl"

// How far a point moves off its surface before its shadows are looked up, so it doesn't shadow itself.
const float MIRROR_SHADOW_LIFT = 0.05;

// The sun's light at a point, from the first cascade whose map holds it, in one comparison: a reflection is seen
// blurred and from afar, so its shadows needn't be soft.
float mirrorSunVisibility(vec3 position, vec3 normal) {
    vec3 lifted = position + normal * MIRROR_SHADOW_LIFT;
    for (int c = 0; c < frame.shadowCascades; c++) {
        vec4 projected = frame.shadowMatrices[c] * vec4(lifted, 1.0);
        vec2 uv = projected.xy * 0.5 + 0.5;
        if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))) || projected.z <= 0.0 || projected.z >= 1.0) {
            continue;
        }

        // Reversed-Z: lit where nothing nearer the sun was stored, so the reference is lifted a little towards it.
        float texel = 1.0 / float(textureSize(mirrorSunShadow, 0).x);
        float bias = 2.0 * texel * frame.shadowDepthScales[c];
        return texture(mirrorSunShadow, vec4(uv, float(c), projected.z + bias));
    }

    return 1.0;
}

#define PROBE_SUN_VISIBILITY(p, n) mirrorSunVisibility(p, n)
#define PROBE_LIGHT_VISIBILITY(i, p, n) localShadowInAir(localLights[i], (p) + (n) * MIRROR_SHADOW_LIFT)
#include "probe_light.glsl"

// The soft light at a point. Light reaches the real camera by way of the plane, leaving the point towards the
// mirrored eye.
vec3 mirrorSoftLight(vec3 position, vec3 normal) {
    vec3 toCamera = normalize(frame.mirrorEye.xyz - position);
    return max(softLight(position, normal, toCamera), vec3(0.0));
}

// A surface's colour in the mirror, from its direct and soft light.
vec3 mirrorShade(vec3 color, float metallic, vec3 direct, vec3 soft, vec3 emissive) {
    return color * (1.0 - metallic) * (direct / PI + soft) + color * metallic * soft + emissive;
}

#endif
