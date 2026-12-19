using System.Numerics;
using Super.Testing;

namespace Super.Tests;

public class ViewPointerTests
{
    private sealed class Pointing(Input input) : IGame
    {
        public Vector2 Tick { get; private set; }

        public Vector2 Drawn { get; private set; }

        public void Update(GameTime time) => Tick = input.Mouse.Position;

        public void Draw(View view) => Drawn = view.Pointer;
    }

    [Fact]
    public void Pointer_Is_Ahead_Of_The_Tick_Position_Until_The_Next_Tick()
    {
        using var run = HeadlessGame.Create<Pointing>(1);
        run.Input.MoveMouse(new Vector2(10f, 20f));
        run.Ticks(1);

        run.Input.MoveMouseNow(new Vector2(50f, 60f));
        run.Frame(0.5f);

        Assert.Equal(new Vector2(10f, 20f), run.Game.Tick);
        Assert.Equal(new Vector2(50f, 60f), run.Game.Drawn);

        run.Ticks(1);

        Assert.Equal(new Vector2(50f, 60f), run.Game.Tick);
    }
}
