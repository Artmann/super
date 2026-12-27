// The scene's vertex shader, shared by gbuffer.vert and gbuffer_channels.vert, which defines SURFACE_CHANNELS to read
// a generated mesh's channels too. mirror_surface.vert defines SURFACE_MIRROR to place it for the planar reflection's
// mirrored camera instead, for surface shaders built for the mirror, and shadow_surface.vert defines SURFACE_CASTER to
// place it in a shadow map, for surface shaders built for the shadow maps.
#include "common.glsl"
#include "skinning.glsl"
#include "instances.glsl"
#include "wind.glsl"
#include "chunks.glsl"
#include "surface_cuts.glsl"
#ifdef SURFACE_CASTER
#include "light_data.glsl"
#endif

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec4 inTangent;
layout(location = 3) in vec2 inUv;
layout(location = 4) in uvec4 inJoints;
layout(location = 5) in vec4 inWeights;
layout(location = 6) in vec2 inUv2; // For baked masks; see applyLayers in surface_layers.glsl.
#ifdef SURFACE_CHANNELS
// A generated mesh's own numbers, from its second vertex buffer, passed on to the surface shader unchanged. See
// channels.glsl and SceneDraws.ChannelVertices.
layout(location = 7) in vec4 inChannel0;
layout(location = 8) in vec4 inChannel1;
layout(location = 9) in vec4 inChannel2;
layout(location = 10) in vec4 inChannel3;
#endif

// Must match DrawConstants in Passes/SceneDraws.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Draw {
    vec4 tint;
    vec4 ghost; // rgb is the colour of a ghost and a its opacity, or 0 for no ghost.
    int material;
    int cascade;
    int firstBone;
    float windBase; // the lowest height of the draw's part, in its own space; see wind.glsl
    float windSway; // the material's share of the wind's lean, 0 to stand still
} draw;

#ifdef SURFACE_VERTEX
#include "material_bindings.glsl"
#include "shader_material_inputs.glsl"
#endif

// The depth-first draws and the shading draws that follow must land on the very same depth, whatever else each
// pipeline's compiler does with this shader.
invariant gl_Position;

layout(location = 0) out vec3 outNormal;
layout(location = 1) out vec4 outTangent;
layout(location = 2) out vec2 outUv;
layout(location = 3) out vec3 outPosition;
layout(location = 4) out vec2 outUv2;
// Where the vertex is on screen this frame, without the anti-aliasing shift, and where it was last frame, as clip x, y
// and w, for surface.glsl's motion vectors. See Passes/Motion.cs.
layout(location = 5) out vec3 outClipNow;
layout(location = 6) out vec3 outClipBefore;
// Where the vertex is on its lightmap page, and the page's irradiance, direction and shadow mask textures, -1 for a
// copy with no lightmap, and in w the placed chunk the copy belongs to, in chunks.glsl, or -1 for none. The chunk rides
// in the same ivec4 because a lone int output that a shader such as transparent.frag doesn't read draws a validation
// warning. The second uv itself goes on unchanged, for the masks. See writeSurface in surface.glsl.
layout(location = 7) out vec2 outLightmapUv;
layout(location = 8) flat out ivec4 outLightmap;
// Where the vertex is in its chunk's own space, for its relighting in writeBaked.
layout(location = 9) out vec3 outChunkPosition;
// How much of the copy is drawn; see instanceFade in instances.glsl.
layout(location = 10) flat out float outFade;
#ifdef SURFACE_CHANNELS
layout(location = 11) out vec4 outChannel0;
layout(location = 12) out vec4 outChannel1;
layout(location = 13) out vec4 outChannel2;
layout(location = 14) out vec4 outChannel3;
#endif

// Where the vertex stood in the world last frame: placed by last frame's matrix, skin, swim and wind. A copy with no
// last frame stands where it is now, so it moves with the camera alone.
vec4 placedBefore(vec4 now) {
    PreviousInstance previous = previousInstance();
    if (previous.history == 0) {
        return now;
    }

    vec3 posed = (skinMatrix(previous.firstBone, inJoints, inWeights) * vec4(morphedPosition(previous.firstBone, inPosition), 1.0)).xyz;
    vec3 swum = swim(posed, previous.swim.x, previous.swim.y, previous.swim.z);
    vec3 world = (previous.model * vec4(swum, 1.0)).xyz;
    vec3 swayed = windSwayPlacedAt(world, previous.model, posed, draw.windBase, draw.windSway, frame.previousTime);
#ifdef SURFACE_VERTEX
    swayed += vertexOffset(SurfaceVertex(swayed, inPosition, normalize(outNormal), inUv, inUv2, frame.previousTime));
#endif
    return vec4(swayed, 1.0);
}

