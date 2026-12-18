// The ops a simulated emitter compiles to, run on the GPU the way the nodes run on the CPU for stateless particles: see
// ParticleCompiler and ParticleStages in Super. Spawn ops place a particle and give it its start speed, update ops step
// its flight with the forces, and write ops move and colour it from its age when it is drawn.
//
// The forces are stepped in closed form, the way ParticleStages works out a whole flight, so steps of any length add up
// to the same flight. Motions and looks are worked out from the age alone, so they never drift.
//
// Define PARTICLE_OPS_SET, PARTICLE_OPS_BINDING and PARTICLE_TABLES_BINDING before including this file.
#ifndef PARTICLE_OPS_GLSL
#define PARTICLE_OPS_GLSL

#include "particle_dice.glsl"

// One op, 48 bytes: ParticleOp in Rendition.
struct ParticleOp {
    uint code;
    uint salt;
    uint table;
    uint tableCount;
    vec4 a;
    vec4 b;
};

layout(std430, set = PARTICLE_OPS_SET, binding = PARTICLE_OPS_BINDING) readonly buffer ParticleOps {
    ParticleOp ops[];
} particleOps;

// Stops, easing curves and triangle corners, which ops point into.
layout(std430, set = PARTICLE_OPS_SET, binding = PARTICLE_TABLES_BINDING) readonly buffer ParticleTables {
    vec4 rows[];
} particleTables;

// The op codes, in the order of ParticleOpCode.
const uint PARTICLE_SHAPE_POINT = 0u;
const uint PARTICLE_SHAPE_LINE = 1u;
const uint PARTICLE_SHAPE_BOX = 2u;
const uint PARTICLE_SHAPE_DISC = 3u;
const uint PARTICLE_SHAPE_SPHERE = 4u;
const uint PARTICLE_SHAPE_TRIANGLES = 5u;
const uint PARTICLE_SPEED_VELOCITY = 6u;
const uint PARTICLE_SPEED_OUTWARD = 7u;
const uint PARTICLE_SPEED_SCATTER = 8u;
const uint PARTICLE_SPEED_CONE = 9u;
const uint PARTICLE_FORCE_GRAVITY = 10u;
const uint PARTICLE_FORCE_DRAG = 11u;
const uint PARTICLE_FORCE_WIND = 12u;
const uint PARTICLE_MOTION_WOBBLE = 13u;
const uint PARTICLE_MOTION_SWIRL = 14u;
const uint PARTICLE_LOOK_SIZE = 15u;
const uint PARTICLE_LOOK_GRADIENT = 16u;
const uint PARTICLE_LOOK_GRADIENT_BETWEEN = 17u;
const uint PARTICLE_LOOK_OPACITY_STOPS = 18u;
const uint PARTICLE_LOOK_OPACITY = 19u;
const uint PARTICLE_LOOK_GLOW = 20u;
const uint PARTICLE_LOOK_FADE = 21u;
const uint PARTICLE_LOOK_FLICKER = 22u;
const uint PARTICLE_LOOK_SPIN = 23u;

// A live particle, 64 bytes. birth_flags holds its birth number, whether it is alive, and the number its dice are
// rolled from. previousPosition is where it was before the last step, to blend between when drawn.
struct ParticleState {
    vec4 position_age;
    vec4 velocity_lifetime;
    vec4 previousPosition;
    uvec4 birth_flags;
};

// What the look ops shape: everything about a particle but where it is.
struct ParticleLook {
    float size;
    vec3 color;
    float opacity;
    float rotation;
    float glow;
};

// A level direction round the middle, which way is out for the shapes that have no better one.
vec3 particleAround(uint particle, uint salt) {
    float angle = particleRoll(particle, salt, 0u) * PARTICLE_TAU;
    return vec3(cos(angle), 0.0, sin(angle));
}

vec3 particleTurned(vec4 q, vec3 v) {
    return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}

