using System.Numerics;
using Super;

namespace Reef.Tests;

public class SwimmingTests
{
    [Fact]
    public void Turning_is_gentle_and_keeps_to_the_species_speeds()
    {
        Species[] kinds = [new("slow", 1f, 0, 0, MinSpeed: 2f, MaxSpeed: 3f, 1f, 1f), new("quick", 1f, 0, 0, MinSpeed: 4f, MaxSpeed: 20f, 1f, 1f)];
        Fish[] fish = [new Fish(0, 0), new Fish(0, 0), new Fish(1, 0)];
        Velocity[] velocities = [new(new Vector3(1f, 0f, 0f)), new(new Vector3(9f, 0f, 0f)), new(new Vector3(10f, 0f, 0f))];

        // The last push is ten times harder than a fish can turn, which is 7 metres per second each second.
        Swimming.Turn(velocities, [Vector3.Zero, Vector3.Zero, new Vector3(70f, 0f, 0f)], fish, kinds, seconds: 1f);

        Assert.Equal(2f, velocities[0].Value.X, 0.001f);
        Assert.Equal(3f, velocities[1].Value.X, 0.001f);
        Assert.Equal(17f, velocities[2].Value.X, 0.001f);
    }

    [Fact]
    public void Gliding_moves_a_fish_and_faces_it_the_way_it_swims()
    {
        Transform[] transforms = [Transform.At(new Vector3(0f, 15f, 0f), 1.8f)];

        Swimming.Glide(transforms, [new Velocity(new Vector3(4f, 0f, 0f))], new ReefBounds(new ReefSettings()), seconds: 0.5f);

        Assert.Equal(new Vector3(2f, 15f, 0f), transforms[0].Position);
        Assert.Equal(1f, Vector3.Transform(Vector3.UnitZ, transforms[0].Rotation).X, 0.001f);
        Assert.Equal(new Vector3(1.8f), transforms[0].Scale);
    }

    [Fact]
    public void A_fish_half_as_long_beats_its_tail_twice_as_much()
    {
        Species[] kinds = [new("long", 2f, 0, 0, 1f, 9f, 1f, 1f), new("short", 1f, 0, 0, 1f, 9f, 1f, 1f)];
        Swim[] swims = [new Swim(0.1f, 1f, Phase: 1f), new Swim(0.1f, 1f, Phase: 1f)];
        var velocity = new Velocity(new Vector3(0f, 0f, 5f));

        Swimming.Stroke(swims, [velocity, velocity], [new Fish(0, 0), new Fish(1, 0)], kinds, seconds: 1f);

        // Five metres at 2.4 strokes a metre is 12, halved for the fish two metres long.
        Assert.Equal(7f, swims[0].Phase, 0.001f);
        Assert.Equal(13f, swims[1].Phase, 0.001f);
    }
}
