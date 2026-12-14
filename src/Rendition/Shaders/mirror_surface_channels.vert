#version 460
#extension GL_GOOGLE_include_directive : require
// mirror_surface.vert, also passing on a generated mesh's channels to surface shaders that read them.
#define SURFACE_MIRROR
#define SURFACE_CHANNELS
#include "gbuffer_vertex.glsl"
