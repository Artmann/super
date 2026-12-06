// Inputs for a game's compute shader that writes an image. Declare a local workgroup size and a main function. Storage
// buffers go at bindings from 1 in set 0.
#include "game_compute_parameters.glsl"

layout(rgba8, set = 0, binding = 0) uniform image2D outputImage;