void main() {
    int firstBone = instanceFirstBone(draw.firstBone);
    vec3 shape = inPosition;
    vec3 shapeNormal = inNormal;
    vec3 shapeTangent = inTangent.xyz;
    morph(firstBone, shape, shapeNormal, shapeTangent);
    mat4 skinned = skinMatrix(firstBone, inJoints, inWeights);
    mat4 placed = instanceModel();
    mat3 model = mat3(placed) * mat3(skinned);
    // The cofactor matrix is the inverse transpose times the determinant. The size doesn't
    // matter, because the fragment shader normalizes, but the sign keeps mirrored models
    // right. This avoids inverting a matrix for every vertex.
    mat3 cofactor = mat3(cross(model[1], model[2]), cross(model[2], model[0]), cross(model[0], model[1]));
    outNormal = cofactor * shapeNormal * sign(dot(model[0], cofactor[0]));
    outTangent = vec4(model * shapeTangent, inTangent.w);
    outUv = inUv;
    outUv2 = inUv2;
#ifdef SURFACE_CHANNELS
    outChannel0 = inChannel0;
    outChannel1 = inChannel1;
    outChannel2 = inChannel2;
    outChannel3 = inChannel3;
#endif
    outFade = instanceFade();
    // Without baked areas no copy has a rectangle, so the buffer isn't read and the fragment shader needs none of these.
    LightmapRect lightmap = LightmapRect(vec4(0.0), ivec4(-1), ivec4(-1));
    if (BAKED_LIGHT) {
        lightmap = lightmapRect();
    }

    outLightmapUv = inUv2 * lightmap.scaleOffset.xy + lightmap.scaleOffset.zw;
    int chunk = lightmap.chunk.x;
    outLightmap = ivec4(lightmap.textures.xyz, chunk);
    vec3 posed = (skinned * vec4(shape, 1.0)).xyz;
    vec3 swimming = instanceSwim(draw.firstBone);
    vec3 swum = swim(posed, swimming.x, swimming.y, swimming.z);
    vec4 position = vec4(windSwayPlaced((placed * vec4(swum, 1.0)).xyz, placed, posed, draw.windBase, draw.windSway), 1.0);
#ifdef SURFACE_VERTEX
    SurfaceVertex moved = SurfaceVertex(position.xyz, inPosition, normalize(outNormal), inUv, inUv2, frame.time);
    position.xyz += vertexOffset(moved);
#ifdef SURFACE_VERTEX_UVS
    // The lightmap's place above keeps the mesh's own second UV.
    vec2 uv = inUv;
    vec2 uv2 = inUv2;
    vertexUvs(moved, uv, uv2);
    outUv = uv;
    outUv2 = uv2;
#endif
#endif
    outPosition = position.xyz;
    outChunkPosition = chunk >= 0 ? position * chunkData.chunks[chunk].intoChunk : vec3(0.0);
#if defined(SURFACE_MIRROR)
    gl_Position = frame.mirrorViewProjection * position;
#elif defined(SURFACE_CASTER)
    // The light's matrix, as shadow_vertex.glsl picks it.
    mat4 light = draw.cascade < 0 ? frame.probeSunMatrix
        : draw.cascade < 4 ? frame.shadowMatrices[draw.cascade] : shadowTiles[draw.cascade - 4].matrix;
    gl_Position = light * position;
#else
    gl_Position = frame.viewProjection * position;
#endif

    // The shift moves clip x and y by itself times w; see Renderer.WriteUniforms.
    outClipNow = vec3(gl_Position.xy - frame.finish.zw * gl_Position.w, gl_Position.w);
    outClipBefore = (frame.previousViewProjection * placedBefore(position)).xyw;
}