// Where a particle starts in the emitter's space, and which way is out from the middle.
void particleShape(ParticleOp op, uint particle, out vec3 start, out vec3 outward) {
    uint salt = op.salt;
    start = vec3(0.0);
    outward = particleAround(particle, salt);
    if (op.code == PARTICLE_SHAPE_LINE) {
        start = vec3((particleRoll(particle, salt, 1u) - 0.5) * op.a.x, 0.0, 0.0);
        outward = normalize(outward * vec3(0.35, 0.0, 1.0));
    } else if (op.code == PARTICLE_SHAPE_BOX) {
        start = (vec3(particleRoll(particle, salt, 1u), particleRoll(particle, salt, 2u), particleRoll(particle, salt, 3u)) - vec3(0.5)) * op.a.xyz;
        vec3 level = vec3(start.x, 0.0, start.z);
        if (dot(level, level) > 1e-8) {
            outward = normalize(level);
        }
    } else if (op.code == PARTICLE_SHAPE_DISC) {
        start = outward * (op.a.x * sqrt(particleRoll(particle, salt, 1u)));
    } else if (op.code == PARTICLE_SHAPE_SPHERE) {
        outward = particleDirection(particle, salt, 1u);
        start = outward * (op.a.x * pow(particleRoll(particle, salt, 3u), 1.0 / 3.0));
    } else if (op.code == PARTICLE_SHAPE_TRIANGLES) {
        // The first triangle whose running area reaches the roll's share of the whole, then a point in it, folded back
        // over the diagonal when it's past it.
        float target = particleRoll(particle, salt, 1u) * op.a.x;
        uint low = 0u;
        uint high = op.tableCount - 1u;
        while (low < high) {
            uint middle = (low + high) / 2u;
            if (particleTables.rows[op.table + middle * 3u].w < target) {
                low = middle + 1u;
            } else {
                high = middle;
            }
        }

        vec3 a = particleTables.rows[op.table + low * 3u].xyz;
        vec3 ab = particleTables.rows[op.table + low * 3u + 1u].xyz - a;
        vec3 ac = particleTables.rows[op.table + low * 3u + 2u].xyz - a;
        float u = particleRoll(particle, salt, 2u);
        float v = particleRoll(particle, salt, 3u);
        if (u + v > 1.0) {
            u = 1.0 - u;
            v = 1.0 - v;
        }

        start = a + ab * u + ac * v;
        vec3 normal = cross(ab, ac);
        if (dot(normal, normal) > 1e-12) {
            outward = normalize(normal);
        }
    }
}

// What a start speed op adds to a particle's speed, in the emitter's space.
vec3 particleSpeed(ParticleOp op, uint particle, vec3 outward) {
    uint salt = op.salt;
    if (op.code == PARTICLE_SPEED_VELOCITY) {
        return op.a.w > 0.0 ? op.a.xyz * (1.0 + op.a.w * particleSigned(particle, salt, 0u)) : op.a.xyz;
    }

    if (op.code == PARTICLE_SPEED_OUTWARD) {
        return outward * (op.a.x * (0.5 + particleRoll(particle, salt, 0u)));
    }

    if (op.code == PARTICLE_SPEED_SCATTER) {
        return particleDirection(particle, salt, 0u) * (op.a.x * particleRoll(particle, salt, 2u));
    }

    if (op.code == PARTICLE_SPEED_CONE) {
        // A direction in a cone round +y, turned to point along the cone's own axis.
        float y = 1.0 - particleRoll(particle, salt, 0u) * op.a.x;
        float around = particleRoll(particle, salt, 1u) * PARTICLE_TAU;
        float across = sqrt(max(1.0 - y * y, 0.0));
        vec3 local = vec3(across * cos(around), y, across * sin(around));
        return particleTurned(op.b, local) * (op.a.y * (0.75 + 0.5 * particleRoll(particle, salt, 2u)));
    }

    return vec3(0.0);
}

