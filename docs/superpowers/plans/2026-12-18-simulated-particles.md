# Simulated particles, stage 1 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `ParticleEmitter.Simulated()` and `Rate` make an emitter whose particles live in pools on the GPU, step every tick, and draw sorted with the existing particle shaders, with 100k on screen measured.

**Architecture:** Super compiles a simulated emitter once into a `ParticleProgram` (an op list plus tables) and hands `SimulatedParticleDraw`s to Rendition through `FrameView.Extras`, beside today's CPU particles.
Rendition keeps `ParticlePools` (CPU bookkeeping: ranges, ages, steps to run) and `SimulatedParticles` (one shared GPU buffer, compute passes for spawn, update, write and sort).
The write pass fills a buffer in today's `Particle` layout, so `ParticlePass` draws it with `DrawIndirect` and its pipelines unchanged, as one `TransparentStepKind.Pool` step sorted against glass.

**Tech Stack:** C# (.NET), GLSL compute shaders in `src/Rendition/Shaders` built for Vulkan, D3D12 and WebGPU like `placed_*.comp`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-18-simulated-particles-design.md` (read it first; this plan is stage 1 of its five).

## Global Constraints

- Additive: every existing call, node and component behaves as today; an emitter without `Simulated()` is still evaluated on the CPU from its age.
- The constructor limit is 262,144 (`ParticleEmitter.MaxSimulated`), for both kinds; a stateless emitter above 32,768 is not an error.
- Shared simulated budget: one GPU buffer of 262,144 particles, separate from `Particle.MaxPerFrame` (32,768).
- A new stateful node on an emitter that isn't simulated throws `InvalidOperationException` with a message that says to call `.Simulated()` first.
- `Rate` gives `Duration == float.PositiveInfinity`; the `Burst` component throws `ArgumentException` for such an effect with a message that says to use `Emitter`.
- Randomness only from `ParticleDice(seed, key, birth number, salt)`, ported bit-exact to GLSL; GPU append order never decides which particle gets which dice.
- Same machine, same seed, same ticks → the same frames (`--record`, `--screenshot`, picture tests).
- `Graphics.Surfaces.Particles` off (`RenderEffects.Particles`) turns simulation off too; headless runs and `--check` don't simulate.
- Code style: braces on every control statement; descriptor setup through `Descriptors`/`ImageGroup.Make` like `PlacedPasses`; no new Roe duplicates or dead code.
- Docs: one sentence per line, gaps as lists, entries next to their topic; conventional commits, no Claude author lines.

## Review Focus

- A game drawing the same simulated key from two views or twice a frame: one pool, stepped once (Task 4 test `Drawn_twice_in_a_frame_steps_once`).
- A pool whose spawns outrun its size: the extra births are dropped, never overwriting a live particle (Task 6 GPU test `A_full_pool_drops_new_births`).
- Age jumping back (rewind, `SecondsSince` of a restarted tick) and age jumping far ahead (a hitch, a load): restart and warm-up stay bounded (Task 4 tests `A_smaller_age_restarts_the_pool`, `A_long_jump_runs_at_most_the_step_cap`).
- Shared buffer full when a new pool asks for a range: the new pool isn't drawn, nothing else breaks, and it gets a range once one frees (Task 4 test `A_pool_that_doesnt_fit_waits`).
- Particles switch off mid-game, then on: pools are dropped while off and warm up again when back (Task 7 test `Switching_particles_off_frees_the_pools`).

---

## File Structure

Super (`src/Super/Particles/`):
- Modify `ParticleEmitter.cs`: `MaxSimulated`, `IsSimulated`, `Duration` for `Rate`, settings field.
- Modify `ParticleChecks.cs`: the count limit and `NeedsSimulated(emitter, node)`.
- Modify `ParticleNodes.cs`: `RateNode : BirthNode`.
- Modify `ParticleSpawning.cs`: `Rate(perSecond)`.
- Create `ParticleSimulation.cs`: `public static ParticleEmitter Simulated(this ParticleEmitter)`.
- Create `ParticleCompiler.cs`: emitter → `Rendition.ParticleProgram`.
- Modify `ParticleEffect.cs`: route simulated layers to a second list.
- Modify `src/Super/ViewEffects.cs`: `DrawnSimulated`.
- Modify `src/Super/World/Burst.cs`, `src/Super/World/WorldEmitters.cs`.
- Modify `src/Super/Rendering/FrameMaker.cs` (`Extras`).

