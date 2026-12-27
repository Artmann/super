#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_nonuniform_qualifier : require

#include "common.glsl"
#include "sampling.glsl"
#include "brdf.glsl"
#include "light_data.glsl"
#include "local_shadows.glsl"

// Lights the frame's capture from above: the surfaces drawn straight down into a G-buffer of their own, as
// OverheadStage draws them, with frame the capture's own uniforms. Each pixel is the light its surface sends up: its
// base colour lit by the suns and by every point and spot light of the frame, with their shadows, their wrap and the
// frame's light limit and daylight fade, and its glow. A surface takes the share of the suns' light and shadows it asked
// for (takeDaylight and takeSunlight in surface_light.glsl). The sky's soft light is left out, as light the picture's reader
// has yet to spread, so the fade and the limit count the suns and the lights alone. Alpha is how high the surface
// stands over the capture's bottom, in metres, and 0 where nothing was drawn. See OverheadCapture.cs.

layout(location = 0) in vec2 inUv;
layout(location = 0) out vec4 outColor;

layout(set = 1, binding = 0) uniform sampler2D overheadBaseColor;
layout(set = 1, binding = 1) uniform sampler2D overheadNormal;
layout(set = 1, binding = 2) uniform sampler2D overheadEmissive;
layout(set = 1, binding = 3) uniform sampler2D overheadDepth;
layout(set = 1, binding = 4) uniform sampler2D overheadBaked;
layout(set = 1, binding = 5) uniform sampler2D overheadMask;

// The sun's cascades, as the lighting pass reads them. Reversed-Z, so a blocker nearer the sun stores more.
layout(set = 2, binding = 14) uniform sampler2DArrayShadow overheadSunShadow;

// How far a point moves off its surface before its shadows are looked up, so it doesn't shadow itself.
const float OVERHEAD_SHADOW_LIFT = 0.05;

// The sun's light at a point, from the first cascade whose map holds it, in one comparison: the picture is read
// blurred, so its shadows needn't be soft. Past the cascades the point is lit.
float overheadSunVisibility(vec3 position, vec3 normal) {
    vec3 lifted = position + normal * OVERHEAD_SHADOW_LIFT;
    for (int c = 0; c < frame.shadowCascades; c++) {
        vec4 projected = frame.shadowMatrices[c] * vec4(lifted, 1.0);
        vec2 uv = projected.xy * 0.5 + 0.5;
        if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))) || projected.z <= 0.0 || projected.z >= 1.0) {
            continue;
        }

        float texel = 1.0 / float(textureSize(overheadSunShadow, 0).x);
        float bias = 2.0 * texel * frame.shadowDepthScales[c];
        return texture(overheadSunShadow, vec4(uv, float(c), projected.z + bias));
    }

    return 1.0;
}

void main() {
    ivec2 texel = ivec2(gl_FragCoord.xy);
    float depth = texelFetch(overheadDepth, texel, 0).r;
    // Reversed-Z: the far plane, where nothing was drawn.
    if (depth <= 0.0) {
        outColor = vec4(0.0);
        return;
    }

    vec4 world = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, depth, 1.0);
    vec3 position = world.xyz / world.w;
    vec4 baseColorMetallic = texelFetch(overheadBaseColor, texel, 0);
    vec3 normal = octahedralDecode(texelFetch(overheadNormal, texel, 0).xy);
    vec3 emissive = isOff(OFF_EMISSIVE) ? vec3(0.0) : texelFetch(overheadEmissive, texel, 0).rgb;

    // How much of the daylight the surface takes: of the suns' shadows and of their light. See takeDaylight.
    float bakedAlpha = texelFetch(overheadBaked, texel, 0).a;
    vec3 daylightTaken = daylightTakenOf(bakedAlpha, texelFetch(overheadMask, texel, 0));

    // Light counted as the lighting pass counts it: in times the base colour a white light straight on shows.
    vec3 suns = vec3(0.0);
    int sunCount = daylightTaken.z > 0.0 ? frame.lightCount : 0;
    for (int i = 0; i < sunCount; i++) {
        vec3 l = frame.lights[i].direction.xyz;
        float facing = dot(normal, l);
        if (facing <= 0.0) {
            continue;
        }

        float visibility = 1.0;
        if (frame.lights[i].direction.w > 0.5 && daylightTaken.y > 0.0) {
            visibility = mix(1.0, overheadSunVisibility(position, normal), frame.shadowSettings.x * daylightTaken.y);
        }

        suns += frame.lights[i].radiance.rgb * (daylightTaken.z * visibility * facing / PI);
    }

    // The share of the glow that is the surface's own light fades with the local lights; see lightSurfaceBy.
    float localFade = localLightFade(suns);
    float ownLightShare = ownLightShareOf(bakedAlpha);
    vec3 ownGlow = emissive * (ownLightShare * localFade);
    emissive *= 1.0 - ownLightShare * (1.0 - localFade);

    // Every point and spot light of the frame, not only those the camera sees: the picture reaches past its view.
    vec3 arrived = suns;
    int localCount = localFade > 0.0 ? frame.probeLightCount : 0;
    // As the lighting pass: far past the light limit the lights stop adding up.
    vec2 stop = lightLimitStop();
    vec3 fromLocals = vec3(0.0);
    for (int i = 0; i < localCount; i++) {
        float takes = lightLimitTakes(fromLocals, stop);
        if (takes <= 0.0) {
            break;
        }

        // The rest of a light is read only once it reaches the point.
        vec4 positionRange = localLights[i].positionRange;
        vec3 away = positionRange.xyz - position;
        if (dot(away, away) >= positionRange.w * positionRange.w) {
            continue;
        }

        LocalLight light = localLights[i];
        vec3 l;
        float reaching = localLightReaching(light, position, l);
        if (reaching <= 0.0) {
            continue;
        }

        float angle = wrappedAngle(dot(normal, l), light.falloff.w);
        if (angle <= 0.0) {
            continue;
        }

        float visibility = localShadowInAir(light, position + normal * OVERHEAD_SHADOW_LIFT);
        vec3 whole = light.radianceShadow.rgb * (reaching * localFade * visibility * angle / PI);
        arrived += whole * takes;
        fromLocals += whole;
    }

    // The light limit, as the lighting pass bends it: left alone under its knee, and towards the most above it. When the
    // surface's own light counts, it is counted with what arrives and bends by the same share.
    if (frame.lightResponse.x >= 0.0) {
        ownGlow = vec3(0.0);
    }
    vec3 counted = arrived + ownLightOf(ownGlow, baseColorMetallic.rgb, baseColorMetallic.a);
    float kept = lightLimitKept(max(counted.r, max(counted.g, counted.b)));
    arrived *= kept;
    emissive -= ownGlow * (1.0 - kept);

    vec3 color = baseColorMetallic.rgb * (1.0 - baseColorMetallic.a) * arrived + emissive;
    outColor = vec4(color, max(position.y - frame.overhead.y, 0.0));
}
