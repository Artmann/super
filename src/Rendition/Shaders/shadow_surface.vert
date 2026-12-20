#version 460
#extension GL_GOOGLE_include_directive : require
// Places a surface shader built for the shadow maps; see CasterShaders in Passes/ShadowPass.cs.
#define SURFACE_CASTER
#include "gbuffer_vertex.glsl"
