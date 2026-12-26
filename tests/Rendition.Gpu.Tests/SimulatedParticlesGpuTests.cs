using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Super;

namespace Rendition.Gpu.Tests;

// Simulated particles roll the same dice on the GPU as stateless ones do on the CPU, and their nodes move and colour
// them the same way, so turning Simulated() on keeps an effect's look.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed partial class SimulatedParticlesGpuTests : IDisposable
{
    private const string DiceKernel = "particle_dice_test.comp";
    private const string OpsKernel = "particle_ops_test.comp";
    private const int Births = 4096;
    private const uint EmitterSeed = 0xC0FFEE11u;

    // What the ops kernel writes for each particle: where it is, then its size, colour, opacity, rotation and glow.
    private const int OutputFloats = 12;

    private const int Ticks = 30;
    private const float Tick = 1f / 60f;

    private static readonly Vector3 Place = new(1f, 2f, 3f);

    private readonly InstalledShaders _shaders = new();
    private readonly GpuFixture _shared;

    public SimulatedParticlesGpuTests(GpuFixture shared)
    {
        _shared = shared;
        _shaders.Install(DiceKernel, $$"""
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            #include "particle_dice.glsl"
            layout(local_size_x = 64) in;

            layout(std430, set = 0, binding = 1) buffer Rolls { uint value[]; } rolls;

            void main() {
                uint i = gl_GlobalInvocationID.x;
                uint particle = particleNumber({{EmitterSeed}}u, i);
                rolls.value[i * 4u] = floatBitsToUint(particleRoll(particle, 0u, i % 5u));
                rolls.value[i * 4u + 1u] = floatBitsToUint(particleRoll(particle, 64u, 1u));
                rolls.value[i * 4u + 2u] = floatBitsToUint(particleRoll(particle, 320u, 2u));
                rolls.value[i * 4u + 3u] = floatBitsToUint(particleSigned(particle, 128u, 3u));
            }
            """);

        // One thread a particle: born at the emitter's place, stepped for the ticks, then moved and looked at. The
        // parameters hold the counts of the spawn, update and write ops, which are packed in that order, and the seed.
        _shaders.Install(OpsKernel, $$"""
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            #define PARTICLE_OPS_SET 0
            #define PARTICLE_OPS_BINDING 1
            #define PARTICLE_TABLES_BINDING 2
            #include "particle_ops.glsl"
            layout(local_size_x = 64) in;

            layout(std430, set = 0, binding = 3) buffer Settings { vec4 lifetime; uvec4 seed; } settings;
            layout(std430, set = 0, binding = 4) buffer Results { float value[]; } results;

            void main() {
                uint i = gl_GlobalInvocationID.x;
                uint spawnCount = uint(computeParameters.value.x);
                uint updateCount = uint(computeParameters.value.y);
                uint writeCount = uint(computeParameters.value.z);
                uint particle = particleNumber(settings.seed.x, i);
                vec3 place = vec3(1.0, 2.0, 3.0);
                mat4 toWorld = mat4(1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, place, 1.0);
                ParticleState s = particleSpawn(0u, spawnCount, particle, i, toWorld, settings.lifetime.x, settings.lifetime.y);
                for (int tick = 0; tick < {{Ticks}}; tick++) {
                    particleUpdate(spawnCount, updateCount, 1.0 / 60.0, toWorld, s);
                }

                uint first = spawnCount + updateCount;
                float age = s.position_age.w;
                vec3 position = particleMoved(first, writeCount, particle, age, s.position_age.xyz, place, vec3(0.0, 1.0, 0.0));
                ParticleLook look = particleLook(first, writeCount, particle, age, age / s.velocity_lifetime.w, particleRoll(particle, 0u, 2u) * PARTICLE_TAU);
                uint at = i * {{OutputFloats}}u;
                results.value[at] = position.x;
                results.value[at + 1u] = position.y;
                results.value[at + 2u] = position.z;
                results.value[at + 3u] = look.size;
                results.value[at + 4u] = look.color.r;
                results.value[at + 5u] = look.color.g;
                results.value[at + 6u] = look.color.b;
                results.value[at + 7u] = look.opacity;
                results.value[at + 8u] = look.rotation;
                results.value[at + 9u] = look.glow;
            }
            """);
    }

    public void Dispose() => _shaders.Dispose();

    [Fact]
    public void Gpu_dice_match_the_cpu_dice()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var rolls = storage.Create(Births * 4 * sizeof(uint), readable: true);

        var read = new uint[Births * 4];
        Run(gpu, [new(DiceKernel, null, new ComputeGroups(Births / 64), Vector4.Zero)], [new("rolls", rolls)], rolls, MemoryMarshal.AsBytes(read.AsSpan()));

        for (int i = 0; i < Births; i++)
        {
            uint particle = ParticleHash.Mix(EmitterSeed + unchecked((uint)i * 0x85EBCA6Bu));
            Assert.Equal(BitConverter.SingleToUInt32Bits(new ParticleDice(particle, 0).Roll((uint)i % 5)), read[i * 4]);
            Assert.Equal(BitConverter.SingleToUInt32Bits(new ParticleDice(particle, 64).Roll(1)), read[i * 4 + 1]);
            Assert.Equal(BitConverter.SingleToUInt32Bits(new ParticleDice(particle, 320).Roll(2)), read[i * 4 + 2]);
            Assert.Equal(BitConverter.SingleToUInt32Bits(new ParticleDice(particle, 128).Signed(3)), read[i * 4 + 3]);
        }

        Assert.Equal(0, gpu.ValidationErrors);
    }

    public static TheoryData<string> Emitters() => [.. Programs.Keys];

    // Each emitter uses a few nodes, and together they use every node a simulated emitter can have in this version.
    private static readonly Dictionary<string, ParticleEmitter> Programs = new()
    {
        ["forces, motions and looks"] = new ParticleEmitter(256, 2f, 0.3f).Simulated().FromSphere(0.5f)
            .Outward(3f).Scatter(1f).Gravity(9.8f, 0.2f).Drag(0.5f).Wind(new Vector3(1f, 0f, 0.5f))
            .Wobble(0.2f, 1f).Swirl(0.3f)
            .Size(0.2f, 0.8f, Easing.Out, 0.3f).Gradient((0f, new Vector3(1f, 0.8f, 0.2f)), (0.4f, new Vector3(1f, 0.2f, 0.1f)), (1f, new Vector3(0.2f, 0.2f, 0.2f)))
            .Fade(0.1f, 0.3f).Flicker(0.2f, 3f).Spin(2f).Glow(1.5f).Opacity(0.8f),
        ["box, velocity and cone"] = new ParticleEmitter(256, 1.5f, 0.2f).Simulated().FromBox(new Vector3(1f, 0.5f, 2f))
            .Velocity(new Vector3(0f, 2f, 0f), 0.3f).Cone(new Vector3(1f, 1f, 0f), 0.4f, 2f).Gravity(9.8f)
            .Size(0.1f, 0.3f, Easing.Linear, 0f)
            .GradientBetween([(0f, new Vector3(1f, 0f, 0f)), (1f, new Vector3(0f, 1f, 0f))], [(0f, new Vector3(0f, 0f, 1f)), (0.5f, new Vector3(1f, 1f, 1f)), (1f, new Vector3(0f, 0f, 0f))])
            .OpacityOver((0f, 0f), (0.2f, 1f), (1f, 0f)),
        ["disc"] = new ParticleEmitter(256, 1f, 0f).Simulated().FromDisc(1f).Outward(2f),
        ["line"] = new ParticleEmitter(256, 1f, 0f).Simulated().FromLine(2f).Outward(2f),
        ["point"] = new ParticleEmitter(256, 1f, 0f).Simulated().FromPoint().Outward(2f).Drag(1f),
        ["triangles"] = new ParticleEmitter(256, 1f, 0f).Simulated()
            .FromTriangles(new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 0f), new Vector3(0f, 2f, 0f), new Vector3(3f, 0f, 0f))
            .Outward(1f),
    };

    [Theory]
    [MemberData(nameof(Emitters))]
    public void Gpu_nodes_move_and_colour_particles_as_the_cpu_does(string name)
    {
        var emitter = Programs[name];
        var program = ParticleCompiler.ProgramOf(emitter);
        const uint seed = 0x5EED1234u;
        int count = program.Settings.Count;
        float age = Ticks * Tick;

        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        ParticleOp[] ops = [.. program.Spawn, .. program.Update, .. program.Write];
        Vector4[] tables = program.Tables.Length > 0 ? program.Tables : [Vector4.Zero];
        var opBuffer = storage.Create(ops.Length * Marshal.SizeOf<ParticleOp>());
        var tableBuffer = storage.Create(tables.Length * 16);
        var settings = storage.Create(32);
        var results = storage.Create(count * OutputFloats * sizeof(float), readable: true);
        storage.Write(opBuffer, 0, MemoryMarshal.AsBytes(ops.AsSpan()));
        storage.Write(tableBuffer, 0, MemoryMarshal.AsBytes(tables.AsSpan()));
        uint emitterSeed = ParticleHash.Mix(seed ^ program.Settings.Seed);
        float[] lifetime = [program.Settings.Lifetime, program.Settings.LifetimeSpread, 0f, 0f, BitConverter.UInt32BitsToSingle(emitterSeed), 0f, 0f, 0f];
        storage.Write(settings, 0, MemoryMarshal.AsBytes(lifetime.AsSpan()));

        var read = new float[count * OutputFloats];
        var counts = new Vector4(program.Spawn.Length, program.Update.Length, program.Write.Length, 0f);
        Run(gpu, [new(OpsKernel, null, new ComputeGroups(count / 64), counts)],
            [new("particleOps", opBuffer), new("particleTables", tableBuffer), new("settings", settings), new("results", results)],
            results, MemoryMarshal.AsBytes(read.AsSpan()));

        var expected = new List<Particle>();
        emitter.Emit(seed, age, new ParticlePlacement(Matrix4x4.CreateTranslation(Place), Vector3.Zero, 1f), expected);
        Assert.Equal(count, expected.Count);
        for (int i = 0; i < count; i++)
        {
            var cpu = expected[i];
            int at = i * OutputFloats;
            var position = new Vector3(read[at], read[at + 1], read[at + 2]);
            Assert.True(Vector3.Distance(cpu.Position, position) < 1e-3f, $"Particle {i} of {name} is at {position} on the GPU and {cpu.Position} on the CPU.");
            Near(cpu.Size, read[at + 3], 2e-3f, i, "size");
            Near(cpu.Color.X, read[at + 4], 1e-4f, i, "red");
            Near(cpu.Color.Y, read[at + 5], 1e-4f, i, "green");
            Near(cpu.Color.Z, read[at + 6], 1e-4f, i, "blue");
            Near(cpu.Color.W, read[at + 7], 1e-4f, i, "opacity");
            Near(cpu.Rotation, read[at + 8], 1e-4f, i, "rotation");
            Near(cpu.Glow, read[at + 9], 1e-6f, i, "glow");
        }

        Assert.Equal(0, gpu.ValidationErrors);
    }


    // Pools stepped on the GPU: each test draws simulated emitters frame by frame, the way the renderer does, and
    // reads back what the pools hold.
    private static readonly Vector3 Eye = new(0f, 1f, -10f);
    private static readonly Vector3 Forward = Vector3.UnitZ;
    private const long Key = 7L << 32;

    private static ParticleEmitter Fountain(bool simulated)
    {
        var emitter = new ParticleEmitter(512, 2f, 0.3f);
        return (simulated ? emitter.Simulated() : emitter).Rate(2000f).Scatter(2f).Gravity(9.8f);
    }

    [Fact]
    public void The_same_ticks_give_the_same_particles_twice()
    {
        var (state, instances) = TwoRunsOf(Fountain(true));

        Assert.Equal(state.First, state.Second);
        Assert.Equal(instances.First, instances.Second);
    }

    [Fact]
    public void A_simulated_burst_lands_where_the_stateless_one_does()
    {
        ParticleEmitter Burst(bool simulated)
        {
            var emitter = new ParticleEmitter(256, 2f, 0.3f);
            return (simulated ? emitter.Simulated() : emitter).Burst().Outward(3f).Gravity(9.8f).Drag(0.5f);
        }

        var place = Matrix4x4.CreateTranslation(Place);
        // Drawn half a tick past the 29th, the pool's last state is at the 30th: half a second.
        using var pools = new Pools(_shared);
        pools.Frame(DrawOf(Burst(true), place, 29.5f * Tick));
        var states = States(pools.State());
        var cpu = Stateless(Burst(false), place, Ticks * Tick);

        Assert.Equal(256, cpu.Count);
        Assert.Equal(256, states.Count(s => s.Alive));
        foreach (var s in states.Where(s => s.Alive))
        {
            var expected = cpu[(int)s.Birth].Position;
            Assert.True(Vector3.Distance(expected, s.Position) < 1e-3f, $"Birth {s.Birth} is at {s.Position} on the GPU and {expected} on the CPU.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Warm_up_matches_stepping_tick_by_tick()
    {
        var emitter = Fountain(true);
        using var stepped = new Pools(_shared);
        for (int tick = 0; tick <= 60; tick++)
        {
            stepped.Frame(DrawOf(emitter, Matrix4x4.Identity, tick * Tick));
        }

        using var warmed = new Pools(_shared);
        warmed.Frame(DrawOf(emitter, Matrix4x4.Identity, 60 * Tick));

        Assert.Equal(stepped.State(), warmed.State());
        Assert.Equal(0, stepped.Errors + warmed.Errors);
    }

    [Fact]
    public void A_full_pool_drops_new_births()
    {
        var emitter = new ParticleEmitter(100, 1f, 0f).Simulated().Rate(1000f).Scatter(1f);
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 30; tick++)
        {
            pools.Frame(DrawOf(emitter, Matrix4x4.Identity, tick * Tick));
        }

        var alive = States(pools.State()).Where(s => s.Alive).Select(s => s.Birth).Order();

        Assert.Equal(Enumerable.Range(0, 100).Select(i => (uint)i), alive);
        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Particles_are_drawn_furthest_first()
    {
        using var pools = new Pools(_shared);
        var emitter = Fountain(true);
        for (int tick = 0; tick < 20; tick++)
        {
            pools.Frame(DrawOf(emitter, Matrix4x4.Identity, tick * Tick));
        }

        var drawn = pools.Drawn();
        int live = States(pools.State()).Count(s => s.Alive && s.Age >= 0f);
        var depths = drawn.Select(p => Vector3.Dot(p.Position - Eye, Forward)).ToArray();

        Assert.True(live > 100, $"Only {live} particles are alive.");
        Assert.Equal(live, drawn.Length);
        for (int i = 1; i < depths.Length; i++)
        {
            Assert.True(depths[i] <= depths[i - 1], $"Particle {i} is at depth {depths[i]}, behind the one before it at {depths[i - 1]}.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Pools_of_thousands_and_of_hundreds_are_each_drawn_furthest_first()
    {
        // Thousands of keys sort over more than one workgroup's block, and hundreds within less than one.
        ParticleEmitter Cloud(int count) => new ParticleEmitter(count, 3f, 0f).Simulated().Burst().FromSphere(4f).Scatter(1f);

        var list = new ParticleDrawList();
        list.Clear(Tick);
        new ParticleEffect().Add(Cloud(5000)).Add(Cloud(300)).Emit((int)(Key >> 32), 5.5f * Tick, Matrix4x4.Identity, 1f, list);
        using var pools = new Pools(_shared);
        pools.Frame(list.Simulated.ToArray());

        foreach (var (pool, count) in new[] { (0, 5000), (1, 300) })
        {
            var depths = pools.Drawn(pool).Select(p => Vector3.Dot(p.Position - Eye, Forward)).ToArray();

            Assert.Equal(count, depths.Length);
            for (int i = 1; i < depths.Length; i++)
            {
                Assert.True(depths[i] <= depths[i - 1], $"In pool {pool}, particle {i} is at depth {depths[i]}, behind the one before it at {depths[i - 1]}.");
            }
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Particles_at_the_same_depth_are_drawn_in_birth_order()
    {
        ParticleEmitter Dropped(bool simulated)
        {
            var emitter = new ParticleEmitter(200, 2f, 0f);
            return (simulated ? emitter.Simulated() : emitter).Burst().Gravity(9.8f);
        }

        using var pools = new Pools(_shared);
        pools.Frame(DrawOf(Dropped(true), Matrix4x4.Identity, 9.5f * Tick));
        var drawn = pools.Drawn();
        var cpu = Stateless(Dropped(false), Matrix4x4.Identity, 10 * Tick);

        Assert.Equal(cpu.Count, drawn.Length);
        for (int i = 0; i < drawn.Length; i++)
        {
            Assert.True(cpu[i].Variant == drawn[i].Variant, $"Particle {i} drawn is not birth {i}.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void A_simulated_fountain_draws_like_itself()
    {
        int errors = _shared.ValidationErrors;
        var empty = Picture(RenderEffects.All & ~RenderEffects.Particles, fountain: false);
        var first = Picture(RenderEffects.All & ~RenderEffects.Particles);
        var second = Picture(RenderEffects.All & ~RenderEffects.Particles);
        var off = Picture(RenderEffects.All);

        Assert.NotEqual(empty, first);
        Assert.Equal(first, second);
        Assert.Equal(empty, off);
        Assert.Equal(errors, _shared.ValidationErrors);
    }

    [Fact]
    public void Switching_particles_off_frees_the_pools()
    {
        var view = _shared.View(DebugView.None);
        view.Off = RenderEffects.All & ~RenderEffects.Particles;
        var pools = _shared.Renderer.FrameParts.FrameStages.BlendStage.Pools;
        var fountain = Fountain(true);
        view.Extras.Simulated = new[] { DrawOf(fountain, Matrix4x4.Identity, 0f) };
        _shared.Renderer.Render(view, []);
        view.Extras.Simulated = new[] { DrawOf(fountain, Matrix4x4.Identity, Tick) };
        _shared.Renderer.Render(view, []);
        bool resetWhileOn = pools.Work[0].Reset;

        view.Off = RenderEffects.All;
        _shared.Renderer.Render(view, []);
        int whileOff = pools.Work.Length;

        view.Off = RenderEffects.All & ~RenderEffects.Particles;
        view.Extras.Simulated = new[] { DrawOf(fountain, Matrix4x4.Identity, 3 * Tick) };
        _shared.Renderer.Render(view, []);

        Assert.False(resetWhileOn);
        Assert.Equal(0, whileOff);
        Assert.True(pools.Work[0].Reset, "A pool switched off and on again should start afresh.");
        view.Extras.Simulated = Array.Empty<SimulatedParticleDraw>();
        _shared.Renderer.Render(view, []);
    }

    [Fact]
    public void The_fountain_carries_on_while_the_unlit_view_shows()
    {
        // Without anti-aliasing, whose history the view would start over.
        byte[] lit = Picture(RenderEffects.AntiAliasing);
        byte[] back = Picture(RenderEffects.AntiAliasing, unlitFrom: 30);
        byte[] none = Picture(RenderEffects.AntiAliasing, fountain: false);

        // The fountain shows, and looks the same after half a second out of sight as after one in it.
        Assert.True(Differing(lit, none) > 200, "The fountain should show in the picture.");
        Assert.True(Differing(lit, back) < 20, $"{Differing(lit, back)} pixels differ after the unlit view.");
    }

    // How many pixels differ by more than 8 in a channel.
    private static int Differing(byte[] first, byte[] second)
    {
        int count = 0;
        for (int at = 0; at < first.Length; at += 4)
        {
            if (Math.Abs(first[at] - second[at]) > 8 || Math.Abs(first[at + 1] - second[at + 1]) > 8 || Math.Abs(first[at + 2] - second[at + 2]) > 8)
            {
                count++;
            }
        }

        return count;
    }

    // A second of the fountain drawn by the shared renderer under a sun, from a fresh pool, and the last frame's picture.
    // From tick unlitFrom until that picture, the frames show the unlit debug view.
    private byte[] Picture(RenderEffects off, bool fountain = true, int unlitFrom = int.MaxValue)
    {
        var emitter = Fountain(true);
        var view = _shared.View(DebugView.None);
        view.Off = off;
        view.Lights = new[] { new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f)), Radiance = new Vector3(5f) } };
        _shared.Renderer.Render(view, []);
        for (int tick = 1; tick < 60; tick++)
        {
            view.Extras.Simulated = fountain ? new[] { DrawOf(emitter, Matrix4x4.Identity, tick * Tick) } : Array.Empty<SimulatedParticleDraw>();
            view.Picture.DebugView = tick >= unlitFrom ? DebugView.Unlit : DebugView.None;
            _shared.Renderer.Render(view, []);
        }

        view.Picture.DebugView = DebugView.None;

        view.Extras.Simulated = fountain ? new[] { DrawOf(emitter, Matrix4x4.Identity, 60 * Tick) } : Array.Empty<SimulatedParticleDraw>();
        return _shared.Renderer.Capture(view, [], out _, out _);
    }

    private ((byte[] First, byte[] Second) State, (byte[] First, byte[] Second) Instances) TwoRunsOf(ParticleEmitter emitter)
    {
        (byte[] State, byte[] Instances) Run()
        {
            using var pools = new Pools(_shared);
            for (int tick = 0; tick < 60; tick++)
            {
                pools.Frame(DrawOf(emitter, Matrix4x4.Identity, tick * Tick));
            }

            Assert.Equal(0, pools.Errors);
            return (pools.State(), MemoryMarshal.AsBytes(pools.Drawn().AsSpan()).ToArray());
        }

        var (firstState, firstInstances) = Run();
        var (secondState, secondInstances) = Run();
        return ((firstState, secondState), (firstInstances, secondInstances));
    }

    // The emitter drawn under the test's key as an effect of its own, which is how the CPU numbers its particles too.
    private static SimulatedParticleDraw DrawOf(ParticleEmitter emitter, Matrix4x4 place, float age)
    {
        var list = new ParticleDrawList();
        list.Clear(Tick);
        new ParticleEffect().Add(emitter).Emit((int)(Key >> 32), age, place, 1f, list);
        return Assert.Single(list.Simulated);
    }

    private static List<Particle> Stateless(ParticleEmitter emitter, Matrix4x4 place, float age)
    {
        var list = new ParticleDrawList();
        list.Clear(Tick);
        new ParticleEffect().Add(emitter).Emit((int)(Key >> 32), age, place, 1f, list);
        return list.Stateless;
    }

    private readonly record struct State(Vector3 Position, float Age, Vector3 Velocity, uint Birth, bool Alive);

    // ParticleState in particle_ops.glsl: where it is and its age, its speed and lifetime, where it was, then its
    // birth number, whether it is alive, its dice number and a spare word.
    private static State[] States(byte[] bytes)
    {
        var floats = MemoryMarshal.Cast<byte, float>(bytes);
        var words = MemoryMarshal.Cast<byte, uint>(bytes);
        var states = new State[bytes.Length / 64];
        for (int i = 0; i < states.Length; i++)
        {
            int at = i * 16;
            states[i] = new State(
                new Vector3(floats[at], floats[at + 1], floats[at + 2]), floats[at + 3], new Vector3(floats[at + 4], floats[at + 5], floats[at + 6]), words[at + 12], words[at + 13] != 0);
        }

        return states;
    }

    // A device of the test's own with simulated pools on it, drawn a frame at a time.
    private sealed class Pools : IDisposable
    {
        private readonly int _errors;
        private readonly GpuFixture _gpu;
        private int _frame;

        public Pools(GpuFixture gpu)
        {
            _gpu = gpu;
            _errors = gpu.ValidationErrors;
            Device = new VulkanGpu(gpu.Context);
            Particles = new SimulatedParticles(Device);
        }

        public VulkanGpu Device { get; }

        public SimulatedParticles Particles { get; }

        public int Errors => _gpu.ValidationErrors - _errors;

        // Where the pools are seen from, and whether they run into the scene they were given.
        public TransparentView Camera { get; set; } = new(Eye, Forward, Matrix4x4.Identity);

        public bool Collide { get; set; }

        public void Frame(params SimulatedParticleDraw[] draws)
        {
            Particles.Upload(draws);
            Device.Queue.SubmitNow(list => Particles.Record(list, _frame++ % FrameRing.Count, Camera, Collide));
        }

        // A pool's states as the last frame left them, one 64-byte state per slot: the first pool's unless told.
        public byte[] State(int pool = 0)
        {
            var draw = Particles.Draws[pool];
            return ReadBack(Device, Particles.States, draw.Range.First * 64, draw.Range.Count * 64);
        }

        // A pool's particles as the last frame drew them, in the order it drew them: the first pool's unless told.
        public Particle[] Drawn(int pool = 0)
        {
            var draw = Particles.Draws[pool];
            uint count = MemoryMarshal.Read<uint>(ReadBack(Device, draw.Args, draw.ArgsOffset + 4, 4));
            int size = Marshal.SizeOf<Particle>();
            return MemoryMarshal.Cast<byte, Particle>(ReadBack(Device, draw.Instances, draw.InstanceOffset, (int)count * size)).ToArray();
        }

        public void Dispose()
        {
            Particles.Dispose();
            Device.Dispose();
        }
    }

    private static byte[] ReadBack(GpuDevice device, BufferId buffer, int offset, int size)
    {
        var bytes = new byte[size];
        if (size == 0)
        {
            return bytes;
        }

        var read = device.CreateBuffer(new BufferDescription((size + 3) & ~3, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        device.Queue.SubmitNow(list =>
        {
            list.Copy(buffer, offset, read, 0, size);
            device.Read(read, bytes);
        });
        Assert.True(device.Read(read, bytes), "The buffer was never read back.");
        device.Destroy(read);
        return bytes;
    }

    private static void Near(float cpu, float gpu, float within, int particle, string what) =>
        Assert.True(MathF.Abs(cpu - gpu) <= within, $"Particle {particle}'s {what} is {gpu} on the GPU and {cpu} on the CPU.");

    // Runs the dispatches in one frame, then renders until the buffer has been read back.
    private static void Run(GpuFixture gpu, FrameComputeDispatch[] dispatches, FrameShaderBuffer[] buffers, StorageBufferHandle readBack, Span<byte> into)
    {
        var storage = gpu.Renderer.StorageBuffers();
        var view = gpu.View(DebugView.None);
        StorageBufferHandle[] readBacks = [readBack];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], dispatches, buffers, readBacks);
        gpu.Renderer.Render(view, []);
        view.Extras.ShaderInputs = default;
        bool read = false;
        for (int frame = 0; frame < 8 && !read; frame++)
        {
            gpu.Renderer.Render(view, []);
            read = storage.TryRead(readBack, into, out _);
        }

        Assert.True(read, "The buffer was never read back.");
    }
}
