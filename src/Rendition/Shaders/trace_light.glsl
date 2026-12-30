// How far a shading point moves off its surface before its shadow rays start, so it doesn't shadow itself. The same
// lift as probe_capture.frag's shadow lookups.
const float PROBE_SHADOW_LIFT = 0.05;

// Far enough for any ray: a probe sees as far as there is anything to see.
const float RAY_REACH = 1e4;

// A shadow ray to a local light stops this short of it, so the light's own fitting doesn't block it.
const float LIGHT_GAP = 0.02;

float probeSunVisibility(vec3 position, vec3 normal) {
    for (int i = 0; i < frame.lightCount; i++) {
        if (frame.lights[i].direction.w > 0.5) {
            return traceVisible(scene, position + normal * PROBE_SHADOW_LIFT, frame.lights[i].direction.xyz, RAY_REACH, true)
                ? 1.0 : 0.0;
        }
    }

    return 1.0;
}

// Every light that casts a shadow is traced, with a shadow tile or not: one out of view or left out of the atlas
// would otherwise light the probes through walls. probe_light.glsl only asks for lights in range.
float probeLightVisibility(int index, vec3 position, vec3 normal) {
    LocalLight light = localLights[index];
    if (!localCastsShadow(light)) {
        return 1.0;
    }

    vec3 origin = position + normal * PROBE_SHADOW_LIFT;
    vec3 toLight = light.positionRange.xyz - origin;
    float distanceToLight = length(toLight);
    if (distanceToLight <= LIGHT_GAP) {
        return 1.0;
    }

    return traceVisible(scene, origin, toLight / distanceToLight, distanceToLight - LIGHT_GAP, true) ? 1.0 : 0.0;
}

#define PROBE_SUN_VISIBILITY(p, n) probeSunVisibility(p, n)
#define PROBE_LIGHT_VISIBILITY(i, p, n) probeLightVisibility(i, p, n)
#include "probe_light.glsl"

// A single diffuse hit, including its glow and the light the probes already hold.
vec3 traceRadiance(TraceHit hit, Material material) {
    vec3 albedo = isOff(OFF_MATERIALS) ? PLAIN_COLOR : hitAlbedo(hit) * (1.0 - material.metallic);
    vec3 emissive = textureLod(traceTextures[nonuniformEXT(material.emissiveTexture)], hit.uv, 0.0).rgb
        * material.emissive.rgb;
    return probeRadiance(hit.position, hit.normal, albedo, emissive);
}
