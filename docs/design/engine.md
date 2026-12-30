# Engine design

The reasons behind Super's core: the game loop, views, cameras, input and states.

## Engine decisions

These are decided.
Each area's own decisions are in its file in this folder.

| Area | Choice | Why |
| --- | --- | --- |
| Projects | `Super`, which holds the world (`src/Super/World`, registered by `HostServices` for every game), `Super.Random`, optional `Super.Physics` and `Super.Testing`, and `Rendition`, which knows nothing of the others | Each layer stays usable without those above it |
| Namespaces | `Super.Random` keeps its types in the `Super` namespace | `using Super;` is enough, and it can't hide `System.Random` |
| Random generator | xoshiro256**, with streams seeded by hashing their name with FNV-1a | Fast and well tested. `string.GetHashCode` changes between runs, so it can't be used. A test pins the sequence, because changing it breaks every recorded seed |
| Per-draw color | A tint pushed with each draw, multiplied into the model's own material | Textured models keep their textures, and no draw needs a material of its own, so the 2040 material slots can't run out however many colors a game uses |
| Falling behind | The clock drops time beyond 0.25 seconds of backlog. After `FixedStepClock.Resume`, such as a browser tab coming back from the background, the next frame counts one tick at most and drops what was waiting | Trying to catch up after a stall would slow a struggling game further, and time the game wasn't shown isn't time the player played |
| A frame's ticks | `LoopSteps.Step(host, clock, seconds)` advances the clock and runs the ticks due. It's an extension so `GameLoop` stays under Roe's member limit. The window's play, recording and profiling, and the browser, all go through it | One place decides how real time becomes ticks |
| Closing | When the player closes the window, `WindowPlay.Run` hides it as soon as the loop ends, before the renderer and the game are disposed | Tearing them down takes a moment, and a window left frozen on screen meanwhile makes closing feel slow |
| Structure | Game code is plain classes behind `IGame`, with no built-in scheduler | The game's author owns the logic and the order it runs in |
| Phases after Update | `TickPhase` names three steps, `Movers`, `Characters` and `Rigs`, and `LoopTick` calls every `ITickHook.AfterUpdate` once for each, straight after `Update` and before animators and bursts. `ITickHook`'s two methods have empty defaults. `ByHand` on an entity tells the pieces that run in a phase to leave it alone | The engine orders its own pieces and the game still orders its own code, so "no built-in scheduler" holds for `Update`. Physics is optional, so the core can't call it by name, and a hook is how it joins a phase. A later scheduler can let a game's systems ask for a phase by the same names |
| Layers | A higher-level piece does its work by calling a public lower-level one, and what it needs that is private becomes the public step. Stepping down replaces one piece, not the area. Two public ways to do one thing are layered on each other, or one goes. A piece that belongs to a thing in the world is a component, and a component isn't done until a scene file can hold it. `tools/layers-count.sh` prints the numbers that show how far the examples lean on this | A game is written at the top level and steps down one level at a time, without rewriting what the level above did. `Emitter` over `view.Effects.Particles` and `Button` over `Pressable` were built this way first. An external editor can only change what a scene file can hold |
| Time | `Update` runs on fixed ticks, `Draw` once per displayed frame and blends between ticks | Repeatable simulation, whatever the frame rate |
| Drawing | Views are plain functions of state, called every frame | Nothing to keep in sync, and loading needs no special cases |
| View memory | Kept by Super under a key and the calling line. A new key goes straight to its target, and a key not drawn for a frame is forgotten | A loaded game appears finished, with no animations replaying, and memory can't grow forever |
| Virtual tree for the world | None, unlike React and SwiftUI | Games redraw most things each frame, so comparing trees gains little and allocates |
| Cameras | A `Camera` is a plain value the game keeps, since picking happens in `Update` and showing in `Draw` | Input can only be read in `Update`, so the camera can't belong to `Draw` alone |
| Camera kinds | Perspective by default, orthographic with `Size`, asymmetric with `Shift` in half screens | A shift keeps working when the window changes shape, which fixed frustum edges wouldn't |
| Orthographic depth | Spread evenly over `Reach` from the camera's position, 10,000 units unless the game sets another, more than the near plane | One fixed range wastes 32-bit depth on scenes a few hundred units deep, so layered decals flicker |
| Tall screens | `Camera.WideAs` widens the vertical field of view or `Size` in `Camera.Fitted(aspect)`, which the projection, `Ray` and shadow radius all go through. Off by default | One place keeps drawing and clicking in step, and games made for one window shape don't change |
| Camera boom | The game tests `BoomCamera.Arm` against its own walls and passes in the distance, by hand or from an `ICameraObstacles`. `AddSuperPhysics` registers one, `PhysicsCameraObstacles`, a 0.3 m ball swept along the arm that skips dynamic bodies and characters | Super.Physics is optional, so the core can't call it by name; an interface the core owns lets a rig find walls when physics is there and do without when it isn't. Skipping what can be pushed needs no layer set up, so it works with no configuration |
| Rig maths | `CameraTurn` is public, and `OrbitCamera`, `BoomCamera`, `FirstPersonCamera`, `FollowCamera`'s lag and `Shot.Orbit` all go through it | A game's own `CameraRig` is built from what the helpers are built from, and a shot and a rig that circle the same way can't drift apart |
| Orthographic shading | Super gives the renderer an eye far behind the camera | Shaders keep one way of finding the view direction |
| Unchanging objects | `View.Cached`, by key and version number | Static worlds aren't described again each frame |
| Tile maps | `view.TileMap` draws each 16 by 16 chunk of a `TileMap` through `View.Cached`, keyed by map, floor and chunk, under the chunk's `GridMap.ChunkVersion` mixed with the grid's placement and the `TileSet.Version`. Fitting a painted cell looks up a table of every pattern of joined sides, built once per group when the set is made | Painting one cell redraws one chunk, and a still map costs what replaying its cached lists does. The tables make fitting a lookup, and they're small: 16 entries for squares, 64 for hexes |
| Dependency injection | `Microsoft.Extensions.DependencyInjection`, resolved at startup only | Familiar, makes fakes one line, and costs nothing per frame |
| Global state | None | Many headless games can share one process |
| Randomness | `GameRandom` with named streams from one seed | A new roll in one system doesn't disturb another |
| Input sampling | Per-tick snapshot rolled before `Update`. A tap inside one tick is Down and Pressed for that tick, and Released the next. The window feeds keys to `Input`, the mouse to `MouseFeed` (where the interface takes its events first) and the gamepad to `GamepadInput.Polled`, and `Input.Roll` rolls all three | The window polls faster than the game ticks, and a short tap must not vanish |
| Gamepad setup | `GameWindow` asks GLFW about a joystick once on a pool thread as the window opens, so GLFW sets up its joysticks (on Windows, DirectInput listing every input device) while the renderer starts. `GamepadPoll` reports no gamepad until that's done, and `GameWindow.Dispose` waits for it before GLFW ends. A hidden window skips it | Done on the first poll, the setup held up the first frame by about a fifth of a second. GLFW wants joystick calls on the main thread, but the main thread makes none until the setup is done, and GLFW 3.4 ignores device changes until then |
| Input reads | Only in `Update`; `Draw`, `Ui` and `Load` throw | The screen stays a function of state, so a seed replays the same |
| Actions | The game's own enum, bound to a list of `Binding` values | Typed, no strings, and the list is plain data a settings screen can edit |
| Game states | `States<TEnum>`, checked with a plain `Is`, not systems registered per state | There's no scheduler, so the game's author keeps the order, and a check costs nothing |
| State changes | Requested with `Set`, landing at the end of the tick after `Update` | Every system in a tick sees one state, and the Draw after it shows the new one |

