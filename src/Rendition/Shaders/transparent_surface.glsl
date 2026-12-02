// Inputs for a custom transparent fragment shader. Call writeTransparent with a straight linear colour.
#extension GL_EXT_nonuniform_qualifier : require
#include "common.glsl"
#include "material.glsl"
#include "brdf.glsl"
#include "shader_material_inputs.glsl"

layout(location = 0) in vec3 inNormal;
layout(location = 2) in vec2 inUv;
layout(location = 3) in vec3 inPosition;
layout(location = 10) flat in float inFade;
layout(set = 2, binding = 1) uniform samplerCube irradianceTexture;
layout(set = 2, binding = 2) uniform sampler2D sceneColor;
layout(set = 2, binding = 3) uniform sampler2D sceneDepth;
layout(set = 2, binding = 6) uniform sampler2D reflectionSourceTexture;
layout(location = 0) out vec4 outColor;

// A snapshot behind this transparent surface. The transparent pass refreshes it up
// to four times per frame. draw.tint.w is zero after that budget is exhausted.
vec4 transparentSceneColor(vec2 uv) {
    return textureLod(sceneColor, uv, 0.0);
}

// Whether the opaque surface at this scene pixel may appear in a custom reflection.
float transparentReflectionSource(vec2 uv) {
    return texture(reflectionSourceTexture, uv).r;
}
// Reversed depth at this pixel. Zero represents the background.
float transparentSceneDepth() {
    vec2 uv = gl_FragCoord.xy / vec2(textureSize(sceneDepth, 0));
    return texture(sceneDepth, uv).r;
}

// The gap in world units to the opaque scene. The sky leaves the gap unbounded.
float transparentSceneGap() {
    float depth = transparentSceneDepth();
    if (depth <= 0.0) {
        return 1e20;
    }

    vec2 uv = gl_FragCoord.xy / vec2(textureSize(sceneDepth, 0));
    vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
    return distance(world.xyz / world.w, inPosition);
}

void writeTransparent(vec3 color, float opacity, bool unlit) {
    float alpha = clamp(opacity, 0.0, 1.0);
    if (!isOff(OFF_FADES) && inFade != 0.0) {
        alpha *= abs(inFade);
    }

    if (!unlit) {
        vec3 normal = normalize(gl_FrontFacing ? inNormal : -inNormal);
        vec3 light = skyIrradiance(irradianceTexture, normal) * frame.backgroundRadiance.a;
        for (int i = 0; i < frame.lightCount; i++) {
            vec3 direction = frame.lights[i].direction.xyz;
            light += frame.lights[i].radiance.rgb * max(dot(normal, direction), 0.0) / PI;
        }
        color *= light;
    }

    outColor = vec4(color * alpha, alpha);
}
