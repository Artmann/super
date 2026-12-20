using System.Numerics;

namespace Super.Tests;

public class AmbienceZoneTests
{
    // A box 4 m along x, 2 m up and 6 m along z, so it reaches 2, 1 and 3 m from its middle, with 4 m of fade.
    private static readonly AmbienceZone Box = AmbienceZone.Box(new Vector3(4f, 2f, 6f), fade: 4f);

    private static float Weight(AmbienceZone zone, Vector3 listener, Quaternion? turn = null) =>
        AmbienceZoneWeights.Weight(zone, Vector3.Zero, turn ?? Quaternion.Identity, listener);

    [Fact]
    public void Inside_the_box_the_weight_is_one()
    {
        Assert.Equal(1f, Weight(Box, new Vector3(1.9f, -0.9f, 2.9f)));
    }

    [Fact]
    public void Halfway_through_the_fade_the_weight_is_a_half()
    {
        // 2 m past the box's side at x = 2.
        Assert.Equal(0.5f, Weight(Box, new Vector3(4f, 0f, 0f)), 1e-6f);
    }

    [Fact]
    public void Past_a_corner_the_fade_counts_from_the_nearest_point_of_the_box()
    {
        // 3 m past the side at x = 2 and 4 m past the side at z = 3 is 5 m from the corner, past the 4 m fade.
        Assert.Equal(0f, Weight(Box, new Vector3(5f, 0f, 7f)));

        // 1.2 m and 1.6 m past them is 2 m from the corner: halfway.
        Assert.Equal(0.5f, Weight(Box, new Vector3(3.2f, 0f, 4.6f)), 1e-6f);
    }

    [Fact]
    public void A_turned_box_reaches_along_its_own_axes()
    {
        // Turned a quarter about y, the box's 3 m along z lies along x.
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);

        Assert.Equal(1f, Weight(Box, new Vector3(2.9f, 0f, 0f), quarter));
        Assert.Equal(0.5f, Weight(Box, new Vector3(0f, 0f, 4f), quarter), 1e-6f);
    }

    [Fact]
    public void A_sphere_fades_from_its_surface()
    {
        var sphere = AmbienceZone.Sphere(radius: 2f, fade: 4f);

        Assert.Equal(1f, Weight(sphere, new Vector3(0f, 1.9f, 0f)));
        Assert.Equal(0.75f, Weight(sphere, new Vector3(0f, 0f, -3f)), 1e-6f);
        Assert.Equal(0f, Weight(sphere, new Vector3(6f, 0f, 0f)));
    }

    [Fact]
    public void Without_a_fade_the_weight_is_one_inside_and_none_outside()
    {
        var sharp = AmbienceZone.Box(new Vector3(2f), fade: 0f);

        Assert.Equal(1f, Weight(sharp, new Vector3(1f, 0f, 0f)));
        Assert.Equal(0f, Weight(sharp, new Vector3(1.01f, 0f, 0f)));
    }

    [Fact]
    public void A_zone_of_higher_priority_mutes_the_ones_under_it_by_its_weight()
    {
        // A cabin at three quarters, over a forest heard in full and a meadow at half.
        Span<(int Priority, float Weight)> zones = [(0, 1f), (1, 0.75f), (0, 0.5f)];

        AmbienceZoneWeights.Mute(zones);

        Assert.Equal(0.25f, zones[0].Weight, 1e-6f);
        Assert.Equal(0.75f, zones[1].Weight, 1e-6f);
        Assert.Equal(0.125f, zones[2].Weight, 1e-6f);
    }

    [Fact]
    public void Zones_of_one_priority_dont_mute_each_other()
    {
        Span<(int Priority, float Weight)> zones = [(2, 1f), (2, 0.5f)];

        AmbienceZoneWeights.Mute(zones);

        Assert.Equal(1f, zones[0].Weight);
        Assert.Equal(0.5f, zones[1].Weight);
    }

    [Fact]
    public void The_loudest_zone_above_mutes_a_zone_not_their_sum()
    {
        // Two zones above, at a half and three quarters, leave a quarter, not nothing.
        Span<(int Priority, float Weight)> zones = [(0, 1f), (1, 0.5f), (2, 0.75f)];

        AmbienceZoneWeights.Mute(zones);

        Assert.Equal(0.25f, zones[0].Weight, 1e-6f);

        // The middle zone is quieted by the one above it alone: a half of a quarter.
        Assert.Equal(0.125f, zones[1].Weight, 1e-6f);
        Assert.Equal(0.75f, zones[2].Weight, 1e-6f);
    }

    [Fact]
    public void A_negative_size_or_fade_is_refused()
    {
        var size = Assert.Throws<ArgumentOutOfRangeException>(() => AmbienceZone.Box(new Vector3(2f, -1f, 2f), fade: 1f));
        var fade = Assert.Throws<ArgumentOutOfRangeException>(() => AmbienceZone.Sphere(2f, fade: -1f));
        var radius = Assert.Throws<ArgumentOutOfRangeException>(() => AmbienceZone.Sphere(float.NaN, fade: 1f));

        Assert.StartsWith("An ambience zone's size must be 0 or more on each side, not <2, -1, 2>.", size.Message);
        Assert.StartsWith("An ambience zone's fade must be 0 or more, not -1.", fade.Message);
        Assert.StartsWith("An ambience zone's radius must be 0 or more, not NaN.", radius.Message);
    }
}
