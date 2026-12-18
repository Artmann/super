using System.Numerics;
using System.Runtime.InteropServices;
using Super;

namespace Rendition.Gpu.Tests;

// Simulated particles roll the same dice on the GPU as stateless ones do on the CPU, and their nodes move and colour
// them the same way, so turning Simulated() on keeps an effect's look.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SimulatedParticlesGpuTests : IDisposable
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

    public SimulatedParticlesGpuTests()
    {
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
                    particleUpdate(spawnCount, updateCount, 1.0 / 60.0, s);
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
