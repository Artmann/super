#version 460
#extension GL_GOOGLE_include_directive : require

// The ambient occlusion below full resolution, whose passes after it read back the surface each pixel was traced for.
#define KEEPS_SURFACE

#include "ao_trace.glsl"
