#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface_vertex.glsl"

// A flag in the wind: still at the pole (uv.x of 0) and waving more the further out. The material chooses how far, in
// metres, in shaderParameters[0].x.
vec3 vertexOffset(SurfaceVertex vertex) {
    float wave = sin(vertex.uv.x * 9.0 - vertex.time * 5.0);
    return vec3(0.0, 0.0, wave * vertex.uv.x * shaderParameter(0).x);
}
