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
layout(set = 2, binding = 6) uniform sampler2D sceneNormalTexture;
layout(set = 2, binding = 7) uniform sampler2D planarReflectionTexture;
layout(location = 0) out vec4 outColor;

// Projects a world position to the mirrored view. Use a position on the plane for an undistorted reflection.
vec2 transparentPlanarUv(vec3 position) {
    vec4 clip = frame.mirrorViewProjection * vec4(position, 1.0);
    return clip.w > 0.0 ? clip.xy / clip.w * 0.5 + 0.5 : vec2(-1.0);
}

// RGB is linear light. Alpha is 1 where the mirror drew a surface and 0 where it is empty.
vec4 transparentPlanarReflection(vec2 uv) {
    if (abs(frame.mirrorPlane.y) < 0.5 || any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) {
        return vec4(0.0);
    }
    return textureLod(planarReflectionTexture, uv, 0.0);
}

// A snapshot behind this transparent surface. The transparent pass refreshes it up
// to four times per frame. draw.tint.w is zero after that budget is exhausted.
vec4 transparentSceneColor(vec2 uv) {
    return textureLod(sceneColor, uv, 0.0);
}

// Whether the opaque surface at this scene pixel may appear in a custom reflection: 1 or 0, from the mark on the
// normal target's alpha (markReflectionSource).
float transparentReflectionSource(vec2 uv) {
    return reflectionSourceOf(texture(sceneNormalTexture, uv).a) ? 1.0 : 0.0;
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
