// Inputs for a game's compute shader. Declare a local workgroup size and a main function.
#include "constants.glsl"

layout(rgba8, set = 0, binding = 0) uniform image2D outputImage;

layout(CONSTANTS) uniform GameComputeParameters {
    vec4 value;
} computeParameters;
