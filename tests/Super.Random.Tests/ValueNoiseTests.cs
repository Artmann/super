namespace Super.Tests;

public class ValueNoiseTests
{
    private static ValueNoise Ground(int seed = 42) => new(new GameRandom(seed).Stream("ground"));

    [Fact]
    public void The_values_for_a_seed_are_pinned()
    {
        // Recorded from the class Hamlet and Terrain each carried before it moved here. A change breaks every
        // seeded landscape, so change these only on purpose.
        var noise = Ground();

        Assert.Equal(0.165591f, noise.Sample(0.3f, 0.7f), 6);
        Assert.Equal(0.272139f, noise.Sample(12.5f, -4.25f), 6);
        Assert.Equal(0.436519f, noise.Layered(3.1f, 8.6f, 4), 6);
    }

    [Fact]
    public void The_same_seed_gives_the_same_ground_and_another_seed_another()
    {
        Assert.Equal(Ground(7).Sample(5.5f, 2.5f), Ground(7).Sample(5.5f, 2.5f));
        Assert.NotEqual(Ground(7).Sample(5.5f, 2.5f), Ground(8).Sample(5.5f, 2.5f));
    }

    [Fact]
    public void It_repeats_every_256_units_so_a_texture_made_from_it_tiles()
    {
        var noise = Ground();

        Assert.Equal(noise.Sample(0.25f, 3.5f), noise.Sample(256.25f, 3.5f), 5);
        Assert.Equal(noise.Sample(0.25f, 3.5f), noise.Sample(0.25f, -252.5f), 5);
    }

    [Fact]
    public void It_changes_smoothly_between_neighbouring_points()
    {
        var noise = Ground();

        // A value from 0 to 1 that eases between lattice points a unit apart can't jump by much over a hundredth.
        for (float x = 0f; x < 20f; x += 0.01f)
        {
            Assert.InRange(MathF.Abs(noise.Sample(x + 0.01f, 1.3f) - noise.Sample(x, 1.3f)), 0f, 0.02f);
        }
    }

    [Fact]
    public void Layers_stay_from_0_to_1_and_add_finer_detail()
    {
        var noise = Ground();

        float roughest = 0f;
        for (float x = 0f; x < 10f; x += 0.05f)
        {
            float layered = noise.Layered(x, 4.2f, 5);
            Assert.InRange(layered, 0f, 1f);
            roughest = MathF.Max(roughest, MathF.Abs(layered - noise.Layered(x, 4.2f, 1)));
        }

        Assert.True(roughest > 0.05f, $"Five octaves differed from one by at most {roughest}.");
    }
}
