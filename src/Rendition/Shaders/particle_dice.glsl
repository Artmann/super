// The dice simulated particles roll: the same bits as ParticleHash and ParticleDice in Super, so a particle gets the same
// random numbers on the GPU as it would on the CPU. A particle's number comes from its emitter's seed, which the CPU
// works out from the key and the emitter's own seed, and its birth number. Each node rolls with its own salt.
#ifndef PARTICLE_DICE_GLSL
#define PARTICLE_DICE_GLSL

const float PARTICLE_TAU = 6.28318530717958647692;

// Mixes the bits of a number thoroughly, so neighbouring inputs give unrelated outputs.
uint particleHash(uint x) {
    x ^= x >> 16u;
    x *= 0x7FEB352Du;
    x ^= x >> 15u;
    x *= 0x846CA68Bu;
    x ^= x >> 16u;
    return x;
}

// The number the dice of the particle born birth-th are rolled from.
uint particleNumber(uint emitterSeed, uint birth) {
    return particleHash(emitterSeed + birth * 0x85EBCA6Bu);
}

// A number from 0 up to 1. Each channel is independent of the others.
float particleRoll(uint particle, uint salt, uint channel) {
    return float(particleHash(particle + (salt + channel) * 0x9E3779B9u) >> 8u) * (1.0 / 16777216.0);
}

// A number from -1 up to 1.
float particleSigned(uint particle, uint salt, uint channel) {
    return 2.0 * particleRoll(particle, salt, channel) - 1.0;
}

// A direction with every way equally likely. It takes this channel and the next.
vec3 particleDirection(uint particle, uint salt, uint channel) {
    float y = particleSigned(particle, salt, channel);
    float angle = particleRoll(particle, salt, channel + 1u) * PARTICLE_TAU;
    float across = sqrt(max(1.0 - y * y, 0.0));
    return vec3(across * cos(angle), y, across * sin(angle));
}

#endif
