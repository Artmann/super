// The shadow maps' vertex shader: shadow.vert, and a surface shader's vertex part compiled for them.
#include "common.glsl"
#include "skinning.glsl"
#include "instances.glsl"
#include "wind.glsl"
#include "light_data.glsl"

// The G-buffer pass's locations, so a vertex part reads the same inputs from the same places in both.
layout(location = 0) in vec3 inPosition;
layout(location = 3) in vec2 inUv;
layout(location = 4) in uvec4 inJoints;
layout(location = 5) in vec4 inWeights;
#ifdef SURFACE_VERTEX
layout(location = 1) in vec3 inNormal;
layout(location = 6) in vec2 inUv2;
#endif

// Must match DrawConstants in Passes/SceneDraws.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Draw {
    vec4 tint;
    vec4 ghost; // rgb is the colour of a ghost and a its opacity, or 0 for no ghost.
    int material;
    int cascade; // a sun's cascade, from 4 on a tile of the local lights' atlas, or -1 for the light probes' sun map
    int firstBone;
    float windBase; // the lowest height of the draw's part, in its own space; see wind.glsl
    float windSway; // the material's share of the wind's lean, 0 to stand still
} draw;

#ifdef SURFACE_VERTEX
#include "material_bindings.glsl"
#include "shader_material_inputs.glsl"
#endif

layout(location = 0) out vec2 outUv;
layout(location = 1) flat out float outFade; // how much of the copy is drawn; see instanceFade in instances.glsl

void main() {
    outUv = inUv;
    outFade = instanceFade();
    int firstBone = instanceFirstBone(draw.firstBone);
    vec3 shape = inPosition;
#ifdef SURFACE_VERTEX
    vec3 shapeNormal = inNormal;
    vec3 shapeTangent = vec3(0.0);
    morph(firstBone, shape, shapeNormal, shapeTangent);
#else
    shape = morphedPosition(firstBone, shape);
#endif
    mat4 skinned = skinMatrix(firstBone, inJoints, inWeights);
    vec3 posed = (skinned * vec4(shape, 1.0)).xyz;
    vec3 swimming = instanceSwim(draw.firstBone);
    vec3 swum = swim(posed, swimming.x, swimming.y, swimming.z);
    mat4 light = draw.cascade < 0 ? frame.probeSunMatrix
        : draw.cascade < 4 ? frame.shadowMatrices[draw.cascade] : shadowTiles[draw.cascade - 4].matrix;
    mat4 placed = instanceModel();
    vec3 world = windSwayPlaced((placed * vec4(swum, 1.0)).xyz, placed, posed, draw.windBase, draw.windSway);
#ifdef SURFACE_VERTEX
    // The normal as gbuffer_vertex.glsl works it out.
    mat3 model = mat3(placed) * mat3(skinned);
    mat3 cofactor = mat3(cross(model[1], model[2]), cross(model[2], model[0]), cross(model[0], model[1]));
    vec3 normal = normalize(cofactor * shapeNormal * sign(dot(model[0], cofactor[0])));
    SurfaceVertex moved = SurfaceVertex(world, inPosition, normal, inUv, inUv2, frame.time);
    world += vertexOffset(moved);
#ifdef SURFACE_VERTEX_UVS
    // A cut-out's holes are read at the UV the surface is drawn with.
    vec2 uv = inUv;
    vec2 uv2 = inUv2;
    vertexUvs(moved, uv, uv2);
    outUv = uv;
#endif
#endif
    gl_Position = light * vec4(world, 1.0);
}
