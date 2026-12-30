// Inputs for a custom transparent fragment shader. Call writeTransparent with a straight linear colour.
#extension GL_EXT_nonuniform_qualifier : require
#include "common.glsl"
#include "material.glsl"
#include "brdf.glsl"
#include "shader_material_inputs.glsl"

layout(location = 0) in vec3 inNormal;
layout(location = 2) in vec2 inUv;
layout(location = 3) in vec3 inPosition;
layout(location = 4) in vec2 inUv2;
layout(location = 10) flat in float inFade;
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to gbuffer.vert's outputs by register, so the ones in between are declared too, unread.
layout(location = 1) in vec4 inTangent;
layout(location = 5) in vec3 inClipNow;
layout(location = 6) in vec3 inClipBefore;
layout(location = 7) in vec2 inLightmapUv;
layout(location = 8) flat in ivec4 inLightmap;
layout(location = 9) in vec3 inChunkPosition;
#endif
layout(set = 2, binding = 1) uniform samplerCube irradianceTexture;
layout(set = 2, binding = 2) uniform sampler2D sceneColor;
layout(set = 2, binding = 3) uniform sampler2D sceneDepth;
layout(set = 2, binding = 6) uniform sampler2D reflectionSourceTexture;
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
// to four times per frame. draw.tint.w is zero after that budget is exhausted,
// and in a shader that never reads the snapshot.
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