## Inner games

An inner game (`InnerGames.Start`, docs/inner-games.md) is a second `GameHost` in the same process: the same services a window's game gets, built again by `HostServices`, with the outer game's `UserData`, `Saves` and content files registered over its own.
It was made a whole host, and not a second world in the first one's services, so that everything a game reaches through its constructor is already apart: world, input, content, clock, states, scenes, transitions and the interface tree.
Nothing in the engine had to learn about a second world.
`InnerGames` is a tick hook and a draw hook of the outer host: it plays each inner host's tick before the outer `Update` and runs each inner host's `Draw` after the outer one.
Its list of games is also the content store's (`ContentItems.Inner`), which the window's `InnerScenes` reads to draw their pictures.
The inner host's `LoopTick` plays its `InputScript` into its own `Input` and `UiTree`, as a headless run's does.
The picture is drawn by an inner renderer; see "Frame structure" in [rendition.md](rendition.md).
The cost of the choice is that content is loaded and uploaded once for each game.

## Drawing on demand

`GraphicsScreen.DrawOnDemand` (docs/rendering.md) lets a live window rest while nothing it shows changes.
It is off by default and the game's choice, so `KeepGameChoices` treats it as it does vsync and the frame limits.
A picture that is out of date is worse than a frame too many, so whatever can't be told for certain draws.

