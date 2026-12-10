// What a game's compute shader writes for each copy of a placed draw: where the copy stands, as a model matrix, and how
// it swims, as amplitude, body length and phase in xyz. w is not read. Must match PlacedDraw.PlacingSize and
// placed_count.comp and placed_write.comp. Declare the buffer with it, such as:
//     layout(std430, set = 0, binding = 1) buffer Fish { Placing copies[]; } fish;
struct Placing {
    mat4 model;
    vec4 swim;
};
