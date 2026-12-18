# Simulated particles (issue #18)

## Intent

Particles today are stateless.
The CPU works out each particle from its key and its age in closed form (`ParticleStages`), sorts them and uploads at most 32,768 a frame.
That keeps replays exact.
It also means a particle can't hit the scene, can't start a new particle when it lands or dies, and can't scale past tens of thousands.

Issue #18 asks for sparks off an anvil that bounce off the floor and walls, a campfire with flipbook flames and embers, rain that splashes where it lands, a sword trail, and 100k particles at a measured cost.

The user picked GPU simulation the way Unreal's Niagara does it.
Each emitter keeps a pool of particles on the GPU, and compute shaders spawn, step and retire them.
They want both things that come with it:

- Particles that collide with anything on screen, and that set off events when they hit or die.
- A structure Unreal and Unity users recognise: spawn and update stages built from modules, and renderers for sprites, ribbons and meshes.

## Goals

- `ParticleEmitter.Simulated()` turns an emitter into one that steps on the GPU every tick.
- Every existing node also works on a simulated emitter, with the same meaning.
- New nodes that need state:
  - collision against the depth buffer (`Collide`)
  - events on hit and on death that start a child emitter (`OnHit`, `OnDeath`)
  - continuous emission (`Rate`)
  - curl noise, attractors and a vortex
  - ribbons (`Ribbon`)
  - mesh particles (`Mesh`)
- 100k simulated particles on screen at a cost measured and written in `profiling.md`.
- Examples for each case the issue names: anvil sparks, a campfire, rain with splashes, a sword trail.
- Docs: `views.md` (Particles), `rendering.md`, `design/` (a Particles section) and `roadmap.md`.

## Non-goals

- Gameplay reading particles. Particles stay visual only, and headless runs skip them.
- A visual node editor or user-written GPU modules. A module is a node from the fixed set.
- Particles casting shadows, lighting the scene, or showing in reflections. These stay follow-ups.
- Fluid or grid simulations (Niagara Fluids).

## Anti-goals

- **Breaking anything.** The change is additive, at the user's request.
  Every existing call, node and component behaves as it does today, and an emitter that isn't `Simulated()` is still worked out on the CPU from its age, as exactly as now.
  Deprecating something with `[Obsolete]` is allowed if a newer way replaces it. No deprecation is planned.
- **Losing repeatable shots.** `--record`, `--screenshot` and the picture tests must give the same frames on the same machine run after run, with simulated particles in them.
- **A second, unrelated API.** Simulated emitters are built with the same `ParticleEmitter` builder, drawn with the same `view.Effects.Particles` calls and the same `Emitter` and `Burst` components.

## Constraints

- Backends: Vulkan, D3D12 and WebGPU through `GpuDevice` and `CommandList`.
  Compute, storage buffers, `DrawIndirect` and buffers that are vertex, storage and indirect at once are already there; `PlacedCopies` and `PlacedPasses` use the same pattern for compute-placed copies.
- Descriptor setup goes through `Descriptors` (CLAUDE.md). Roe must stay clean, with no new duplicates.
- The view API is immediate mode: a game calls `view.Effects.Particles(key, effect, transform, age)` every frame it wants the effect drawn.
- Particles blend in one back-to-front order with glass, in `TransparentPass`.

## Approaches

- **A. Stateless on the GPU.** Run today's closed-form maths in a compute shader.
  This keeps replays exact and reaches 100k, and collision with known shapes can be solved directly.
  It can't collide with arbitrary geometry, which the user wants.
- **B. Stateful GPU simulation, like Niagara** (chosen).
  Pools on the GPU, stepped every tick, colliding against the depth buffer, with events, ribbons and mesh renderers.
  The cost is that replays are exact only on the same machine, because they run the same ticks, and that an effect seen first mid-life has to be warmed up.
- **C. Replace the stateless system with B.**
  This would give one system instead of two, but breaks the exact-replay promise for effects that don't need simulation, and the user asked for additive.

The user chose B, added beside today's stateless particles: opt in with `.Simulated()`.

## Design

### The API