`WindowPlay.PlayFrame` asks `FramesOnDemand.WantsFrame` after the pass's ticks.
Two small classes hold the decision, and neither needs a window:

- `FramesOnDemand` finds the reasons, from the loop, the `GameDisplay` and what `WindowPlay` tells it.
- `FrameDemand` counts the frames still due.

A reason is good for more than one frame.
The picture is blended between the last two ticks, so a change is whole only two ticks after it, and anti-aliasing then builds up over 48 frames, as many as a screenshot waits for.
A reason that comes again starts the count over.
The count starts full, so the first frames are always drawn.
With the setting off every pass starts it over too, so turning it on settles the picture first.

The interface has an exact signal, so it costs two frames instead.
`UiChanges`, which `LoopInterface.LayOut` shows every finished layout, compares the quads, the pictures and the blur that reach the screen with the last ones.
It looks only while the setting is on.
Comparing what is drawn and not what is described matters because `Ui` is described anew on every read, often with new closures.
The debug labels are drawn after the layout and aren't compared, as they belong to the frame; `DebugDraw.HasShapes` covers them.
The second frame is there for one that finds the swapchain out of date and isn't shown.

`EngineMotion` covers what the engine moves apart from the game's `Draw`: the open scene, the split screen, a cutscene, a transition, a look, a `view.Animate` on its way, debug shapes and inner games.
What an inner game shows can't be told from outside, so one that isn't `Hidden` keeps the window drawing.

The renderer has two signals of its own, in `Rendition.RendererCatchUp`, which extends `Renderer` from outside to keep it under Roe's member limit:

