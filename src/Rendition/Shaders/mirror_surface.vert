#version 460
#extension GL_GOOGLE_include_directive : require
// gbuffer.vert seen from the planar reflection's mirrored camera, for surface shaders built for the mirror; see
// MirrorPipeline.cs.
#define SURFACE_MIRROR
#include "gbuffer_vertex.glsl"
