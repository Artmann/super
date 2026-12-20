#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface_vertex.glsl"
#include "pond_waves.glsl"

// The pond's water rises and falls in a slow swell, which laps at the shore.
// shaderParameters[0].x is how tall the swell is, in metres.
vec3 vertexOffset(SurfaceVertex vertex) {
    return vec3(0.0, pondSwell(vertex.position.xz, vertex.time, shaderParameter(0).x).x, 0.0);
}