```csharp
static readonly ParticleEmitter Splash = new ParticleEmitter(count: 4_000, lifetime: 0.3f)
    .Simulated()
    .Cone(Vector3.UnitY, 0.6f, 1.5f)
    .Gravity(9.8f)
    .Size(0.04f, 0.01f);

static readonly ParticleEmitter Rain = new ParticleEmitter(count: 20_000, lifetime: 2f)
    .Simulated()
    .Rate(10_000f)                    // ten thousand drops a second, for as long as it's drawn
    .FromBox(new Vector3(30f, 0f, 30f))
    .Velocity(new Vector3(0f, -9f, 0f), 0.1f)
    .Collide(bounce: 0f)              // stop on anything on screen
    .OnHit(Splash, count: 6)          // and splash there, six drops a splash
    .Sprite(rainSprite with { StretchSeconds = 0.03f });

view.Effects.Particles(RainKey, Rain, sky, age);
```

- `Simulated()` is a settings node, like `Seed`.
  Calling one of the new stateful nodes on an emitter that isn't simulated throws, with a message saying to call `.Simulated()` first.
  This follows how the builder already throws on out-of-range settings, and it keeps the existing stateless emitters exactly as they are.
- `count` is the pool size of a simulated emitter: the most particles alive at once.
  A spawn that finds the pool full is dropped.
  The constructor's limit rises from 32,768 to 262,144, the whole simulated budget, so `new ParticleEmitter(100_000, 2f).Simulated()` works (call made in review).
  A stateless emitter above 32,768 is not an error: a frame already drops stateless particles past 32,768, as `views.md` says, and the existing constructor test moves to the new limit.
- `Rate(perSecond)` emits steadily for as long as the effect is drawn.
  It is a timing node, so it replaces `Burst`, `Over` or `Pulses`, which keep their meaning on simulated emitters.
  An emitter with `Rate` never ends: its `Duration` is infinite.
  `Burst` (the component) refuses an effect that never ends, with a message saying to use `Emitter` (call made in review).
- `Collide(bounce, friction, onHit)` collides with the depth buffer.
  `onHit` is what a particle does when it hits: `Bounce` (the default), `Stick` or `Die`.
  The existing `Bounce(floor, …)` stays and works on simulated emitters as an exact level floor, which catches particles off screen too.
- `OnHit(child, count)` and `OnDeath(child, count)` start `count` of the child emitter's particles where the parent hit or died, with the parent's velocity available to the child's speed nodes.
  The child must be simulated, and its own `count` is its pool size, as for every simulated emitter, so `OnHit(Splash, count: 6)` makes six drops a splash out of a `Splash` pool of, say, 4,000 (call made in review).
  `OnHit` needs `Collide` or `Bounce`.
- `CurlNoise(strength, scale)`, `Attract(point, strength)` and `Vortex(axis, turnsPerSecond)` are new forces.
  `point` and `axis` are in the emitter's space.
- `Ribbon(width)` draws the particles as one strip joined in birth order, as Niagara's ribbon renderer does, so an emitter on a sword that spawns at a steady `Rate` with no speed leaves a trail.
  The existing look nodes (`Color`, `Gradient`, `Opacity`, `Fade`, `Glow`, `Sprite`) shade the strip along its length.
- `Mesh(model)` draws each particle as a model, turned by its spin, for debris.
- `ToString()` lists the new nodes like the old ones.

### What changes for an effect that is simulated

These go in `views.md`:

- New particles are born where the effect is drawn now, and then move on their own in the world.
  A moving torch leaves its smoke behind, where a stateless emitter's whole puff moves with it.
- An effect seen for the first time partway through its life is warmed up.
  It is simulated from age 0 up to the age passed in, capped at a few seconds of steps, which is Niagara's warm-up.
  The same happens after loading a save and after hot reload, so a fire is already burning.
- Pausing stops it, and slow motion slows it, because it steps on game ticks.
- Passing a smaller age than last frame, as a rewind does, restarts it and warms it up again.
- Exact replays hold on the same machine.
  Another GPU or driver may differ slightly, because of floating-point differences and the collision depth.
- Collision only sees what is on screen.
  A particle off screen or behind something that hides it from the camera falls through, as in Niagara and VFX Graph.
  `Bounce`'s level floor doesn't have this limit.

### How it runs

- **Pools.**
  The renderer keeps one pool for each simulated emitter it is asked to draw, keyed by the draw's key and the emitter's place in its effect.
  A pool lives while it is drawn and is freed a frame after it stops being drawn, or once its effect's `Duration` has passed.
  All pools share one large GPU buffer and give back their ranges when freed.
- **Components** (calls made in review).
  An `Emitter` component whose effect has a simulated emitter keeps one pool per entity for as long as the component is there, keyed by the entity, instead of starting a new burst every `Every` seconds.
  This is what lets a moving torch leave one continuous trail, and it is how a Niagara component owns its system.
  Stateless emitters in the same effect keep today's overlapping bursts.
  `Burst` works as today, for effects that end.
