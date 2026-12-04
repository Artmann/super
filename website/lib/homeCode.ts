// The code on the home page, already coloured with the .k, .t, .s, .c and .n classes from globals.css.
// Each sample uses API that exists in src/, so keep them in step when it changes.

export const worldCode = `<span class="k">public sealed class</span> <span class="t">Waves</span>(<span class="t">World</span> world) : <span class="t">ISystem</span>
{
    <span class="k">public void</span> Update(<span class="t">GameTime</span> time)
    {
        <span class="k">if</span> (time.Tick % <span class="n">300</span> == <span class="n">0</span>)
        {
            world.Spawn(<span class="k">new</span> <span class="t">Enemy</span>(),
                <span class="t">Transform</span>.At(<span class="k">new</span>(<span class="n">0f</span>, <span class="n">0f</span>, <span class="n">-20f</span>)));
        }
    }
}

<span class="k">public sealed class</span> <span class="t">Outpost</span>(<span class="t">Systems</span> systems) : <span class="t">IGame</span>
{
    <span class="k">readonly</span> <span class="t">Systems</span> _systems = systems
        .Add&lt;<span class="t">Waves</span>&gt;().Add&lt;<span class="t">Towers</span>&gt;().Add&lt;<span class="t">Bullets</span>&gt;();

    <span class="k">public void</span> Update(<span class="t">GameTime</span> time) =&gt; _systems.Update(time);
}
`;

export const testCode = `[<span class="t">Fact</span>]
<span class="k">public void</span> Starting_goes_through_loading_to_the_house()
{
    <span class="k">using var</span> run = <span class="t">HeadlessGame</span>.Create&lt;<span class="t">RoomsGame</span>&gt;(<span class="n">1</span>);
    run.HoldLoading();
    run.Input.Press(<span class="t">Control</span>.Start);
    run.Ticks(<span class="n">1</span>);
    <span class="t">Assert</span>.True(run.States&lt;<span class="t">Screen</span>&gt;().Is(<span class="t">Screen</span>.Loading));
    <span class="t">Assert</span>.Contains(run.ShownText,
        s =&gt; s.Text == <span class="s">"Loading 0%"</span>);

    run.FinishLoading();
    run.Ticks(<span class="n">1</span>);
    <span class="t">Assert</span>.Equal(<span class="t">Room</span>.House, run.Game.CurrentRoom);
}
`;

export const jsonCode = `{
  <span class="t">"cannon"</span>: { <span class="t">"range"</span>: <span class="n">6</span>, <span class="t">"damage"</span>: <span class="n">12</span>, <span class="t">"cost"</span>: <span class="n">40</span> },
  <span class="t">"frost"</span>:  { <span class="t">"range"</span>: <span class="n">5</span>, <span class="t">"slow"</span>: <span class="n">0.4</span>, <span class="t">"cost"</span>: <span class="s">"fifty"</span> }
}
`;

export const agentPrompt = `Set up a game in this folder with Super, a C# game
engine used as a library. It needs the .NET 10 SDK.

1. Create a solution with a console project for the game.
2. Add the Super package: dotnet add package Super
3. Replace Program.cs with the spinning cube from
   docs/getting-started.md.
4. Add an xUnit test project with one headless test
   that uses HeadlessGame and [Seeds].
5. Build, run the tests, then take a screenshot with
   --seed 7 --ticks 60 --screenshot shots/first.png
   and look at it.
`;
