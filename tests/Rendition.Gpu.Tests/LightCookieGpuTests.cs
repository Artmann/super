using System.Numerics;

namespace Rendition.Gpu.Tests;

// A spot light shines through its cookie. The light stands a metre in front of a wall, pointing straight at it.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class LightCookieGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    // Places half a metre to either side of the wall's middle, well inside the light's cone.
    private const float Near = 0.35f;
    private const float Far = 0.65f;

    // Lets light through its top left quarter only.
    private static readonly LightCookie TopLeft = new(2, 2, [255, 0, 0, 0]);

    [Fact]
    public void A_cookie_lights_only_its_white_part_and_the_roll_turns_it()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);

        var plain = Corners(wall, Spot());
        var upright = Corners(wall, Spot() with { Cookie = TopLeft });
        var turned = Corners(wall, Spot() with { Cookie = TopLeft, CookieRoll = MathF.PI });

        Assert.All(plain, corner => Assert.True(corner > 30f, $"Without a cookie the whole cone should be lit, not {corner:F0}."));
        AssertOnlyLit(0, upright, plain);
        AssertOnlyLit(3, turned, plain);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Two_cookies_in_one_frame_keep_to_their_own_light()
    {
        using var wall = TestWall.Facing(gpu);
        var bottomRight = new LightCookie(2, 2, [0, 0, 0, 255]);

        var both = Corners(wall, Spot() with { Cookie = TopLeft }, Spot() with { Key = 3402, Cookie = bottomRight });
        var swapped = Corners(wall, Spot() with { Cookie = bottomRight });

        Assert.True(both[0] > 30f && both[3] > 30f, $"Each light should show its own quarter, not {both[0]:F0} and {both[3]:F0}.");
        Assert.True(both[1] < 5f && both[2] < 5f, $"Neither light reaches the other quarters, not {both[1]:F0} and {both[2]:F0}.");
        AssertOnlyLit(3, swapped, both);
    }

    private static void AssertOnlyLit(int lit, float[] corners, float[] expected)
    {
        for (int i = 0; i < corners.Length; i++)
        {
            if (i == lit)
            {
                Assert.True(MathF.Abs(corners[i] - expected[i]) < 2f, $"Corner {i} should stay as bright as {expected[i]:F0}, not {corners[i]:F0}.");
            }
            else
            {
                Assert.True(corners[i] < 5f, $"Corner {i} should be dark, not {corners[i]:F0}.");
            }
        }
    }

    // How bright the wall is in the top left, top right, bottom left and bottom right of the light's cone.
    private float[] Corners(TestWall wall, params LocalLight[] lights)
    {
        var pixels = TestWall.Shade(gpu, wall.Draws, lights);
        return
        [
            TestPixels.BrightnessAround(pixels, Size, Near, Near), TestPixels.BrightnessAround(pixels, Size, Far, Near),
            TestPixels.BrightnessAround(pixels, Size, Near, Far), TestPixels.BrightnessAround(pixels, Size, Far, Far),
        ];
    }

    private static LocalLight Spot() => new()
    {
        Key = 3401,
        Position = Vector3.Zero,
        Direction = -Vector3.UnitZ,
        Radiance = new Vector3(4f),
        Range = 6f,
        InnerAngle = 0.9f,
        OuterAngle = 0.95f,
    };
}
