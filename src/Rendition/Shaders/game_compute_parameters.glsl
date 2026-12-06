// Parameters for a game's compute shader that reads and writes only storage buffers. Declare a local workgroup size,
// the buffers, each at its own binding in set 0, and a main function.
#include "constants.glsl"

layout(CONSTANTS) uniform GameComputeParameters {
    vec4 value;
} computeParameters;