- **Views** (call made in review).
  Every view that draws the same key shares one pool, so split screen and picture cameras cost one simulation.
  Collision reads the depth and normals of the game's main view.
- **Ticks.**
  The simulation steps once per game tick, by the tick's seconds times the time scale.
  Each frame it runs the ticks since the last frame, keeps the last two states, and draws between them by the view clock's blend, so motion stays smooth at any frame rate.
- **Randomness.**
  Every random choice comes from `ParticleDice`, seeded by the emitter's seed, the key, the particle's birth number and the node's salt, as today.
  A child spawned by an event takes its dice from its parent's birth number and the event's number.
  The order in which the GPU appends events doesn't change which particle gets which dice.
- **Modules on the GPU.**
  An emitter's nodes are turned once into a small list of module ops with their parameters, in spawn and update stages.
  One compute shader runs that list per particle.
  This gives one pipeline for every emitter, nothing to compile per effect, and works with emitters built at runtime and with hot reload.
  (Niagara compiles each emitter into a shader of its own; that can come later if the interpreter is too slow.)
- **Collision.**
  The update reads the last frame's depth and normals.
  It finds where a particle's step crosses the depth surface, then reflects its velocity by the normal, scaled by bounce and friction.
- **Events.**
  A hit or a death appends a record (position, velocity, parent birth number) to a buffer, up to a cap.
  The child pool spawns from it on the next tick.
- **Drawing.**
  The simulation writes the same per-particle data the particle shaders read today, so sprites, flipbooks, stretch, glow, `Unlit`, `Additive` and soft edges work unchanged, and draws with `DrawIndirect`.
  A blended pool is sorted back to front on the GPU.
  Each pool sorts against glass and against CPU particles as a whole, by the middle of its bounds; Niagara sorts against translucency the same way.
- **Ribbons** read the live particles in birth order and draw a camera-facing strip through them.
- **Mesh particles** draw a model instanced from the pool through the same path as other models, or the transparent one when the look is see-through.
- **Budget.**
  The shared buffer holds 262,144 simulated particles.
  This is separate from the 32,768 stateless particles a frame.
- **Switches.**
  `Graphics.Surfaces.Particles` turns these off too.
  Headless runs and `--check` don't simulate.
  Every new effect gets a switch (project rule): collision gets one, ribbons and mesh particles count as particles.

### Testing

- CPU tests:
  - the builder (`Simulated()`, the stateful nodes throwing without it, `ToString`)
  - the op list each emitter compiles to
  - pool keying and freeing
- GPU tests (`Needs=GPU`):
  - Same seed and ticks give the same read-back particle buffer twice.
  - A burst falls onto a rendered floor and stops on it with `Collide(onHit: Die)`, and with `OnDeath` the child count matches.
  - Warm-up from a mid-life age matches stepping there tick by tick.
- Picture tests for the new examples, with `--seed`, `--ticks` and `--size`, that compare a backend only with itself.
  The simulated scenes stay out of the cross-backend comparison in `BackendPictureTests`, since backends drift apart over many steps (call made in review).
- The 100k benchmark, with the GPU time in `profiling.md`.
  The target is under 1 ms of GPU time for 100k blended sprites, simulated and sorted, on the development machine's GPU.
  If the interpreted modules miss it, compiling each emitter's modules into a shader of its own is the next step (call made in review).

## Stages (one PR each, stacked)

1. Simulated emitters: `Simulated()`, `Rate`, pools, tick stepping and blending, warm-up, the existing nodes on the GPU, sprite drawing with GPU sorting, the 100k benchmark.
2. Collision and events: `Collide`, `Bounce` on simulated emitters, `OnHit` and `OnDeath`. Anvil sparks and rain with splashes.
3. Forces: `CurlNoise`, `Attract` and `Vortex`. A campfire with flipbook flames and embers.
4. Ribbons, and a sword trail.
5. Mesh particles, and debris.

Each stage updates the docs it touches, as CLAUDE.md asks, and adds its examples' before-and-after shots to its PR.

## Left to the builder

- The pool allocator, the op encoding, and the sort (bitonic is fine).
- The warm-up cap, and whether warm-up takes bigger steps past it.
- Where the examples live: new scenes in one new example, or rooms in existing ones.
- The event buffer's cap, and what happens when it's full (drop the extras).
