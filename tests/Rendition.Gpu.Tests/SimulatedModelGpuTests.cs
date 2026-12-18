using System.Numerics;
using System.Runtime.InteropServices;
using Super;

namespace Rendition.Gpu.Tests;

// Simulated particles drawn as models: each slot of the pool writes a placing the next frame draws as a placed copy.
public sealed partial class SimulatedParticlesGpuTests
{
    // Sixty particles a second born at a point in a pool of 64 slots, standing still, half a metre across.
    private static ParticleEmitter Debris() =>
        new ParticleEmitter(64, 2f, 0f).Simulated().Rate(60f).FromPoint().Size(0.5f, 0.5f, Easing.Linear, 0f).Model(ModelRef.Cube);

    [Fact]
    public void A_model_pool_places_each_particle_at_its_size_and_leaves_empty_slots_at_nothing()
    {
        using var pools = new Pools(_shared);
        var draw = DrawOf(Debris(), Matrix4x4.CreateTranslation(Place), 10 * Tick);
        pools.Frame(draw);

        var placings = pools.Particles.Models.Placings;
        Assert.NotNull(placings);
        Assert.Equal(0, pools.Particles.Draws.Length);
        const int slots = 64;
        var states = States(ReadBack(pools.Device, pools.Particles.States, 0, slots * 64));
        var models = MemoryMarshal.Cast<byte, Matrix4x4>(PlacingModels(ReadBack(pools.Device, placings.Value, 0, slots * PlacedDraw.PlacingSize)));

        int alive = states.Count(s => s.Alive && s.Age >= 0f);
        Assert.InRange(alive, 5, 20);
        for (int i = 0; i < slots; i++)
        {
            var model = models[i];
            if (!states[i].Alive || states[i].Age < 0f)
            {
                Assert.Equal(default, model);
                continue;
            }

            Assert.True(Vector3.Distance(Place, model.Translation) < 1e-4f, $"Slot {i} stands at {model.Translation}, not at {Place}.");
            foreach (var column in new[] { new Vector3(model.M11, model.M12, model.M13), new Vector3(model.M21, model.M22, model.M23), new Vector3(model.M31, model.M32, model.M33) })
            {
                Assert.True(MathF.Abs(column.Length() - 0.5f) < 1e-4f, $"Slot {i} is {column.Length()} across, not 0.5.");
            }
        }

        Assert.Equal(0, pools.Errors);
    }

    // Each 80-byte placing's model matrix, without the swim after it.
    private static byte[] PlacingModels(byte[] placings)
    {
        int count = placings.Length / PlacedDraw.PlacingSize;
        var models = new byte[count * 64];
        for (int i = 0; i < count; i++)
        {
            placings.AsSpan(i * PlacedDraw.PlacingSize, 64).CopyTo(models.AsSpan(i * 64));
        }

        return models;
    }
}
