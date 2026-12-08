// For the vertex part of a surface shader: Shaders/name.surface.vert beside name.frag. It includes this and defines
//
//     vec3 vertexOffset(SurfaceVertex vertex);
//
// which returns how far to move the vertex, in world metres. The build compiles the file for the G-buffer pass, for
// meshes with channels and for the shadow maps, so shadows follow. It may call shaderParameter, shaderTexture,
// shaderLayer, shaderFrameValue, shaderFrameTexture and shaderFrameData, and reads frame as any shader does. Textures
// are read at their finest level. Include GL_GOOGLE_include_directive in the file that includes this.
#ifndef SURFACE_VERTEX_GLSL
#define SURFACE_VERTEX_GLSL
#extension GL_EXT_nonuniform_qualifier : require
#define SURFACE_VERTEX

struct SurfaceVertex {
    vec3 position; // in the world, after the skin, the copy's placing and the wind
    vec3 local;    // as the mesh holds it
    vec3 normal;   // in the world, unit length
    vec2 uv;
    vec2 uv2;
    float time;    // the frame's, or last frame's when asked where the vertex was. Use it rather than frame.time.
};

vec3 vertexOffset(SurfaceVertex vertex);

// A file that defines SURFACE_VERTEX_UVS before it includes this also defines vertexUvs, which changes the two UV sets
// the fragment part reads as inUv and inUv2, so it can hand over what it worked out for the vertex. It is given the
// vertex as vertexOffset is, before the move.
#ifdef SURFACE_VERTEX_UVS
void vertexUvs(SurfaceVertex vertex, inout vec2 uv, inout vec2 uv2);
#endif

#ifdef SURFACE_SHADOW
#include "shadow_vertex.glsl"
#else
#include "gbuffer_vertex.glsl"
#endif

#endif
