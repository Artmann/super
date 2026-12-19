#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_nonuniform_qualifier : require
#include "common.glsl"
#include "brdf.glsl"
#include "sampling.glsl"
#include "water.glsl"
#include "light_data.glsl"
#include "sky.glsl"
#include "fog.glsl"
// Of the lighting pass's parts, particles are built without the local lights, the view from under water, fog, haze
// and air as the frame leaves them out (ParticlePass.cs).
#include "lighting_cuts.glsl"

layout(location = 0) in vec2 inCorner;
layout(location = 1) in vec2 inScreenCorner;
layout(location = 2) in vec4 inColor;
layout(location = 3) in vec3 inPosition;
layout(location = 4) in float inSunlight;
layout(location = 5) flat in vec3 inPuff; // x: width; y: variant; z: glow

layout(location = 6) flat in vec4 inSpriteUv;
layout(location = 7) flat in ivec2 inSprite;
layout(location = 8) flat in vec3 inFacing;

#ifdef SUPER_D3D12
#include "texture_table.glsl"
TEXTURE_TABLE_DECLARED(2)
#define PARTICLE_TEXTURE(image) TABLE_TEXTURE(image)
#elif !defined(SUPER_WEB)
layout(set = 2, binding = 0) uniform sampler2D particleTextures[];
#define PARTICLE_TEXTURE(image) particleTextures[image]
#endif

layout(set = 1, binding = 0) uniform sampler2D depthTexture;
layout(set = 1, binding = 2) uniform samplerCube irradianceTexture;
layout(set = 1, binding = 3) uniform samplerCube reflectionTexture;
// The environment without the sun's disc, what fog and haze melt into.
layout(set = 1, binding = 4) uniform samplerCube backgroundTexture;

// Must match ParticlePass.CameraConstants.
#include "constants.glsl"
layout(CONSTANTS) uniform Camera {
    vec4 right;
    vec4 up;
    vec4 forward;
} camera;

layout(location = 0) out vec4 outColor;

// A puff lit from the side looks round, but light also soaks through it, so it's never
// as dark on its shaded side as a solid ball would be.
const float ROUNDNESS = 0.6;
const float SCATTER = 1.3;