Rendition (`src/Rendition/`):
- Create `Particles/ParticleProgram.cs`: op list, op codes, tables (shared types).
- Create `Particles/SimulatedParticleDraw.cs`.
- Create `Particles/ParticlePools.cs`: CPU pool bookkeeping, no GPU calls.
- Create `Particles/SimulatedParticles.cs`: buffers, passes and recording.
- Create shaders `particle_dice.glsl`, `particle_ops.glsl`, `particle_spawn.comp`, `particle_update.comp`, `particle_write.comp`, `particle_sort.comp`.
- Modify `FrameView.cs` (`Extras.Simulated`), `BlendStage.cs`, `Passes/ParticlePass.cs`, `Passes/TransparentPlan.cs`, `Passes/TransparentRuns.cs`, `Passes/TransparentPass.cs`.

Tests: `tests/Super.Tests/ParticleTests.cs`, new `tests/Super.Tests/SimulatedParticleTests.cs`, `tests/Rendition.Tests/ParticlePoolsTests.cs` (or the Rendition CPU test project that exists), new `tests/Rendition.Gpu.Tests/SimulatedParticlesGpuTests.cs`, `tests/Super.Tests/World/EmitterTests.cs`, `tests/Super.Tests/World/BurstTests.cs`.

Example: a `Fountain` scene of 100k particles in `examples/Dust` (switch scenes the way Dust already does, or with a command-line flag if it has none).

---

### Task 1: The builder — `Simulated()`, `Rate`, limits

**Files:**
- Modify: `src/Super/Particles/ParticleEmitter.cs`, `ParticleChecks.cs`, `ParticleNodes.cs`, `ParticleSpawning.cs`
- Create: `src/Super/Particles/ParticleSimulation.cs`
- Modify: `src/Super/World/Burst.cs`, `src/Rendition/ExtraDraws.cs`
- Test: `tests/Super.Tests/SimulatedParticleTests.cs`, `tests/Super.Tests/ParticleTests.cs`, `tests/Super.Tests/World/BurstTests.cs`

**Interfaces:**
- Produces:
  - `public const int Particle.MaxSimulated = 262_144;` in `src/Rendition/ExtraDraws.cs`, next to `MaxPerFrame`, and `public const int ParticleEmitter.MaxSimulated = Particle.MaxSimulated;`
  - `public bool ParticleEmitter.IsSimulated { get; }` (from `ParticleSettings.Simulated`, an `init` bool).
  - `public static ParticleEmitter ParticleSimulation.Simulated(this ParticleEmitter emitter)`.
  - `public static ParticleEmitter ParticleSpawning.Rate(this ParticleEmitter emitter, float perSecond)`, storing `internal sealed record RateNode(float PerSecond) : BirthNode` whose `LastBirth()` is `float.PositiveInfinity`.
  - `internal static void ParticleChecks.NeedsSimulated(ParticleEmitter emitter, string node)`, which later stages' nodes call.

- [ ] **Step 1: Write the failing tests** in `SimulatedParticleTests.cs`:

```csharp
[Fact] public void Simulated_marks_the_emitter_and_keeps_its_nodes()
{
    var plain = new ParticleEmitter(100, 1f).Gravity(9.8f);
    var simulated = plain.Simulated();
    Assert.False(plain.IsSimulated);
    Assert.True(simulated.IsSimulated);
    Assert.Equal(plain.Duration, simulated.Duration);
}

[Fact] public void Rate_never_ends()
    => Assert.Equal(float.PositiveInfinity, new ParticleEmitter(1000, 2f).Simulated().Rate(500f).Duration);

[Fact] public void Rate_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
{
    var e = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(1000, 2f).Rate(500f));
    Assert.Contains(".Simulated()", e.Message);
}

[Theory] [InlineData(0f)] [InlineData(-1f)] [InlineData(float.NaN)]
public void Rate_needs_a_positive_rate(float perSecond) { /* ArgumentOutOfRangeException, message names "perSecond" */ }

[Fact] public void A_simulated_emitter_takes_up_to_262144()
{
    Assert.Equal(262_144, new ParticleEmitter(262_144, 1f).Simulated().Count);
    var e = Assert.Throws<ArgumentOutOfRangeException>(() => new ParticleEmitter(262_145, 1f));
    Assert.Contains("262144", e.Message);
}

[Fact] public void ToString_lists_simulated_and_rate() { /* contains "Simulated()" and "Rate(500)" */ }
```

  Move the existing constructor-limit test in `ParticleTests.cs` to 262,144.
  In `BurstTests.cs`: `A_burst_of_an_effect_that_never_ends_says_to_use_an_emitter` (`ArgumentException`, message contains `Emitter`).

