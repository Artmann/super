using System.Numerics;

namespace Super.Tests.Link;

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkHoldingTests
{
    /// <summary>The answer to a request.</summary>
    private static string Ask(LinkProgram program, string request)
    {
        program.Send(request);
        return program.Until("ok", "refused")[^1];
    }

    [Fact]
    public void Holds_an_entity_and_lets_go_of_it_with_the_speed_it_is_told_also_while_paused()
    {
        using var stage = new LinkStage();
        var ball = stage.World.Spawn(Transform.Identity);
        using var program = stage.Call();
        Ask(program, "pause");

        Assert.Equal("ok 2", Ask(program, $"hold {LinkLines.Id(ball)}"));
        Assert.Equal(new Held(), stage.World.Get<Held>(ball));

        Assert.Equal("ok 3", Ask(program, $"release {LinkLines.Id(ball)}"));
        Assert.Equal(new Held(LetGo: true), stage.World.Get<Held>(ball));

        Assert.Equal("ok 4", Ask(program, $"release {LinkLines.Id(ball)} {{\"velocity\": [3, 4.5, 0], \"spin\": [0, -2, 0]}}"));
        Assert.Equal(new Held(true, new Vector3(3f, 4.5f, 0f), new Vector3(0f, -2f, 0f)), stage.World.Get<Held>(ball));
    }

    [Theory]
    [InlineData("hold", "hold takes an entity, such as hold #12.0.")]
    [InlineData("hold #9.0", "There's no entity #9.0 in the game.")]
    [InlineData("release", "release takes an entity, and a speed if it's to have one, such as release #12.0 {\\\"velocity\\\":[3,4,0],\\\"spin\\\":[0,2,0]}.")]
    [InlineData("release #9.0", "There's no entity #9.0 in the game.")]
    [InlineData("release #1.0", "#1.0 isn't held.")]
    [InlineData("release #0.0 [1,2,3]", "release takes the speed as an object, such as {\\\"velocity\\\":[3,4,0],\\\"spin\\\":[0,2,0]}.")]
    [InlineData("release #0.0 {\"speed\":[1,2,3]}", "release has no speed. There is velocity and spin.")]
    [InlineData("release #0.0 {\"velocity\":[1,2]}", "velocity must be a list of 3 numbers.")]
    [InlineData("release #0.0 {\"spin\":[1,2,\"3\"]}", "spin must be a list of 3 numbers.")]
    [InlineData("release #0.0 {\"velocity\":[1,2,1e99]}", "velocity must be a list of 3 numbers.")]
    public void Refuses_what_does_not_fit_and_keeps_hold(string request, string why)
    {
        using var stage = new LinkStage();
        var held = stage.World.Spawn(new Health(1), new Held());
        var free = stage.World.Spawn(new Health(1));
        using var program = stage.Call();
        // Meeting the program lets go of what was held before it came.
        program.Until("playing");
        stage.World.Add(held, new Held());

        Assert.Equal($"refused 1 \"{why}\"", Ask(program, request));

        Assert.Equal(new Held(), stage.World.Get<Held>(held));
        Assert.False(stage.World.Has<Held>(free));
    }

    [Fact]
    public void Refuses_a_speed_that_is_not_JSON()
    {
        using var stage = new LinkStage();
        var ball = stage.World.Spawn(new Health(1));
        using var program = stage.Call();
        Ask(program, $"hold {LinkLines.Id(ball)}");

        Assert.StartsWith("refused 2 \"this is not valid JSON: ", Ask(program, $"release {LinkLines.Id(ball)} {{\"velocity\":"));
    }

    [Fact]
    public void Lets_go_of_what_is_held_when_the_program_leaves_and_keeps_the_speed_it_gave_before()
    {
        using var stage = new LinkStage();
        var held = stage.World.Spawn(new Health(1));
        var thrown = stage.World.Spawn(new Health(1));
        var program = stage.Call();
        Ask(program, $"hold {LinkLines.Id(held)}");
        Ask(program, $"hold {LinkLines.Id(thrown)}");
        Ask(program, $"release {LinkLines.Id(thrown)} {{\"velocity\":[1,2,3]}}");

        program.Dispose();

        Assert.True(SpinWait.SpinUntil(() => stage.Frame() >= 0 && stage.World.Get<Held>(held).LetGo, TimeSpan.FromSeconds(20)), "It's still held.");
        Assert.Equal(new Held(LetGo: true), stage.World.Get<Held>(held));
        Assert.Equal(new Held(true, new Vector3(1f, 2f, 3f)), stage.World.Get<Held>(thrown));
    }

    [Fact]
    public void Tells_nothing_of_the_hold_and_leaves_it_out_of_a_capture()
    {
        using var stage = new LinkStage();
        var ball = stage.World.Spawn(Transform.Identity);
        var (program, _) = stage.Watch();
        program.Send("pause");
        program.Until("ok 2");
        program.Send($"hold {LinkLines.Id(ball)}");
        program.Until("ok 3");

        Assert.DoesNotContain(stage.Step(program), line => line.StartsWith("set ", StringComparison.Ordinal) || line.StartsWith("unset ", StringComparison.Ordinal));
        program.Send("capture");
        var captured = program.Until("ok 5");
        Assert.Contains(captured, line => line.StartsWith("scene ", StringComparison.Ordinal));
        Assert.DoesNotContain(captured, line => line.Contains("held", StringComparison.OrdinalIgnoreCase));
    }
}
