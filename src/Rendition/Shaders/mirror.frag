#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_nonuniform_qualifier : require

#include "common.glsl"
#include "sampling.glsl"
#include "material_data.glsl"

// Shades what the planar reflection's mirrored camera sees, as mirror.vert places it, lit as mirror_light.glsl
// lights it. Surface shaders built for the mirror (SURFACE_MIRROR in surface.glsl) shade their own. The first target takes the colour
// with a coverage of 1, the second how high the surface stands over the plane, which the lighting pass blurs the
// reflection by; both are 0 where nothing was drawn. See PlanarStage.cs.

layout(location = 0) in vec3 inNormal;
layout(location = 1) in vec2 inUv;
layout(location = 2) in vec3 inPosition;

layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outHeight;

// Must match DrawConstants in Passes/SceneDraws.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Draw {
    vec4 tint;
    vec4 ghost;
    int material;
    int cascade;
    int firstBone;
    float windBase;
    float windSway;
} draw;

#ifndef SUPER_WEB
#include "texture_table.glsl"
layout(TEXTURE_TABLE(1)) uniform sampler2D textures[];
#endif
#include "material_textures.glsl"
layout(std430, set = 1, binding = 1) readonly buffer Materials {
    Material materials[];
};

#include "mirror_light.glsl"

void main() {
    Material material = materials[draw.material];
    vec4 base = texture(MATERIAL_TEXTURE(material, baseColorTexture), inUv);
    float opacity = base.a * material.baseColor.a * texture(MATERIAL_TEXTURE(material, surfaceTexture), inUv).a;
    if (opacity < material.alphaCutoff) {
        discard;
    }

    // One-sided surfaces are culled from behind, so only a two-sided one is seen from the back.
    vec3 normal = normalize(gl_FrontFacing ? inNormal : -inNormal);

    vec3 color;
    float metallic;
    if (isOff(OFF_MATERIALS)) {
        color = PLAIN_COLOR;
        metallic = 0.0;
    } else {
        color = base.rgb * material.baseColor.rgb * draw.tint.rgb;
        metallic = material.metallic;
    }

    vec3 soft = mirrorSoftLight(inPosition, normal);
    vec3 direct = probeDirectLight(inPosition, normal);
    vec3 emissive = isOff(OFF_EMISSIVE) ? vec3(0.0) : texture(MATERIAL_TEXTURE(material, emissiveTexture), inUv).rgb * material.emissive.rgb;
    outColor = vec4(mirrorShade(color, metallic, direct, soft, emissive), 1.0);
    outHeight = vec4(max(inPosition.y - frame.mirrorPlane.x, 0.0), 0.0, 0.0, 1.0);
}