- [ ] **Step 2: Run** `dotnet test tests/Super.Tests -c Release --filter "FullyQualifiedName~SimulatedParticle|FullyQualifiedName~ParticleTests|FullyQualifiedName~BurstTests"`. Expected: build errors for the missing members.

- [ ] **Step 3: Implement.** `Rate` calls `ParticleChecks.NeedsSimulated(emitter, "Rate")` and then `WithBirth`. The message reads: `"{node} needs a simulated emitter: call .Simulated() before .{node}(…)."`. The count message becomes `"An emitter needs 1 to 262144 particles."` (keep its format). `Burst` checks `float.IsPositiveInfinity(effect.Duration)` where it is made or first added (wherever its other argument checks live).

- [ ] **Step 4: Run** the same filter. Expected: PASS. Break `NeedsSimulated` (return early) and watch the Rate test fail, then revert.

- [ ] **Step 5: Commit** `feat: add Simulated() and Rate to particle emitters`.

---

### Task 2: The op list — `ParticleProgram` and `ParticleCompiler`

**Files:**
- Create: `src/Rendition/Particles/ParticleProgram.cs`, `src/Super/Particles/ParticleCompiler.cs`
- Modify: `src/Super/Particles/ParticleEmitter.cs` (a cached `internal ParticleProgram Program`, compiled once, on first use)
- Test: `tests/Super.Tests/SimulatedParticleTests.cs`

**Interfaces:**
- Produces in Rendition:

```csharp
public enum ParticleOpCode : uint
{
    // Spawn stage: where and how fast a particle is born.
    ShapePoint, ShapeLine, ShapeBox, ShapeDisc, ShapeSphere, ShapeTriangles,
    SpeedVelocity, SpeedOutward, SpeedScatter, SpeedCone,
    // Update stage: integrated each tick.
    ForceGravity, ForceDrag, ForceWind,
    // Write stage: worked out from age when drawn, as ParticleStages does.
    MotionWobble, MotionSwirl,
    LookSize, LookGradient, LookGradientBetween, LookOpacityStops, LookOpacity, LookGlow, LookFade, LookFlicker, LookSpin,
}

[StructLayout(LayoutKind.Sequential)]
public struct ParticleOp { public ParticleOpCode Code; public uint Salt; public uint Table; public uint TableCount; public Vector4 A; public Vector4 B; } // 48 bytes

public sealed class ParticleProgram
{
    public required ParticleOp[] Spawn { get; init; }
    public required ParticleOp[] Update { get; init; }
    public required ParticleOp[] Write { get; init; }
    public required Vector4[] Tables { get; init; }        // gradient and opacity stops, triangle corners
    public required ParticleProgramSettings Settings { get; init; }
}

public readonly record struct ParticleProgramSettings(
    int Count, float Lifetime, float LifetimeSpread, uint Seed, ParticleBirth Birth, ParticleSpriteSettings Sprite);

public readonly record struct ParticleBirth(ParticleBirthKind Kind, float A, float B); // Burst; Over(Duration); Pulses(Times, Every); Rate(PerSecond)
```

  `ParticleSpriteSettings` carries what `ParticlePass` needs from `ParticleSprite`: flipbook, Unlit/Additive flags, StretchSeconds, Flat, Sharp, OnTop, OverGlass, StartAngle, and the sprite texture name (resolved later like `ParticleTextureBindings` does).
  `ParticleBirth.BirthsBefore(float time) -> long` works out how many particles are born before `time` with the same rule each birth node uses on the CPU today; Task 4 calls it.
- Produces in Super: `internal static ParticleProgram ParticleCompiler.Compile(ParticleEmitter emitter)`; salts are the same salts the CPU nodes pass to `ParticleDice`.

