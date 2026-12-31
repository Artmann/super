# Game states

A menu, a loading screen, the house and the outside are all states of one game.
Name them with your own enum and ask for `States<YourEnum>`.
There's nothing to register.

```csharp
public enum Screen { Menu, House, Outside }

public class MyGame(States<Screen> screen, Actions<Control> actions, Walking walking) : IGame
{
    public void Load()
    {
        screen.OnEnter(Screen.House, BuildHouse);
        screen.OnExit(Screen.House, SaveHouse);
    }

    public void Update(GameTime time)
    {
        if (screen.Is(Screen.Menu) && actions.Pressed(Control.Start))
        {
            screen.Set(Screen.House);
        }

        if (screen.Is(Screen.House))
        {
            walking.Update(time);
        }
    }

    // Draw as usual.
}
```

Moving between states never deletes anything by itself.
There's one game, so whatever isn't tied to a state carries through, such as a player, an inventory or a score.
To remove what belonged to a state, do it in `OnExit`, or tag ECS entities with [`ScopedTo`](ecs.md#entities-that-belong-to-a-state).

A game starts in the first value of the enum, unless `Load` calls `Set`.
Its `OnEnter` callbacks run after `Load`, before the first tick.

## How a change lands

`Set` is a request.
The rest of the tick finishes in the old state, then the exit callbacks run, then the enter callbacks, and the next `Draw` shows the new state.
So every system in a tick sees the same state, whatever order they run in.

- `Is` is how a system says where it runs. It's a plain `if`, so you still decide what runs and in what order.
- `Current` is the state now, and `Previous` is the state you came from, so entering the house can put the player at the right door.
- `Set` from an enter callback moves straight on, in the same tick. More than 32 changes in one tick throws, because that means two states keep sending each other back and forth.
- `Set` to the current state does nothing. If a tick calls `Set` twice, the last one wins.
- `Set` in `Draw` or `Ui` throws.
- Enter and exit callbacks can't read input, for the same reason `Load` can't: input belongs to `Update`.

## Entering a state again

`Reenter` leaves the current state and enters it again.
Its exit callbacks run, then its enter callbacks, and entities [scoped](ecs.md#entities-that-belong-to-a-state) to it are destroyed and built afresh.
`Previous` becomes the state itself.
Use it to restart a level, or to rebuild a state after [hot reload](hot-reload.md) changed the code that builds it.

```csharp
if (screen.Is(Screen.House) && actions.Pressed(Control.Restart))
{
    screen.Reenter();
}
```

It lands at the end of the tick, like `Set`, and the same rules apply.
A `Set` after it in the same tick replaces it, so `Set` to the current state cancels the reenter.
A `Reenter` after a `Set` enters the state that was set.

Pausing is a second enum, `States<Pause>`.
Each enum runs on its own, so a game can be paused in any area without a state for each combination.

In tests, `run.States<Screen>()` shows where the game is, and can jump straight there so a test doesn't have to play through the menu:

```csharp
run.States<Screen>().Set(Screen.House);
run.Ticks(1);
```

The [Rooms example](../examples/Rooms) uses states for its menu and playing, and [scenes](ecs.md#scenes) for the two rooms the player walks between, each [loaded behind a cover](#loading-a-scene).
One player and a coin count carry through.
Its tests are in [tests/Rooms.Tests](../tests/Rooms.Tests).

## Loading a scene

`scenes.Load` goes to a [scene](ecs.md#scenes) behind a cover and lifts the cover when the scene is ready to be seen.
There's no state to add and nothing to check.

```csharp
scenes.Load("crypt");

// In Ui, for more than a plain colour.
if (scenes.Loading.IsActive)
{
    new ProgressView("Loading", scenes.Loading.Progress, 1f);
}
```

The cover fades out, the scene is swapped and drawn behind it, and it stays at its colour until the scene's models and textures are loaded and its lighting has settled.
Then it fades in.
The [interface](interfaces.md) is drawn on top of the cover, so whatever `Ui` builds while `scenes.Loading.IsActive` is true is the loading screen.

| Member | What it does |
| --- | --- |
| `scenes.Load(name, cover, maxWait)` | Loads a scene file. `Load(build, ...)` loads one built in code |
| `scenes.Loading.IsActive` | True from the call until the cover starts to lift |
| `scenes.Loading.Progress` | From 0 to 1, for a bar. Content fills the first nine tenths, and the last tenth waits for the lighting |
| `scenes.Loading.OnStarted(hook)` | Runs the hook when a load starts, before the cover fades out |
| `scenes.Loading.OnDone(hook)` | Runs the hook when the scene is ready, as the cover starts to lift |

```csharp
// In Load.
scenes.Loading.OnStarted(() => music.Duck());
scenes.Loading.OnDone(() => player.Frozen = false);
```

- `cover` is a `Transition.Fade`, 0.6 seconds to black unless you give one. Any other transition throws, as it would show the scene at once.
- `maxWait` is the longest the cover stays at its colour, 10 seconds unless you say. Making [baked lighting](rendering.md#baking-without-a-build-step) for the first time can take minutes, and past the limit the scene shows as it is.
- `Update` keeps running behind the cover, so check `scenes.Loading.IsActive` where the game should wait, or freeze the player in `OnStarted`.
- Hooks run between ticks, so they can't read input.
- `scenes.Go` during a load ends it, and runs `OnDone`, unless the cover is still fading out; then it only changes which scene gets built.
- The [Rooms example](../examples/Rooms) loads each of its rooms this way, and shows the progress as text.
- Headless runs, `--screenshot`, `--record` and `--profile` have nothing to wait for, so a load there takes as long as its fade and a seed repeats. `run.HoldLoading()` holds one open in a test.

## Loading screens

To load with a state of your own instead, for a screen before the first scene or content that isn't a scene, watch `Content`.

A loading screen is another state that watches `Content`.
Name what the next area needs on entering, then move on when it's ready.

```csharp
screen.OnEnter(Screen.Loading, () => _houseModel = content.Model("models/house.glb"));

// In Update.
if (screen.Is(Screen.Loading) && content.IsLoaded)
{
    screen.Set(Screen.House);
}

// In Ui.
new Text($"Loading {content.Progress:P0}")
```

Files are read on background threads and sent to the GPU a little each frame, so the screen keeps moving.
Each frame spends up to `Graphics.Screen.UploadBudget` milliseconds sending what's ready, 2 by default, and always sends at least one item.
`Progress` runs from 0 to 1 over everything named since loading last finished, so a second loading screen starts from 0 again.

A state can wait for its content with `await` instead of checking each tick:

```csharp
screen.OnEnter(Screen.Loading, () => _loading = LoadHouse());

async Task LoadHouse()
{
    _houseModel = content.Model("models/house.glb");
    await content.Ready();
    screen.Set(Screen.House);
}
```

Loaded content is drawn at once, but some of its lighting arrives over the next frames: the [bounced light](rendering.md#bounced-light) fills in, reflection probes take their pictures, and [baked lighting](rendering.md#baking-without-a-build-step) is made, read and faded in.
[`scenes.Load`](#loading-a-scene) waits for all of it.
A loading screen of your own can read `GameStats.LightingSettled`, which is false while any of that is under way, with the level drawn behind an opaque interface.
It says what the last frame drew, so wait a moment after the level is first drawn before trusting it, and give the wait a limit.
It's always true in a screenshot, a recording or a profile, and it depends on the machine, so it mustn't decide anything a seed has to repeat.

`content.Ready()` is done once everything named so far is loaded, as `IsLoaded` says.
The code after the `await` runs at the start of a tick, on the game's thread, as an `Update` does.
In a browser, content can fail to arrive.
Then `Ready` fails with a `ContentException`, so `_loading.IsFaulted` is true, `content.Failed` says what failed, and `content.Retry()` tries again.
See [Content that arrives as it's needed](web.md#content-that-arrives-as-its-needed).

A loading screen can mount a [bundle](content.md#bundles) the same way, with `await content.Mount("bundles/winter")` before it names what's in it.
A mount lands on a later tick even in a headless run, so a test ticks until the task is done.

You don't need a loading screen.
A model that's drawn before it's ready is waited for, so nothing pops in; the game just pauses on that frame.

Only the interactive window takes real time to load.
Headless runs, `--screenshot`, `--record` and `--profile` report everything loaded at once, so disk speed can't change which tick a seed leaves the loading screen on.
To test a loading screen, hold it open:

```csharp
run.HoldLoading();
run.Ticks(30);
Assert.True(run.States<Screen>().Is(Screen.Loading));

run.FinishLoading();
run.Ticks(1);
Assert.True(run.States<Screen>().Is(Screen.House));
```

A file that can't be read throws on the main thread, on the frame the problem is found.
Once a game is done with models and textures, it can let them go with `content.Models.Unload` and `content.Unload`.
Everything else stays for the life of the game.