// A particle born with the spawn ops first to first + count: placed by its shape, thrown by its start speeds, both
// turned into the world by toWorld, and given its lifetime.
ParticleState particleSpawn(uint first, uint count, uint particle, uint birth, mat4 toWorld, float lifetime, float lifetimeSpread) {
    vec3 start = vec3(0.0);
    vec3 outward = vec3(1.0, 0.0, 0.0);
    vec3 velocity = vec3(0.0);
    for (uint i = first; i < first + count; i++) {
        ParticleOp op = particleOps.ops[i];
        if (op.code <= PARTICLE_SHAPE_TRIANGLES) {
            particleShape(op, particle, start, outward);
        } else {
            velocity += particleSpeed(op, particle, outward);
        }
    }

    vec3 position = (toWorld * vec4(start, 1.0)).xyz;
    ParticleState s;
    s.position_age = vec4(position, 0.0);
    s.velocity_lifetime = vec4((toWorld * vec4(velocity, 0.0)).xyz, lifetime * (1.0 + lifetimeSpread * particleSigned(particle, 0u, 1u)));
    s.previousPosition = vec4(position, 0.0);
    s.birth_flags = uvec4(birth, 1u, particle, 0u);
    return s;
}

// Steps a particle's flight on by this many seconds with the update ops first to first + count. The forces add up to
// one drag and one steady pull; wind is a push of the drag times its speed. With drag k and pull g the travel is
// v (1 - e^-kt) / k plus g (t - that) / k, and without drag it is v t + g t² / 2.
void particleUpdate(uint first, uint count, float seconds, inout ParticleState s) {
    uint particle = s.birth_flags.z;
    float drag = 0.0;
    vec3 pull = vec3(0.0);
    for (uint i = first; i < first + count; i++) {
        ParticleOp op = particleOps.ops[i];
        if (op.code == PARTICLE_FORCE_GRAVITY) {
            pull += op.a.w > 0.0 ? op.a.xyz * (1.0 + op.a.w * particleSigned(particle, op.salt, 0u)) : op.a.xyz;
        } else if (op.code == PARTICLE_FORCE_DRAG) {
            drag += op.a.x;
        } else if (op.code == PARTICLE_FORCE_WIND) {
            pull += op.a.xyz * op.a.w;
        }
    }

    vec3 position = s.position_age.xyz;
    vec3 velocity = s.velocity_lifetime.xyz;
    s.previousPosition = vec4(position, 0.0);
    if (drag > 0.0) {
        float kept = exp(-drag * seconds);
        float travelled = (1.0 - kept) / drag;
        position += velocity * travelled + pull * ((seconds - travelled) / drag);
        velocity = velocity * kept + pull * ((1.0 - kept) / drag);
    } else {
        position += velocity * seconds + pull * (0.5 * seconds * seconds);
        velocity += pull * seconds;
    }

    s.position_age = vec4(position, s.position_age.w + seconds);
    s.velocity_lifetime.xyz = velocity;
}

float particleWobbleAxis(uint particle, uint salt, uint channel, float w, float age) {
    float a = particleRoll(particle, salt, channel) * PARTICLE_TAU;
    float b = particleRoll(particle, salt, channel + 1u) * PARTICLE_TAU;
    return 0.6 * (sin(w * age + a) - sin(a)) + 0.4 * (sin(2.3 * w * age + b) - sin(b));
}

// Where the motion ops first to first + count move a particle from where its flight put it, round the emitter's middle
// and upright axis in the world.
vec3 particleMoved(uint first, uint count, uint particle, float age, vec3 position, vec3 centre, vec3 up) {
    for (uint i = first; i < first + count; i++) {
        ParticleOp op = particleOps.ops[i];
        if (op.code == PARTICLE_MOTION_WOBBLE) {
            float w = PARTICLE_TAU * op.a.w;
            vec3 wobble = vec3(
                particleWobbleAxis(particle, op.salt, 0u, w, age),
                particleWobbleAxis(particle, op.salt, 2u, w, age),
                particleWobbleAxis(particle, op.salt, 4u, w, age));
            position += wobble * op.a.xyz;
        } else if (op.code == PARTICLE_MOTION_SWIRL) {
            float angle = op.a.x * PARTICLE_TAU * age;
            vec3 v = position - centre;
            float c = cos(angle);
            float s = sin(angle);
            position = centre + v * c + cross(up, v) * s + up * (dot(up, v) * (1.0 - c));
        }
    }

    return position;
}

