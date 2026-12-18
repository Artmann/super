using Forge;
using Microsoft.Extensions.DependencyInjection;
using Super;
using Super.Testing;

namespace Forge.Tests;

public sealed class HammerTests
{
    // The anvil's face, which the hammer's head should come down on and never sink into.
    private const float AnvilFace = 0.875f;

    // The smallest PNG there is, one white pixel, to stand in for the textures, so the test needs no cooked content.
    private static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static HeadlessRun<ForgeGame> Start()
    {
        var files = new MemoryContent();
        files.Add("textures/dot.png", Pixel);
        files.Add("textures/flames.png", Pixel);
        var content = new Content(files);
        return HeadlessGame.Create<ForgeGame>(1, services => services.AddSingleton(content));
    }

    [Fact]
    public void The_hammer_lands_on_the_anvil_once_each_blow()
    {
        using var run = Start();
        var lowest = float.MaxValue;
        var touches = new List<long>();
        bool down = false;
        long blow = (long)(ForgeGame.StrikeSeconds * run.Time.TicksPerSecond);
        for (long tick = 1; tick <= 4 * blow; tick++)
        {
            run.Ticks(1);
            var head = run.World.Get<Transform>(run.Game.Head);
            float bottom = head.Position.Y - head.Scale.Y / 2f;
            lowest = MathF.Min(lowest, bottom);
            // The head rests on the anvil a few ticks before it lifts again, so only the first of them is a blow.
            bool touching = MathF.Abs(bottom - AnvilFace) < 0.002f;
            if (touching && !down)
            {
                touches.Add(tick);
            }

            down = touching;
        }

        Assert.True(lowest > AnvilFace - 0.002f, $"The head sank to {lowest}, below the anvil's face.");
        Assert.True(touches.Count >= 4, $"The head touched the anvil {touches.Count} times in four blows.");

        // The head comes down once each blow, so the touches are a blow's ticks apart.
        for (int i = 1; i < touches.Count; i++)
        {
            Assert.Equal(blow, touches[i] - touches[i - 1]);
        }
    }
}
