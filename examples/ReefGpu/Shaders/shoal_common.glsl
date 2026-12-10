// What the shoal's compute shaders share: the fish, the grid they're sorted into and the water they keep to. The
// layouts must match Shoal.cs. computeParameters.value.x is the step's length, in seconds.
#include "game_compute_parameters.glsl"
#include "placings.glsl"

layout(local_size_x = 64) in;

const float Cell = 5.0;          // ShoalBuffers.Cell
const uint MaxNeighbours = 14u;  // As Reef's Boids, from here down.
const float SeparationWeight = 3.2;
const float AlignmentWeight = 1.3;
const float CohesionWeight = 0.9;
const float TargetWeight = 0.35;
const float MaxTurn = 7.0;
const float StrokesPerMetre = 2.4;
const float SwimAmplitude = 0.09;
const float BoundsWeight = 2.5;   // As Reef's ReefBounds, from here down.
const float GroundClearance = 2.5;
const float SurfaceClearance = 3.0;
const float SeabedHighest = 3.6;

struct Fish {
    vec3 position;
    uint species;
    vec3 velocity;
    uint school;
    vec4 phase; // x: how far into its stroke. yzw unused.
};

// A fish as the others see it this step.
struct Neighbour {
    vec4 position; // w: the school, as a float.
    vec4 velocity;
};

struct Kind {
    float bodyLength;
    float minSpeed;
    float maxSpeed;
    float personal;
    float sight;
    float unused0;
    float unused1;
    float unused2;
};

layout(std430, set = 0, binding = 1) buffer Fishes { Fish items[]; } fish;
layout(std430, set = 0, binding = 2) buffer Snapshot { Neighbour items[]; } snapshot;
layout(std430, set = 0, binding = 3) readonly buffer Kinds { Kind items[]; } species;
layout(std430, set = 0, binding = 4) readonly buffer Schools { vec4 targets[]; } schools;
layout(std430, set = 0, binding = 5) readonly buffer Water {
    float radius;
    float surface;
    int columns;
    int layers;
    uint count;
    int cellCapacity;
    vec2 unused;
} water;
layout(std430, set = 0, binding = 6) buffer CellCounts { uint items[]; } cellCounts;
layout(std430, set = 0, binding = 7) buffer Cells { uint items[]; } cells;
layout(std430, set = 0, binding = 8) buffer Placings { Placing copies[]; } placings;

// Reef's Seabed.Height.
float seabedHeight(float x, float z) {
    return 2.2 * sin(x * 0.045 + 1.0) * cos(z * 0.038)
        + 1.1 * sin(x * 0.11 + z * 0.07)
        + 0.3 * sin(x * 0.31 - z * 0.27);
}

// The grid cell a point is in, as column, layer and row, kept inside the grid.
ivec3 cellOf(vec3 position) {
    ivec3 cell = ivec3(floor(vec3(position.x + water.radius, position.y, position.z + water.radius) / Cell)) + 1;
    return clamp(cell, ivec3(0), ivec3(water.columns - 1, water.layers - 1, water.columns - 1));
}

uint cellIndex(ivec3 cell) {
    return uint((cell.z * water.layers + cell.y) * water.columns + cell.x);
}