- [ ] **Step 1: Write the failing tests:**
  - `Each_node_compiles_to_its_op_in_its_stage`: an emitter `.Simulated().FromSphere(2f).Outward(3f).Gravity(9.8f).Drag(0.5f).Size(0.2f, 0.1f).Fade(0.2f, 0.3f)` gives `Spawn` codes `[ShapeSphere, SpeedOutward]`, `Update` `[ForceGravity, ForceDrag]`, `Write` `[LookSize, LookFade]`, and the sphere op's `A.X == 2f`.
  - `Gradient_stops_go_into_the_tables`: a three-stop gradient gives `TableCount == 3` and the stops' colours and times, read from `Tables[op.Table..]`.
  - `Births_before_a_time_match_each_birth_node`: hand-worked values: `Burst` with count 100 → 100 at any time ≥ 0; `Over(2s)` with 100 → 50 before 1 s; `Pulses(3, every 0.5)` with 90 → 60 before 0.75 s; `Rate(10)` → 25 before 2.5 s.
  - `A_stateless_emitter_has_no_program`: `Compile` on a non-simulated emitter throws `InvalidOperationException`.
  - `The_program_is_compiled_once`: two reads of `emitter.Program` return the same instance.

- [ ] **Step 2: Run** `dotnet test tests/Super.Tests -c Release --filter "FullyQualifiedName~SimulatedParticle"`. Expected: build errors.

- [ ] **Step 3: Implement.** Each node record gets an `internal ParticleOp Op(List<Vector4> tables)` override or the compiler switches over node types; pick whichever keeps Roe's complexity findings down (a switch over a dozen record types in one method will trip it, so per-node overrides are the better default).
  `Floor`/`Bounce` and other nodes that later stages bring to the GPU throw `NotSupportedException("… on a simulated emitter comes in a later version")` for now, so no simulated emitter silently drops a node.

- [ ] **Step 4: Run** the filter. Expected: PASS. Swap two op codes and watch `Each_node_compiles…` fail.

- [ ] **Step 5: Commit** `feat: compile simulated particle emitters into op lists`.

---

### Task 3: Handing simulated draws to the renderer

**Files:**
- Create: `src/Rendition/Particles/SimulatedParticleDraw.cs`
- Modify: `src/Super/Particles/ParticleEffect.cs`, `src/Super/ViewEffects.cs`, `src/Rendition/FrameView.cs`, `src/Super/Rendering/FrameMaker.cs`
- Test: `tests/Super.Tests/SimulatedParticleTests.cs`

**Interfaces:**
- Produces:

```csharp
public readonly record struct SimulatedParticleDraw(
    long Key,               // HashCode-style mix of the draw key and the layer index, as ParticleEffect mixes keySeed today
    ParticleProgram Program,
    Matrix4x4 Transform,    // the layer's offset applied
    float Age,              // the layer's age (its Delay taken off)
    float TickSeconds);     // the view clock's tick length, the step size
```

  - `public ReadOnlySpan<SimulatedParticleDraw> ViewEffects.DrawnSimulated`, cleared with `_particles`.
  - `FrameExtras.Simulated` (`ReadOnlySpan<SimulatedParticleDraw>`), filled in `FrameMaker.Extras` and empty when `RenderEffects.Particles` is off.
  - `ParticleEffect.Emit` gains an overload taking `List<SimulatedParticleDraw>? simulated` and `ParticleKinds kinds` (`internal enum ParticleKinds { Stateless = 1, Simulated = 2, All = 3 }`); the old signature calls it with `null`, `All`.

- [ ] **Step 1: Write the failing tests:**
  - `A_simulated_layer_is_handed_on_not_evaluated`: an effect of one stateless and one simulated emitter drawn at age 0.5 gives `DrawnParticles` only the stateless particles and one `DrawnSimulated` entry whose `Age == 0.5f` and whose `Program` is the emitter's.
  - `A_layers_delay_comes_off_its_age`: a simulated layer with `Delay = 0.2f` drawn at age 0.5 → `Age == 0.3f`; drawn at age 0.1 → no entry.
  - `Two_layers_of_one_draw_get_different_keys`.
  - `Past_its_duration_a_simulated_layer_is_not_handed_on`: a `Burst` simulated emitter with lifetime 1 drawn at age 5 → no entry; a `Rate` one → an entry.

- [ ] **Step 2: Run** the filter. Expected: build errors.

- [ ] **Step 3: Implement.** `ViewEffects` reads `TickSeconds` from the view clock it already has access to (follow how `SecondsSince` gets there).

