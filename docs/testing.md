# Testing

Super tests play your real game at full speed, with no window and no GPU, through the same `Update`, `Draw` and `Ui` code.
They run anywhere, including CI, and a failure tells you the seed and tick that replay it.

Reference your game from a normal xUnit test project.
The Super package has the test helpers, in `Super.Testing`, and the test project gets them through the game.
In this repository, reference the `Super.Testing` project.

```csharp
using Super;
using Super.Testing;

public class ColonyTests
{
    [Theory, Seeds(20)]
    public void Nobody_walks_into_a_wall(int seed)
    {
        using var run = HeadlessGame.Create<MyColony>(seed, services => services
            .AddColony()
            .AddSingleton<IWeather, EndlessWinter>());

        run.Invariant("nobody is inside a wall", game =>
            game.Colony.Workers.All(worker => !game.Map.IsWall(worker.Cell)));

        run.Ticks(20_000);

        Assert.Contains(run.Drawn, draw => draw.Key == run.Game.Colony.Hall.Id);
    }
}
```

`[Seeds(20)]` runs the test once for each seed from 1 to 20.
Runs share a process and go in parallel, because Super keeps no global state, so this fits in a pull request check.

## What a run gives you

| Member | What it does |
| --- | --- |
| `HeadlessGame.Create<TGame>(seed, services)` | Starts a game at 30 ticks per second. The callback registers services after Super's own, so it can replace them |
| `run.Ticks(count)` | Plays that many ticks, drawing after each one |
| `run.Game` | Your game object, to read its state |
| `run.Service<T>()` | A service the game was given, such as its `Physics` or `Actions<Control>`, so the game needs no property that only tests read |
| `run.Time`, `run.Seed` | The game's clock and seed |
| `run.Invariant(name, game => ...)` | A rule checked after every tick |
| `run.Input` | Plays keys, mouse, gamepad and actions |
| `run.Drawn` | The models the last `Draw` described, with their keys, transforms and `Meshes` (the [mesh mask](views.md#showing-some-meshes), or null for every mesh) |
| `run.Screen` | The [screen effects](rendering.md#screen-effects) the last frame showed, such as a hit's flash or a blur at speed |
| `run.Sounds` | What the mixer is playing: each sound's clip, channel, gain, pan and position in the clip. See [Audio in tests](audio.md#in-tests) |
| `run.ShownText` | Every piece of text the interface showed, with where it landed, its colour, size and weight. Text cut by a [line limit](interfaces.md#text-that-doesnt-fit) ends in "…" |
| `run.Debug` | The [debug shapes](debugging.md#in-tests) the last frame drew, as lines and labels, with `Count(channel)` |
| `run.FrameOf(id)` | Where the view given `.Id(id)` was laid out, so a test can [find it](#finding-a-view) |
| `run.Elements`, `run.Element(id)` | The [controls on screen](#reading-controls), with what each is, its label, the state it shows and where it is |
| `run.Play(script)` | Plays an [`InputScript`](command-line.md#scripted-input), such as one of the game's own, from the next tick |
| `run.ScreenSize` | The size the interface was laid out for |
| `run.States<T>()` | The [game states](states.md), to read or jump to |
| `run.Scenes`, `run.World` | The [scenes](ecs.md#scenes), to see which is open or go to another, and the world with every entity in it |
| `run.HoldLoading()`, `run.FinishLoading()` | Holds a [loading screen](states.md#loading-screens) or a [scene's load](states.md#loading-a-scene) open, then lets it finish |
| `run.ContentChanged()` | Acts as if a [content file](content.md#in-tests) was saved |
| `run.CodeChanged()` | Acts as if [hot reload](hot-reload.md) changed the code, so `CodeReloaded` runs on the next tick |
| `run.Frame(blend)` | Draws once more, between ticks |

## Fakes

Swap any service in one line, as `IWeather` is swapped above.
Your game asks for services in its constructor, so a test decides what it gets.

A test doesn't run your `Program.cs`, so it registers the services your game needs itself.
Keep them in one extension method that both call:

```csharp
public static class ColonyServices
{
    public static IServiceCollection AddColony(this IServiceCollection services) => services
        .AddSingleton<Colony>()
        .AddSingleton<IWeather, SeasonalWeather>();
}

// Program.cs
Game.Run<MyColony>(new GameOptions { Title = "Colony" }, services => services.AddColony());

// A test, with a fake added after the real one so it wins.
using var run = HeadlessGame.Create<MyColony>(seed, services => services
    .AddColony()
    .AddSingleton<IWeather, EndlessWinter>());
```

## Invariants

Invariants run every tick, so they catch a problem when it happens, not at the end of the run.
A failure says how to get back to that moment:

```
Invariant failed: nobody is inside a wall
  seed 17, tick 8,932
  replay: --seed 17 --ticks 8932 --screenshot failure.png
```

Run your game with those options and you get a picture of the exact frame where the rule broke.
See [the command line](command-line.md).

## Playing input

`run.Input` queues input for the next tick:

```csharp
run.Input.Press(Key.Space);                              // tap a key
run.Input.Hold(Key.W);                                   // keep it down
run.Input.Release(Key.W);
run.Input.Click(MouseButton.Left, at: new Vector2(640, 360));
run.Input.Click("build.Cabin");                          // the view given .Id("build.Cabin")
run.Input.Scroll(-2f);
run.Input.Stick(GamepadStick.Left, new Vector2(0f, 1f));
run.Input.ConnectGamepad("PS5 Controller");             // a pad by name, for its button prompts
run.Input.LoseFocus();                                   // the player switches to another window
run.Input.Type("hello");

// Actions directly, so the test still passes when the bindings change.
run.Input.Press(Control.Jump);
run.Input.Hold(Control.Move, new Vector2(1, 0));
run.Ticks(1);
```

`run.Input.MoveMouseNow(position)` is the exception: it moves the cursor at once, as the window does between ticks, to test what `Draw` does with `view.Pointer`.

To test a menu without the mouse, press the keys a player would and read `Focused`.
Tab moves focus only in a game that [turns it on](interfaces.md#focus-the-keyboard-and-the-gamepad):

```csharp
run.Input.Press(Key.Tab);                                // the first control
run.Ticks(2);
run.Input.Press(Key.Tab);                                // the next one
run.Ticks(2);
Assert.True(run.Element("options").Focused);

run.Input.Click("name");                                 // focus a text field
run.Ticks(2);
run.Input.Type("Ada");
run.Ticks(2);
Assert.Equal("Ada", run.Element("name").Value);
```

Fingers work the same way.
Give each finger a number to have two down at once:

```csharp
run.Input.Tap("quest-3");                                // down and up in one tick
run.Ticks(2);

run.Input.TouchDown(new Vector2(40, 90));                // a drag in a list
run.Ticks(1);
run.Input.TouchMove(new Vector2(40, 30));
run.Ticks(1);
run.Input.TouchUp();                                     // or TouchCancel(), which never taps
run.Ticks(1);
```

## Checking the screen

Layout and fonts are real in a headless run, so a test can check the interface the player would see:

```csharp
run.Ticks(1);
var title = Assert.Single(run.ShownText, shown => shown.Text == "Rooms");
Assert.True(title.Frame.Width < run.ScreenSize.X);
Assert.True(title.Bold);

var stone = Assert.Single(run.ShownText, shown => shown.Text == "Stone 6");
Assert.Equal(ShortColor, stone.Color);                   // the store is short of stone
```

Each `ShownText` has the `Color` it's drawn in, including colours it inherits from `.Foreground` around it, with any `.Opacity` around it folded into the alpha.
`Size` is the font size in pixels, `Bold` its weight, and `Font` the [font](interfaces.md#fonts) it's in, or null for the built-in one.

### Finding a view

Give a view an id with `.Id(...)` and a test finds it on screen without redoing the layout by hand:

```csharp
// In the game's Ui.
new BuildCard(kind).OnClick(() => Pick(kind)).Id($"build.{kind}")

// In a test.
run.Ticks(1);
var card = run.FrameOf("build.Cabin");
run.Input.Click("build.Cabin");                          // clicks the middle of it
```

`FrameOf` gives the area the view shows and takes clicks in, without a box's margin.
It's the layout from the last `Draw`, and the id is looked up when the click plays, so the view can move after the test asks for the click.
An id no view has, or one that two views share, throws and says which ids are on screen.
Ids inside a tooltip or a drag preview are found too, while it shows, so hover for about half a second of ticks before asking.
The same `.Id` also keeps a view's state when its siblings move, so give each one a different id among its siblings.

### Reading controls

Every built-in control says what it is, so a test can read the interface by meaning instead of by pixels.
`run.Elements` lists the controls on screen, in the order they're laid out, and `run.Element(id)` finds the one given `.Id(id)`:

```csharp
run.Ticks(1);
var volume = run.Element("volume");
Assert.Equal(UiRole.Slider, volume.Role);
Assert.Equal("0.7", volume.Value);                       // numbers in invariant text

var music = Assert.Single(run.Elements, element => element.Role == UiRole.Switch && element.Label == "Music");
Assert.True(music.Checked);
Assert.False(music.Disabled);
```

Each `UiElement` has a `Role` (`Button`, `Switch`, `Checkbox`, `Slider`, `Stepper`, `Picker`, `Option`, `ProgressBar`, `Gauge` or `TextField`), a `Label`, a `Value`, `Checked` for a switch, checkbox or a picker's option, `Disabled`, `Focused` for the one focus is on, and the `Frame` it shows in.
A text field's label is its prompt and its value the text, or dots for a secure field.
A button with only an icon is named after its icon, such as "Close".
A stepper's minus and plus are buttons of their own, and a picker lists each choice as an `Option`.

`Element` throws when no control has the id, listing the ids there are, and when more than one has it.
The id belongs to a control when it's on the control or on views that hold only it, such as its `.Frame(...)`.
An id on a stack of several controls belongs to none of them.
Your own views join the list with [`.Semantics(...)`](interfaces.md#controls-of-your-own).

To check the 3D world, look through `run.Drawn`:

```csharp
Assert.Contains(run.Drawn, draw => draw.Key == doorKey);
```

For the real picture, use [`--screenshot`](command-line.md), which needs a GPU.

## A whole example

The [Rooms tests](../tests/Rooms.Tests/RoomsTests.cs) walk a player through a menu, a loading screen and two rooms by playing input, and check states, scenes, text and the world:

```csharp
[Fact]
public void Starting_loads_the_house_behind_a_loading_screen()
{
    using var run = HeadlessGame.Create<RoomsGame>(1);
    run.HoldLoading();
    run.Input.Press(Control.Start);
    run.Ticks(30);
    Assert.True(run.Scenes.Loading.IsActive);
    Assert.Equal(Room.House, run.Game.CurrentRoom);
    Assert.Contains(run.ShownText, shown => shown.Text == "Loading 0%");

    run.FinishLoading();
    run.Ticks(1);
    Assert.False(run.Scenes.Loading.IsActive);
    Assert.Contains(run.ShownText, shown => shown.Text == "Coins: 0");
}
```

## A fast run

Most headless tests take a few milliseconds, and a handful take most of the time: the ones that cook real content, bake, or play many seeds of a big world.
Mark those with a trait, on the test or on its whole class:

```csharp
[Fact]
[Trait("Speed", "Slow")]
public void Every_seed_places_a_village_of_buildings() { ... }
```

Then leave them out while you work, and run everything before you merge:

```
dotnet test -c Release --filter "Speed!=Slow"
dotnet test -c Release
```

Super's own tests work this way, and mark a test slow when it takes more than about half a second on its own.

## Repeatability

Runs repeat exactly on the same build and the same kind of CPU.
Different CPU types can round decimal numbers differently, so don't compare runs across them.
Two rules keep runs repeatable:

- Take time from `GameTime` and randomness from `GameRandom`, never from the system clock or `System.Random`.
- `Draw` and `Ui` only read state.
  View memory is never part of the game's state.

## Planned

- Run logs, for recording game events and checking them in a test, aren't built yet:

```csharp
// Planned: not in Super yet.
log.Record(new TreeChopped(worker.Id, time.Tick));
Assert.True(run.Log.Contains<TreeChopped>());
```
