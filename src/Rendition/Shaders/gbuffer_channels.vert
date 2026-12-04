#version 460
#extension GL_GOOGLE_include_directive : require
// gbuffer.vert, also passing on a generated mesh's channels to surface shaders that read them; see channels.glsl.
#define SURFACE_CHANNELS
#include "gbuffer_vertex.glsl"