- [ ] **Step 4: Run** the filter and the whole `tests/Super.Tests` project. Expected: PASS, existing particle tests unchanged.

- [ ] **Step 5: Commit** `feat: hand simulated particle layers to the renderer`.

---

### Task 4: Pools on the CPU side — `ParticlePools`

**Files:**
- Create: `src/Rendition/Particles/ParticlePools.cs`
- Test: `tests/Rendition.Tests/ParticlePoolsTests.cs` (use the existing CPU test project for Rendition; if there's none, put it in `tests/Super.Tests`)

**Interfaces:**
- Consumes: `SimulatedParticleDraw`, `ParticleProgram`, `ParticleBirth.BirthsBefore`.
- Produces:

```csharp
internal sealed class ParticlePools(int capacity = Particle.MaxSimulated)
{
    public const int MaxStepsPerFrame = 240;     // warm-up and catch-up cap
    public void BeginFrame(long frame);
    public void Draw(in SimulatedParticleDraw draw); // repeated keys in one frame are one pool, stepped once
    public void EndFrame();                          // frees pools not drawn this frame, or past their Duration
    public ReadOnlySpan<PoolWork> Work { get; }     // what each drawn pool needs this frame
    public event Action<PoolRange>? Freed;          // SimulatedParticles clears the range on the GPU
}

internal readonly record struct PoolRange(int First, int Count);

internal readonly record struct PoolWork(
    int Pool, PoolRange Range, ParticleProgram Program, Matrix4x4 Transform,
    bool Reset,                                  // clear the range before the first step
    ReadOnlyMemory<PoolStep> Steps,              // in order
    float Blend);                                // where between the last two states to draw, 0 to 1

internal readonly record struct PoolStep(float Time, float Seconds, long FirstBirth, long EndBirth);
```

  The step rule (decided here, as the spec left it to the builder):
  - A pool's states sit at multiples of `TickSeconds` from age 0, so the same age history gives the same steps.
  - New pool, or `Age` below the pool's last drawn age: `Reset`, and start at `max(0, Age − longest lifetime)` rounded down to a tick; particles born earlier are gone by `Age`, so this is exact for `Rate` and `Over`.
  - Each frame, step until the state time passes `Age`; `Blend = (Age − previousStateTime) / TickSeconds`.
  - More than `MaxStepsPerFrame` steps due: step size grows to `span / MaxStepsPerFrame` for this frame only (births stay exact, motion is coarser).
  - Each step's births are `[BirthsBefore(t), BirthsBefore(t + seconds))`.
  - The shared range allocator is first-fit over a sorted free list, merging neighbours on free; a pool that doesn't fit gets no `PoolWork` this frame and tries again next frame.

- [ ] **Step 1: Write the failing tests** (hand-worked numbers, `TickSeconds = 0.1f`):
  - `A_new_pool_steps_from_its_start_up_to_its_age`: `Rate(10)`, lifetime 1, first drawn at age 0.25 → `Reset`, 3 steps at times 0, 0.1, 0.2, births `[0,1) [1,2) [2,3)`, `Blend == 0.5f` within 1e-5.
  - `A_new_pool_seen_late_starts_one_lifetime_back`: same emitter first drawn at age 10.05 → first step time 9.0, 11 steps.
  - `Drawn_twice_in_a_frame_steps_once`: two `Draw` calls with the same key → one `PoolWork`.
  - `A_smaller_age_restarts_the_pool`: ages 1.0 then 0.5 → second frame `Reset`.
  - `A_long_jump_runs_at_most_the_step_cap`: age 0.05 then age 100 with lifetime 50 → second frame has 240 steps whose births still total `BirthsBefore(100) − BirthsBefore(0.1)`.
  - `A_pool_not_drawn_is_freed_at_the_end_of_the_frame`: `Freed` fires with its range.
  - `A_burst_pool_past_its_duration_is_freed`.
  - `A_pool_that_doesnt_fit_waits`: capacity 100, pools of 60 and 60 → second has no work; free the first → next frame it has work with `Reset`.
  - `Freed_ranges_merge`: three pools of 10, free the middle then the first, then a pool of 20 lands at 0.

- [ ] **Step 2: Run** the test project. Expected: build errors.

- [ ] **Step 3: Implement** to the rule above. No GPU types in this file.

- [ ] **Step 4: Run.** Expected: PASS. Break the merge and watch `Freed_ranges_merge` fail.

- [ ] **Step 5: Commit** `feat: keep simulated particle pools and work out their steps`.

---

### Task 5: The dice and the op interpreter in GLSL

**Files:**
- Create: `src/Rendition/Shaders/particle_dice.glsl`, `src/Rendition/Shaders/particle_ops.glsl`
- Test: `tests/Rendition.Gpu.Tests/SimulatedParticlesGpuTests.cs` (a test-only kernel installed with `InstalledShaders`, as `PlacedCopiesGpuTests` does)

**Interfaces:**
- Consumes: `ParticleOp` layout (48 bytes, std430), `ParticleDice` and `ParticleHash.Mix` from `src/Super/Particles`.
- Produces:
  - `uint particleMix(uint a, uint b)` and `float particleDice(uint seed, uint key, uint birth, uint salt)`: bit-exact ports.
  - `void spawnOps(ParticleSpawnInput i, inout ParticleState s)`, `void updateOps(float seconds, inout ParticleState s)`, `ParticleLook writeOps(ParticleState s, float age)`.
  - `struct ParticleState { vec4 position_age; vec4 velocity_lifetime; vec4 previousPosition; uvec4 birth_flags; }` (64 bytes; `birth_flags.x` birth number, `.y` alive).

- [ ] **Step 1: Write the failing test** `Gpu_dice_match_the_cpu_dice`: a kernel writes `particleDice(seed, key, i, salt)` for 4,096 births and three salts; compare every value to `ParticleDice` on the CPU with `Assert.Equal` (bit-exact, `BitConverter.SingleToUInt32Bits`).

- [ ] **Step 2: Run** `dotnet test tests/Rendition.Gpu.Tests -c Release --filter "FullyQualifiedName~SimulatedParticles"`. Expected: FAIL (include not found).

- [ ] **Step 3: Implement** the dice, then the ops.
  Integrate with exact forms per step so a simulated burst matches the stateless one: gravity `x += v·t + ½g·t²`, drag `v *= exp(−k·t)` with the matching position term, wind as `ParticleStages` treats it.
  Write ops are the closed-form `AppearanceAt`, `Wobble` and `Swirl` of `ParticleStages`, evaluated from age, so they don't drift.

- [ ] **Step 4: Run.** Expected: PASS. Change one constant in `particleMix` and watch it fail.

- [ ] **Step 5: Commit** `feat: port particle dice and nodes to the GPU`.

---

### Task 6: Stepping pools on the GPU — `SimulatedParticles`

**Files:**
- Create: `src/Rendition/Particles/SimulatedParticles.cs`, `src/Rendition/Shaders/particle_spawn.comp`, `particle_update.comp`, `particle_write.comp`, `particle_sort.comp`
- Modify: `src/Rendition/Passes/ParticlePass.cs`
- Test: `tests/Rendition.Gpu.Tests/SimulatedParticlesGpuTests.cs`

**Interfaces:**
- Consumes: `ParticlePools`, `PoolWork`, `PoolStep`, the GLSL from Task 5, `ComputePass` and `ImageGroup.Make` as `PlacedPasses` uses them, `RetiredResources`.
- Produces:

```csharp
internal sealed class SimulatedParticles(GpuDevice gpu, RetiredResources retired) : IDisposable
{
    public void Upload(ReadOnlySpan<SimulatedParticleDraw> draws, long frame);                   // runs ParticlePools
    public void Record(CommandList list, int slot, Vector3 eye, Vector3 forward);              // compute only, before the blend stage
    public ReadOnlySpan<PoolDraw> Draws { get; }                                                // one per pool with work
    internal byte[] ReadState(GpuDevice device, int pool);                                       // tests only
}

internal readonly record struct PoolDraw(BufferId Instances, BufferId Args, int ArgsOffset, Vector3 Center, bool OverGlass);
```

  - `ParticlePass.DrawIndirect(CommandList commands, BufferId instances, BufferId args, int offset)` binds `instances` as vertex buffer 0 and calls `commands.DrawIndirect(args, offset, indexed: false)`; `Bind` keeps everything else.
  - Slots: birth `b` of a pool goes to slot `b % Count` of its range. Spawn skips a slot whose particle is still alive (the pool is full), so the drop is deterministic.
  - Write compacts live particles into the pool's slice of an instance buffer (`Particle` layout, `BufferUsage.Vertex | Storage`), lerping position between `previousPosition` and `position` by `Blend`, and counts them into the indirect args (`Indirect | Storage`).
  - Sort is bitonic per pool on (view depth, birth number) so ties and append order never change the result; the instance slice is padded to a power of two with keys that sort last.
  - `Center` is the transform's translation at this frame's draw; the pool's screen rect is the whole screen (stage 1; noted in design docs).

- [ ] **Step 1: Write the failing GPU tests** (each with `[Trait("Speed","Slow")]`, `[Trait("Needs","GPU")]`, `[Collection(GpuCollection.Name)]`):
  - `The_same_ticks_give_the_same_particles_twice`: run a `Rate(2000)` emitter with gravity and scatter for 60 ticks twice in fresh `SimulatedParticles`; the read-back state bytes are equal.
  - `A_simulated_burst_lands_where_the_stateless_one_does`: `Burst` of 256, `Outward(3)`, `Gravity(9.8)`, `Drag(0.5)`; after 30 ticks of 1/60 s every live particle's position is within 1 mm of the CPU `Emit` at age 0.5 for the same birth number.
  - `Warm_up_matches_stepping_tick_by_tick`: first draw at age 1.0 vs. drawn every tick from 0 to 1.0 → the same state bytes.
  - `A_full_pool_drops_new_births`: count 100, `Rate(1000)`, lifetime 1, after 0.5 s → 100 alive with birth numbers 0…99.
  - `Particles_are_drawn_furthest_first`: after a write and sort, the instance slice's view depths decrease and the args' instance count equals the live count.

- [ ] **Step 2: Run** the GPU filter. Expected: FAIL.

- [ ] **Step 3: Implement.** One storage buffer of `MaxSimulated × 64` bytes for states; one op buffer and one table buffer rebuilt when the set of programs changes; per-step constants (range, step time, seconds, birth span, transform) as push/uniform constants the way `PlacedPasses` passes them. Clear a freed range with a small compute dispatch (alive = 0), not a CPU write.

- [ ] **Step 4: Run** the GPU filter. Expected: PASS. Break the sort's tie-break and watch the determinism test fail.

- [ ] **Step 5: Commit** `feat: step simulated particle pools on the GPU`.

---

### Task 7: Drawing pools with glass, and the switch

**Files:**
- Modify: `src/Rendition/BlendStage.cs`, `src/Rendition/Passes/TransparentPlan.cs`, `TransparentRuns.cs`, `TransparentPass.cs`, the frame recorder that runs compute before the blend stage (follow where `PlacedPasses.Record` is called)
- Test: `tests/Rendition.Tests` (plan tests next to the existing `TransparentPlan` tests), `tests/Rendition.Gpu.Tests/SimulatedParticlesGpuTests.cs`

**Interfaces:**
- Consumes: `SimulatedParticles.Draws`, `ParticlePass.DrawIndirect`.
- Produces:
  - `TransparentStepKind.Pool` with `First` = the pool draw's index.
  - `TransparentPlan.Build(…, ReadOnlySpan<PoolDraw> pools, …)` places each pool by the depth of its `Center` among glass and CPU particles; `OverGlass` pools go after all glass with the CPU `OverGlass` particles.
  - `ParticleDraws` gains a `SimulatedParticles Pools` member, so `TransparentRuns` can draw a `Pool` step with the particle binding.

- [ ] **Step 1: Write the failing tests:**
  - Plan test `A_pool_sorts_between_glass_by_its_middle`: glass at depths 10 and 2, a pool centred at depth 5 → steps `Glass(10), Pool, Glass(2)` (with any copies the plan adds).
  - Plan test `An_over_glass_pool_comes_after_all_glass`.
  - GPU picture test `A_simulated_fountain_draws_like_itself`: render 60 ticks of a small fountain twice with fixed seed and size, the pixels match exactly; then with `RenderEffects.Particles` off, no pixel differs from an empty scene.
  - GPU test `Switching_particles_off_frees_the_pools`: draw, switch off for a frame (pools freed), switch on → the next frame's work has `Reset`.

- [ ] **Step 2: Run** the CPU and GPU filters. Expected: FAIL.

- [ ] **Step 3: Implement.** With the switch off, `BlendStage.Upload` hands `SimulatedParticles` no draws, so `ParticlePools.EndFrame` frees them all.

- [ ] **Step 4: Run** the fast tests, then `dotnet test tests/Rendition.Gpu.Tests -c Release`. Expected: PASS, no new failures against the known failures on main listed in memory notes; count the validation messages with `--validate` in Task 9.

- [ ] **Step 5: Commit** `feat: draw simulated particle pools sorted with glass`.

---

### Task 8: Components — one pool per `Emitter` entity

**Files:**
- Modify: `src/Super/World/WorldEmitters.cs`
- Test: `tests/Super.Tests/World/EmitterTests.cs`

**Interfaces:**
- Consumes: `ParticleEffect.Emit(…, simulated, ParticleKinds)` from Task 3.
- Produces: an entity whose `Emitter` effect has a simulated layer draws it once a frame with key `HashCode.Combine(entity.Id, "simulated")`-style (a fixed mix, not `start`) and age = seconds since the component was added; its stateless layers keep today's overlapping bursts.

- [ ] **Step 1: Write the failing tests:**
  - `A_simulated_emitter_keeps_one_pool_per_entity`: after 5 s of an `Emitter(effect, Every: 1f)` with one simulated `Rate` layer, `DrawnSimulated` has exactly one entry for the entity, with `Age == 5f` within a tick.
  - `Stateless_layers_of_an_emitter_still_burst_every_period`: the same effect's stateless layer gives the same particles as before the change (compare with a stateless-only effect).
  - `Two_entities_get_two_pools`: different keys.

- [ ] **Step 2: Run** `dotnet test tests/Super.Tests -c Release --filter "FullyQualifiedName~EmitterTests"`. Expected: FAIL.

- [ ] **Step 3: Implement** in `WorldEmitters`.

- [ ] **Step 4: Run.** Expected: PASS.

- [ ] **Step 5: Commit** `feat: give each emitter entity one simulated particle pool`.

---

### Task 9: The 100k fountain, measurements and docs

**Files:**
- Modify: `examples/Dust/DustGame.cs` (a `Fountain` scene or room of 100,000 particles: `.Simulated().Rate(…)`, `Cone`, `Gravity`, a blended sprite, `Fade`)
- Modify: `docs/views.md` (Particles: a "Simulated particles" section next to the existing particle sections), `docs/rendering.md` (the switch covers them), `docs/profiling.md` ("What an effect costs": the fountain's GPU time), `docs/roadmap.md` (line ~28: what's done, what stages 2–5 add), create a Particles section in `docs/design/surfaces.md` (where `docs/design/engine.md:50` already links), `docs/command-line.md` only if Dust gets a flag.

- [ ] **Step 1:** Add the fountain. Run it with `--stats` and record GPU time for the simulation and the blend stage at 1920×1080 on the dev GPU. Expected: under 1 ms for simulate plus sort; if not, write the number down and note in the PR that per-emitter compiled shaders are the next step (the spec's fallback); don't block the PR on it.
- [ ] **Step 2:** Write the docs. `views.md` covers, one sentence per line: `Simulated()`, `Rate`, the pool size meaning of `count`, the 262,144 budget, particles staying where they're born, warm-up, pause and slow motion, rewind restarts, replays exact on the same machine only, and as a "Not yet" list: collision and events, curl noise/attract/vortex, ribbons, mesh particles, the whole-screen rect used for glass copies.
  `design/surfaces.md` covers: pools and slots, the step rule from Task 4, the op interpreter, the dice, the sort and how pools sort against glass.
- [ ] **Step 3:** `grep -rn "32768\|32,768\|MaxPerFrame" docs` and fix any text the new limit makes wrong.
- [ ] **Step 4:** Run `dotnet tool restore`, `dotnet roe`, then `dotnet test Super.slnx -c Release --filter "Needs!=GPU&Needs!=Assets"` and `dotnet test tests/Rendition.Gpu.Tests -c Release`. Expected: Roe clean, no new test failures.
- [ ] **Step 5:** Take the shots: `--screenshot --validate` of the fountain with fixed `--seed`, `--ticks`, `--size`, before (main, no fountain: state that the "before" is the empty spot) and after; save in `captures/`, a `.webp` about 1200 wide in `docs/media/` for `views.md`. Look at each image.
- [ ] **Step 6: Commit** `feat: add a 100k simulated particle fountain to Dust` and `docs: describe simulated particles`, push `feat/simulated-particles`, open the PR "Simulated particles, stage 1 (#18)" with the `before-and-after` skill, and link it.
