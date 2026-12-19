// What the passes that step and draw simulated particle pools share. Each job is one pool drawn this frame: its run of
// the state buffer, its emitter's ops, the steps it takes and how it is drawn. See SimulatedParticles.cs and
// "Simulated particles" in docs/design/surfaces.md.
#ifndef PARTICLE_POOL_GLSL
#define PARTICLE_POOL_GLSL

#include "constants.glsl"

#define PARTICLE_OPS_SET 0
#define PARTICLE_OPS_BINDING 1
#define PARTICLE_TABLES_BINDING 2
#include "particle_ops.glsl"

// A pass that works in blocks of its own sets its threads to a workgroup first, as particle_sort.comp does.
#ifndef POOL_LOCAL_SIZE
#define POOL_LOCAL_SIZE 64
#endif
layout(local_size_x = POOL_LOCAL_SIZE) in;

// Must match GpuJob in SimulatedJobs.cs.
struct PoolJob {
    mat4 toWorld;         // The emitter's transform, its offset in the effect taken in.
    vec4 centreBlend;     // xyz: the emitter's middle in the world; w: how far to blend from the state before the last.
    vec4 upDrawBack;      // xyz: the emitter's upright axis; w: seconds the drawn age is behind the last state's.
    vec4 life;            // x: lifetime; y: its spread; z and w: the birth's A and B.
    vec4 facing;          // The turn that tilts a flat sprite.
    vec4 sprite;          // x: flipbook frames a second; y: stretch seconds; z: start angle; w: 1 when z is set.
    uvec4 range;          // x: first slot; y: slots; z: where its sort keys start; w: how many keys, a power of two.
    uvec4 spawnUpdate;    // x, y: first spawn op and how many; z, w: first update op and how many.
    uvec4 writeSeed;      // x, y: first write op and how many; z: the emitter's seed; w: the birth's kind.
    uvec4 steps;          // x: first step; y: how many; z: 1 to start the pool again; w: the count births are of.
    ivec4 spriteIds;      // x: texture index plus one, or 0 for none; y: its generation; z: flags; w: 1 to pick a frame.
    ivec4 book;           // x: flipbook columns; y: rows.
    uvec4 events;         // A pool started by another's events: x: where its events sit, or POOL_NONE; y: the most it
                          // takes a frame; z: particles each; w: its generation, how many pools up its first one is.
    uvec4 links;          // Where this pool's hits go and the most there, x and y, and its deaths, z and w; POOL_NONE for none.
};

// No pool: a pool started by nothing, or one whose events start nothing.
const uint POOL_NONE = 0xFFFFFFFFu;

// Must match GpuStep in SimulatedJobs.cs.
struct PoolStep {
    vec4 times;    // x: seconds long; y: from the end of the step back to the first birth's share of the time.
    uvec4 births;  // x: the first birth's number, low 32 bits; y: how many are born; z: the first birth's slot.
};

// The birth kinds, in the order of ParticleBirthKind.
const uint POOL_BURST = 0u;
const uint POOL_OVER = 1u;
const uint POOL_PULSES = 2u;
const uint POOL_RATE = 3u;

// What a dispatch works on, in the shaders that define POOL_PARAMETERS, since a block no shader reads is dropped on
// the web. value: x is the mode or the sort's block size, y the sort's distance.
#ifdef POOL_PARAMETERS
layout(CONSTANTS) uniform PoolParameters {
    ivec4 value;
    vec4 eye;
    vec4 forward;
} parameters;
#endif

bool poolAlive(ParticleState s) {
    return s.birth_flags.y != 0u;
}

// The particle's age when drawn: the last state's, less the part of the last step not yet reached.
float poolDrawnAge(PoolJob job, ParticleState s) {
    return max(s.position_age.w - job.upDrawBack.w, 0.0);
}

// Where a particle is drawn: blended between its last two states, then moved by the motions at its drawn age.
vec3 poolDrawnPosition(PoolJob job, ParticleState s) {
    vec3 flown = mix(s.previousPosition.xyz, s.position_age.xyz, job.centreBlend.w);
    return particleMoved(job.writeSeed.x, job.writeSeed.y, s.birth_flags.z, poolDrawnAge(job, s), flown, job.centreBlend.xyz, job.upDrawBack.xyz);
}

#endif