// The colour or opacity in x of a table of stops, rows of a value and the life it is at in w, at this life.
vec3 particleStops(uint table, uint count, float life) {
    if (life <= particleTables.rows[table].w) {
        return particleTables.rows[table].xyz;
    }

    for (uint i = 1u; i < count; i++) {
        vec4 to = particleTables.rows[table + i];
        if (life <= to.w) {
            vec4 from = particleTables.rows[table + i - 1u];
            float span = to.w - from.w;
            return mix(from.xyz, to.xyz, span > 0.0 ? (life - from.w) / span : 1.0);
        }
    }

    return particleTables.rows[table + count - 1u].xyz;
}

// An easing curve of evenly spaced points, at this life.
float particleCurve(uint table, uint count, float life) {
    float at = clamp(life, 0.0, 1.0) * float(count - 1u);
    uint below = min(uint(at), count - 1u);
    uint above = min(below + 1u, count - 1u);
    return mix(particleTables.rows[table + below].x, particleTables.rows[table + above].x, at - float(below));
}

float particleSmoothStep(float x) {
    float t = clamp(x, 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

// How the look ops first to first + count make a particle look at this age and fraction of its life, starting from
// one metre wide, white and solid, turned by rotation.
ParticleLook particleLook(uint first, uint count, uint particle, float age, float life, float rotation) {
    ParticleLook look = ParticleLook(1.0, vec3(1.0), 1.0, rotation, 0.0);
    for (uint i = first; i < first + count; i++) {
        ParticleOp op = particleOps.ops[i];
        uint salt = op.salt;
        switch (op.code) {
            case PARTICLE_LOOK_SIZE: {
                float eased = op.tableCount > 0u ? particleCurve(op.table, op.tableCount, life) : clamp(life, 0.0, 1.0);
                look.size *= mix(op.a.x, op.a.y, eased) * (1.0 + op.a.z * particleSigned(particle, salt, 0u));
                break;
            }
            case PARTICLE_LOOK_GRADIENT:
                look.color *= particleStops(op.table, op.tableCount, life);
                break;
            case PARTICLE_LOOK_GRADIENT_BETWEEN:
                look.color *= mix(
                    particleStops(op.table, op.tableCount, life),
                    particleStops(uint(op.b.x), uint(op.b.y), life),
                    particleRoll(particle, salt, 0u));
                break;
            case PARTICLE_LOOK_OPACITY_STOPS:
                look.opacity *= particleStops(op.table, op.tableCount, life).x;
                break;
            case PARTICLE_LOOK_OPACITY:
                look.opacity *= op.a.x;
                break;
            case PARTICLE_LOOK_GLOW:
                look.glow = op.a.x;
                break;
            case PARTICLE_LOOK_FADE: {
                float fadeIn = op.a.x > 0.0 ? particleSmoothStep(life / op.a.x) : 1.0;
                float fadeOut = op.a.y > 0.0 ? 1.0 - particleSmoothStep((life - (1.0 - op.a.y)) / op.a.y) : 1.0;
                look.opacity *= fadeIn * fadeOut;
                break;
            }
            case PARTICLE_LOOK_FLICKER:
                look.opacity *= 1.0 - op.a.x * (0.5 + 0.5 * sin(PARTICLE_TAU * op.a.y * age + particleRoll(particle, salt, 0u) * PARTICLE_TAU));
                break;
            case PARTICLE_LOOK_SPIN:
                look.rotation += op.a.x * particleSigned(particle, salt, 0u) * age;
                break;
        }
    }

    return look;
}

#endif