- `CatchingUp` says work is left that is spread over frames: light probes filling in, reflection probes in line, and bakes.
  Without rays, near probes also get [more updates after a light changed](probes.md#frames-that-stop), as resting ends the refreshes that would finish the change.
- `SettleSeconds` says how long a still scene goes on changing by the clock.
  Auto exposure adapts on the GPU and isn't read back, so it's given the time four stops take at the slower speed.
  In a baked area, a light counts as moving until it has held still for a second.
  The count of frames starts only after that time.

A reflection probe that updates `Always` is asked for again as soon as its picture is drawn, so a line with two or more of them is never empty, while a line with one is empty after every frame.
So those asks go in line as repeats (`RendererReflections.Update`), which `CatchingUp` leaves out, and only a probe's first picture is worth waiting for.
Instead `FrameDemand` makes the tail one frame longer for each such probe in the frame just drawn.
One is photographed a frame, from the front of the line, so each has its turn after the scene stands still, and the 48 frames of anti-aliasing then come after the last.
An interface change brings its two frames without a round, since the interface isn't in the probes' pictures.

The game's `Draw` doesn't run while the window rests.
Running it would let the engine compare what it describes, but describing a big world on every tick costs CPU time for nothing, and a `Draw` may queue work for a frame, such as a compute dispatch, that would then be lost or done twice.
So the game says when its picture changed, with `GameDisplay.Redraw`, as an editor's scene view does.
The inner games' `Draw` and the draw hooks don't run either.

`LoopDraw.Rest` does the rest of a frame's work once a tick:

- The sounds of entities follow them (`SoundSync`), and the audio commands are handed over.
- The interface is laid out, which is also how its change is found.

An error in `Ui` then stops the game as one in a frame does.
The loop waits by `FrameLimiter` at the tick rate while it rests, the way it does for a window without focus whose limit is 0.
So input is seen at most a tick late, and `BackendWatch` counts the rest as time presented.

Deciding on a frame and `Rest` itself make no garbage, apart from what the game's own `Ui` makes.
So `ArtStyle` compares two looks once for each `Use`, not on every pass, and `LoopInterface` keeps the stack it shows the game's interface in while the game gives the same one.

`FramesOnDemandTests` plays the passes itself, without a window, to check what brings a frame.
`RestingWindowTests` plays the real loop in a hidden window, with a test for each thing `WindowPlay` hands over: the input, the damaged picture, the ticks not drawn without focus, and the renderer's two signals.

Not yet:

- The browser's loop doesn't follow the setting.
- An inner game's `Redraw` doesn't reach the outer window.
- A game stopped by an error may keep drawing, as its ticks, which the count goes by, don't advance.

## The link into a running game

`--link` ([game-link.md](../game-link.md)) lets another program see a running game's entities, change them and pause it.
The rule behind its design is that the game never waits: what's costly happens on other threads, and what can't be sent is left out.
Only a game that ends waits, for at most half a second, so its last lines arrive.

- `GameLink` is the game thread's side. `WindowPlay` calls its `Step` in place of `LoopSteps.Step`, so requests are done between frames, and also while the game is paused.
- `LinkRequests` does what is asked, on that thread too.
- `LinkListener` takes the calls on a thread of its own.
- `LinkCaller` is one program on the line, with a thread that reads into its `LinkInbox` and one that sends from its `LinkOutbox`. Printed lines are dropped when it falls behind. Answers aren't: a program that leaves them unread has its next requests wait.
- `LinkWorld` is what that program is shown, and `WorldCopy` how the world gets from one thread to the other. The game copies its packed columns into it, which is quick, and only when the sender has finished with the last copy.
- `LinkEntities` and `LinkComponent<T>` find what changed since the last lines were sent, on the sending thread. They compare with what was sent, not with the copy before, so a copy that was passed over loses nothing but the values in between.
- `LinkSetting` does a `set`. It checks the fields as `ContentValidator` checks a scene file's, and puts them into a copy of the component one by one, not into one made anew: what only code can give, such as a private field, stays. A body or a collider goes through the form a file has for it and back.
- `LinkFiles` does `files`. The library reads what was sent and the open scene follows it at once, between ticks; see [scene files](world.md#scene-files).
- `LinkHolding` does `hold` and `release` with an internal `Held` component, which `Super.Physics` looks for in each sync. The core knows nothing of bodies, so any entity can have it.
- `SceneCapture` does a `capture`, on the game's thread, as it needs the world to stand still; see [scene files](world.md#scene-files).
- `LinkValues` writes components with the options that read scene files, but with converters that write. It never goes into an object a component refers to, as the game may be changing that. The lists of assets are the exception: they only grow, and a slot is only ever replaced whole.

A paused game holds its clock at the last tick, so what's drawn is that tick and not a blend on the way to it, and going on is smooth.

The link is a socket file and not a named pipe, as Windows lets other machines open those.
It's gated by `content.dev.json`, which the build never publishes, and not by a compile flag, since a game and its engine package are built apart.
So the code is in a published game, but nothing can turn it on.

## State and view

The rule for dividing data: if gameplay cares, it's state; if only the eyes care, it's view.
Views read state and never write it, so animation can't change a simulation's outcome.
Repeatability is promised for the same build on the same kind of CPU, because floating point results can differ between CPU types.
Cooked material graphs are held to more: their sine, cosine, power, exponent, log and atan2 come from `DMath`, so a graph cooks to the same bytes on any machine.

Keys are passed through to per-object motion vectors (`DrawItem.Key`; see [Motion vectors](rendition.md#motion-vectors)).
Particles work the same way: a `ParticleEffect` of chained emitters turns a key and an age into particles with no state from frame to frame (see [Particles](surfaces.md#particles)).

`View` keeps the camera, the models, the clock (`ViewClock`: the frame count, the tick and the blend) and view memory.
The rest is split into four parts reached from the view, each holding its own state for the frame, and `View.Begin` clears them all:

- `ViewLights` (`view.Lights`): the suns, the point and spot lights, and the shadow settings.
- `ViewIndirect` (`view.Indirect`): ambient occlusion, the screen bounce, light probes, the baked space and chunks, and reflection probes.
- `ViewSurroundings` (`view.Surroundings`): the sky, water, puddles and wind.
- `ViewEffects` (`view.Effects`): particles, decals, fog volumes, the finish, outlines and the screen transition.

`SceneRenderer` and `GameWindow` read them there, such as `view.Lights.Suns`, `view.Indirect.BakedSpace` and `view.Effects.Look.Post`.
The checks on a light live in `LightChecks`, and the checks on a model's options in `ModelOptions`.

## Lifecycle state in engine code

Many engine classes move through a lifecycle.
A background bake waits for pages, steps, waits for a readback and finishes; a mouse press becomes a click or a drag; a voice starts, plays, holds and fades out.
Each one writes its states down as one value, never as a set of bools and nullable fields that only make sense together.
A field that belongs to one state lives in that state, so code in another state can't read a stale value, and a new field can't be missed by one of several places that reset things by hand.

There is no shared state machine type.
The states carry different data, run on different threads, and some sit in hot paths where a table of transitions and delegates would cost more than the switch it replaces.
`States<TEnum>` is the game's own state machine and the only public one.
Engine code uses one of two shapes instead:

- States that carry no data of their own are a private enum in one field, and the work for each is a `switch` over it.
  `BakeJob`'s `Stage`, `States<TEnum>`'s pending change, and whether `Audio`'s device plays or is paused, and by whom, are written this way.
- States that carry data are a small closed set of types, such as a sealed record for each, matched with `switch` patterns, so each state holds exactly what it needs.
  This allocates on each change, which is fine for things that change a few times a second at most, such as a click or a new bake.
  `UiGestures` holds the mouse's gestures this way, `Renderer` its running background bake, and `LoopHalts` what stopped the game: an Update that threw still draws the world, a Draw that threw shows only the error and the line about reloads.

A nullable field can be the whole state when its value is the only data, as long as nothing else repeats it.
`Transitions` keeps a fade's pending change in one field, and that field being set is what says the cut is still to come.
`Animator` keeps the state a change left as a nullable record struct (`StateFadeOut`, in its `AnimatorClock`), which costs nothing per change, since every character changes state often: null means no cross-fade is running.

When two lifecycles can overlap, each gets its own field instead of one state for every combination.
`UiGestures` keeps what the left button holds (a click, a scroll bar's thumb or a slider's `SlideHold`) apart from a drag, which can be on any button, so a right drag can run while a left click stays held on something else.

Each change of state is one assignment, in a method named for the change.
Code that runs per sample or per draw keeps an enum on the object and decides once per block, not per item.

## The NuGet package

The engine is published as one package, Super.
`packaging/nuget/Super.Package.csproj` packs it and has no code of its own.
It references the engine's libraries with `PrivateAssets="all"`, so none of them is listed as a package Super depends on, and puts their assemblies, symbols and XML comments in `lib/net10.0` itself.
One package means a game can't get two versions of the engine's parts that don't fit, and has one thing to add.
It costs every game a dependency on xUnit, through `Super.Testing`, and on the C# compiler, through `Super.Cook.Materials`.

NuGet only lists a project's own package references, so a target before `CollectPackageReferences` asks each library for its references and adds them to the packaging project's.
No version is written twice, and a library that gets a new dependency needs no change to the packaging.

`src/Directory.Build.props` turns XML documentation files on for the libraries, with the warnings for a missing comment off.
A wrong `cref` is still an error.

The package also holds what a game's build needs, so a game's project file has nothing in it but the package reference:

- `buildTransitive/Super.targets`, which NuGet imports into the game and into any project that references the game, such as its tests.
  `build/Super.targets` imports the same file for a NuGet that doesn't know `buildTransitive`.
  It imports the two files the examples import, packed unchanged: `src/Super.Build/Super.targets` as `Super.Cook.targets`, and `src/Shaders.targets`, only when the project has a `Shaders` folder.
- `tools/super-cook`, the cook tool as it was built, without the other platforms' native libraries and without shaders, which it never draws with.
  The package's targets set `SuperCookPrebuilt` to it, and `Super.Cook.targets` then leaves out its project references to the tool and to `Super.Materials`, and runs that tool.
  Its files keep the folders they were built in, such as `runtimes/win-x64/native/Assimp64.dll`, since the tool's `deps.json` looks for its native libraries there.
  NuGet adds a wildcard file's folder to its `PackagePath` by itself, so the packaging names only `tools/super-cook/`; naming the folder too would pack every file twice over.
- `shaders/*.spv`, Rendition's compiled shaders, which the targets copy to the game's `shaders` output folder.
  The `*.layout.spv` files among them keep the binding names the GPU layer reads.
  The `*.dxil` files beside them are the same shaders for Direct3D 12, which a package packed on Windows carries, and the release fails to pack without them (`SuperRequireD3D12Shaders`).
  The shader includes are in `buildTransitive/Rendition/Shaders`, where `Shaders.targets` looks for them beside itself, as it does in `src`.
- `runtimes/win-x64/native/amd_fidelityfx_vk.dll`, which .NET finds there through the game's `deps.json`.
  NuGet doesn't pick that folder for a `win-arm64` publish, and `_SuperLeaveOutX64Files` in `Super.Cook.targets` leaves out the profiler's x86 and amd64 libraries, and FidelityFX when a game in this repository copies it, so the folder holds only ARM64 natives.

`packaging/nuget/smoke` is a small game and its tests that use the package and nothing else from the repository.
`.github/scripts/test-package.ps1` copies it outside the repository, where no `Directory.Build.props` reaches it, builds it against a `.nupkg` and runs its tests.
The game loads a JSON file and a model and uses its own shader, so a package that can't cook, import a model with the tool's Assimp, or compile fails there.
The script also checks that every native library the tool's `super-cook.deps.json` names for the machine it runs on, Windows or a Mac, is at that path in the package.
It first deletes that version from NuGet's global packages folder, since NuGet never unpacks a version twice.
CI runs it on every pull request, and the release runs it before publishing.

Releases are made by Release Please (`.github/workflows/release.yml`).
On each push to `main` it keeps a pull request open that raises `version.txt` and writes `CHANGELOG.md` from the conventional commits since the last release.
Merging that pull request makes the tag, such as `v1.0.0`, and a GitHub release.
The workflow then packs that tag with `-p:Version` on Windows, checks the package there and on a Mac, and pushes it to nuget.org.
It signs in with trusted publishing: `NuGet/login` trades the run's OIDC token for a key that lasts an hour, so the repository holds no API key.
The policy on nuget.org names this repository and `release.yml`.
Running the workflow by hand with a tag publishes that tag again, for a release that was tagged but not published.
