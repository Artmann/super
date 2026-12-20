#version 460
#extension GL_GOOGLE_include_directive : require
// shadow_surface.vert for shadow parts that read a mesh's channels.
#define SURFACE_CASTER
#define SURFACE_CHANNELS
#include "gbuffer_vertex.glsl"