float hash(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

// Smooth noise from 0 to 1.
float valueNoise(vec2 p) {
    vec2 cell = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    float a = hash(cell);
    float b = hash(cell + vec2(1.0, 0.0));
    float c = hash(cell + vec2(0.0, 1.0));
    float d = hash(cell + vec2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

vec4 particleSprite(float r2) {
#ifndef SUPER_WEB
    if (inSprite.x > 0) {
        int image = nonuniformEXT(inSprite.x - 1);
        vec2 texel = 0.5 / vec2(textureSize(PARTICLE_TEXTURE(image), 0));
        vec2 local = vec2(inCorner.x, -inCorner.y) * 0.5 + 0.5;
        vec2 inset = min(texel, inSpriteUv.zw * 0.5);
        vec2 uv = inSpriteUv.xy + clamp(local * inSpriteUv.zw, inset, inSpriteUv.zw - inset);
        return textureLod(PARTICLE_TEXTURE(image), uv, 0.0);
    }
#endif
    if (r2 >= 1.0) {
        return vec4(0.0);
    }

    // A ribbon is soft across its width only, and smooth along it, so its segments join up. Must match Particle.Ribbon.
    if ((inSprite.y & 64) != 0) {
        float edge = 1.0 - r2;
        return vec4(vec3(1.0), edge * edge);
    }

    // A soft ball with a lumpy edge: noise eats into it more towards the outside.
    vec2 seed = vec2(inPuff.y * 17.13, inPuff.y * 7.31);
    float lumps = valueNoise(inCorner * 1.7 + seed) * 0.65 + valueNoise(inCorner * 3.9 - seed) * 0.35;
    float falloff = 1.0 - r2;
    float shape = clamp(falloff * falloff * (0.45 + 1.1 * lumps) - 0.05 * r2, 0.0, 1.0);

    return vec4(vec3(1.0), shape);
}

void main() {
    float r2 = (inSprite.y & 64) != 0 ? inCorner.y * inCorner.y : dot(inCorner, inCorner);
    vec4 sprite = particleSprite(r2);
    if (sprite.a == 0.0) {
        discard;
    }

    // Must match Particle.Flat, Particle.Sharp and Particle.OnTop.
    bool lying = (inSprite.y & 4) != 0;
    bool sharp = (inSprite.y & 8) != 0;
    bool onTop = (inSprite.y & 16) != 0;

    // Melt into the surface behind instead of cutting through it, and thin out as the
    // camera comes close enough to be inside the puff. A flat one lies on a surface, so it
    // is only hidden by what is clearly in front of it; a sharp one is hidden behind a
    // surface but whole up to it; and one drawn on top isn't hidden at all.
    float width = inPuff.x;
    float along = dot(inPosition - frame.cameraPosition.xyz, camera.forward.xyz);
    float soft = lying ? 1.0 : clamp(along / width - 0.25, 0.0, 1.0);
    vec2 uv = gl_FragCoord.xy / vec2(textureSize(depthTexture, 0));
    float depth = texture(depthTexture, uv).r;
    if (depth > 0.0 && !onTop) {
        vec4 behind = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
        float gap = dot(behind.xyz / behind.w - frame.cameraPosition.xyz, camera.forward.xyz) - along;
        if (lying) {
            soft *= step(-(0.02 + 0.002 * along), gap);
        } else if (sharp) {
            soft *= step(0.0, gap);
        } else {
            soft *= clamp(gap / (0.5 * width), 0.0, 1.0);
        }
    }

    float alpha = inColor.a * sprite.a * soft;
    if (alpha < 1.0 / 512.0) {
        discard;
    }

    vec2 across = inScreenCorner;
    vec3 n = normalize(camera.right.xyz * across.x + camera.up.xyz * across.y
        - camera.forward.xyz * sqrt(max(1.0 - r2, 0.0)));
    n = normalize(mix(-camera.forward.xyz, n, ROUNDNESS));
    if (lying) {
        n = inFacing;
    }

    vec3 light = skyIrradiance(irradianceTexture, n) * frame.backgroundRadiance.a;
    for (int i = 0; i < frame.lightCount; i++) {
        vec3 l = frame.lights[i].direction.xyz;
        float wrapped = clamp(dot(n, l) * 0.5 + 0.5, 0.0, 1.0);
        float shadow = frame.lights[i].direction.w > 0.5 ? inSunlight : 1.0;
        light += sunlightReaching(inPosition, l, i) * wrapped * shadow * SCATTER / PI;
    }

    // Point and spot lights from this pixel's cluster, without their shadows.
    uint cluster = clusterAt(gl_FragCoord.xy, inPosition);
    uint localCount = LOCAL_LIGHTS ? clusterLightCount(cluster) : 0u;
    for (uint i = 0; i < localCount; i++) {
        LocalLight local = localLights[clusterLight(cluster, i)];
        vec3 l;
        float reaching = localLightReaching(local, inPosition, l);
        float wrapped = clamp(dot(n, l) * 0.5 + 0.5, 0.0, 1.0);
        light += local.radianceShadow.rgb * reaching * wrapped * SCATTER / PI;
    }

    // A glowing puff, such as a flame, gives off light of its own colour.
    bool unlit = (inSprite.y & 1) != 0;
    vec3 color = sprite.rgb * inColor.rgb * ((unlit ? vec3(1.0) : light) + inPuff.z);
    vec3 away = inPosition - frame.cameraPosition.xyz;
    if (UNDERWATER && isUnderwater()) {
        // The shafts of light are left out: they'd be added once per puff.
        vec3 kept = waterAbsorbed(length(away));
        color = color * kept + waterColor(normalize(away)) * (1.0 - kept);
    } else {
        // The same fog and haze as surfaces, so distant dust melts into the air and the sky.
        if (FOG) {
            vec4 fog = fogInFront(inPosition, backgroundTexture);
            if (fog.a < 1.0) {
                color = color * fog.a + fog.rgb;
            }
        }

        float fadeStart = frame.parameters.x;
        float fadeEnd = frame.parameters.y;
        if (HAZE && fadeEnd > fadeStart) {
            vec3 beyond = frame.backgroundRadiance.rgb;
            if (frame.hazeColor.a > 0.5) {
                beyond = frame.hazeColor.rgb;
            } else if (frame.showEnvironment == 1) {
                beyond = skyBehind(backgroundTexture, normalize(away)) * frame.backgroundRadiance.a;
            }

            color = mix(color, beyond, smoothstep(fadeStart, fadeEnd, hazeDistance(inPosition)));
        } else if (AIR && frame.airSun.a > 0.5) {
            float distance = length(away);
            color = throughAir(color, away / max(distance, 1e-4), distance, frame.airExtinction, frame.airSun,
                frame.skySun.xyz, frame.flatIrradiance.rgb * frame.backgroundRadiance.a);
        }
    }

    // Premultiplied, as the blend expects.
    outColor = vec4(color * alpha, (inSprite.y & 2) != 0 ? 0.0 : alpha);
}
