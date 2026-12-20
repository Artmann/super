#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface_vertex.glsl"
#include "pond_waves.glsl"

// The pond's water rises and falls in ripples. shaderParameters[0].x is how tall they are, in metres.
vec3 vertexOffset(SurfaceVertex vertex) {
    return vec3(0.0, pondWave(vertex.position.xz, vertex.time, shaderParameter(0).x).x, 0.0);
}
