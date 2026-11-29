#version 460

// White where the reference depth given as push constants passes the comparing sampler's test against the depth
// map, black where it fails. The GPU layer's tests draw with it.
layout(location = 0) in vec2 inUv;

layout(set = 0, binding = 0) uniform sampler2DShadow depthMap;

#include "constants.glsl"
layout(CONSTANTS) uniform Constants {
    float reference;
} constants;

layout(location = 0) out vec4 outColor;

void main() {
    float lit = texture(depthMap, vec3(inUv, constants.reference));
    outColor = vec4(vec3(lit), 1.0);
}
