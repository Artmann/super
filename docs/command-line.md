# The command line

Every Super game understands the same options, with no code of its own.
They let scripts, CI and coding agents take pictures, videos and profiles of an exact moment in a game, and change how it draws.

```
dotnet run -c Release --project MyColony -- --seed 42 --ticks 6000 --screenshot day-200.png
dotnet run -c Release --project MyColony -- --seed 42 --ticks 6000 --record day-200.mp4 --seconds 20
dotnet run -c Release --project MyColony -- --seed 42 --ticks 6000 --profile day-200.txt
dotnet run -c Release --project MyColony -- --script tooltip --ticks 40 --screenshot tooltip.png
```

## Capturing

| Option | What it does |
| --- | --- |
| `--seed N` | Seeds [`GameRandom`](random.md). The same seed plays the same game |
| `--ticks N` | Plays this many ticks first, as fast as the machine can. Needs `--screenshot`, `--record`, `--profile`, `--bake` or `--bake-check` |
| `--screenshot file.png` | Saves the picture at that moment, then exits. See [Screenshots](#screenshots) |
| `--record file.mp4 --seconds S` | Saves that many seconds of video, then exits. See [Videos](#videos) |
| `--fps N` | Frames per second for `--record`, 60 by default |
| `--size WxH` | The picture size in pixels, such as `1920x1080`, or `1080x1920` for a vertical video. The game's window size by default |
| `--profile file.txt` | Measures where the time goes. See [Profiling](profiling.md) |
| `--frames N` | How many frames `--profile` measures, 60 by default |
| `--script name` | Plays one of the game's [input scripts](#scripted-input) |
| `--no-validate` | Runs `--screenshot` or `--record` without the GPU backend's validation, which about halves how long a shot takes |
| `--probe-frames N` | The most frames `--screenshot` waits for the light probes, 2,048 by default. See [Screenshots](#screenshots) |
| `--neutral-lut` | Stamps a colour table that changes nothing in the top left corner of the `--screenshot`, and turns the game's own table off. Grade the picture in a paint program and cut the strip back out as a `.lut.png`; see [A colour table](rendering.md#a-colour-table). Needs a picture at least 1024 pixels wide |

`--screenshot`, `--record` and `--profile` can't run together.
A mistake in the options stops the game with a message saying what's wrong, such as `--record needs --seconds.`

## Changing how it draws

These work in the window and with `--screenshot`, `--record` and `--profile`, unless the table says otherwise.

| Option | What it does |
| --- | --- |
| `--graphics name` | Starts from a [quality preset or profile](rendering.md#quality-presets-and-profiles): `low`, `medium`, `high`, `ultra`, `fastest`, `auto`, or the path to a `.json` profile. `auto` picks the quality `Graphics.Recommend` gives for the GPU and prints it. It replaces the game's own settings but keeps its vsync, frame limit, drawing on demand and GPU backend, and the options below apply on top |
| `--gpu auto\|vulkan\|d3d12` | Picks the [GPU backend](rendering.md#choosing-the-gpu-backend): `auto`, the default, starts on Vulkan and on Windows falls back to Direct3D 12, `vulkan` uses only Vulkan and `d3d12` only Direct3D 12, which needs Windows. It wins over [`Graphics.Screen.Backend`](rendering.md#choosing-the-gpu-backend). A mistake, such as `--gpu dx11`, stops the game with `--gpu takes auto, vulkan or d3d12, not "dx11".` |
| `--render-scale N` | Draws the scene this many times the window's size each way, from 0.5 to 2, such as `2` for smoother edges or `0.5` for speed. The saved picture is still `--size`. Same as [`Graphics.Screen.RenderScale`](rendering.md#graphics-settings) |
| `--upscaler taa\|fsr\|stretch` | Picks what smooths edges and rebuilds the picture below a render scale of 1: the engine's TAA, the default, AMD FSR, or `stretch` for TAA at the scene's own size stretched to the window. Same as [`Graphics.Screen.Upscaler`](rendering.md#upscaling) |
| `--look name` | Starts with one of the [built-in looks](rendering.md#looks): `natural`, `painterly`, `candy`, `golden-hour`, `noir`, `horror`, `vhs`, `psx` or `security-camera`. It wins over the look the game picks, and the game can still change it later |
| `--no-materials` | Draws every surface as plain grey clay, to judge the lighting. Same as [`Graphics.Surfaces.Materials`](rendering.md#graphics-settings) set to false |
| `--no-trace` | Turns off ray tracing even on a GPU that has it, to see what a player without it gets: the bounced light fills in and follows changes more slowly. See [Ray tracing](rendering.md#ray-tracing) |
| `--speakers name` | Plays and records the sound for `stereo`, `headphones`, `quad`, `5.1` or `7.1` [speakers](audio.md#speakers), without saving the choice. The player's own choice by default |
| `--ui-scale N` | Makes the [interface](interfaces.md#scale) this many times bigger, such as `2` or `1.5`. The game's `UiScale` by default |
| `--parent-window handle` | Opens the game inside another program's window, given as its handle in decimal, such as an editor or launcher that shows the game in a panel. The game fills that window, the host sizes it from then on, so the game's own requests for a size or fullscreen are ignored, and it takes the keyboard only when clicked. Windows only, and only when playing in a window |
| `--vsync` | Plays in the window waiting for the display, so frames don't tear. Not with `--screenshot`, `--record` or `--profile`. See [Playing with vsync](#playing-with-vsync) |

## Seeing inside

| Option | What it does |
| --- | --- |
| `--stats` | Starts with the [stats panel](interfaces.md#showing-how-the-game-runs) on: frame rate, CPU and GPU time, draw calls, triangles and GPU memory. F3, or the game's own [`GameStats.ToggleKey`](interfaces.md#the-stats-key), shows and hides it. Not with `--profile` |
| `--debug a,b` | Shows these [debug drawing](debugging.md#channels) channels, such as `--debug ai,physics`, or `--debug grid,grid.labels` for [grid overlays](grids.md#seeing-a-grid-while-you-work) |
| `--debug-view trace` | Shows what a ray from the camera hits, as each surface's plain colour, and sky blue where it hits nothing, to check that rays see the scene you see. Needs a GPU that can trace. See [Ray tracing](rendering.md#ray-tracing) |
| `--debug-view probes` | Draws the [light probes](rendering.md#bounced-light) near the camera as small spheres, each shaded with the light it holds, so you can see where the bounce comes from. Same as setting [`Graphics.DebugView`](rendering.md#the-debug-view-from-a-game), and wins over it |
| `--debug-view hidden` | Draws an orange outline round every model [occlusion culling](rendering.md#seeing-what-is-hidden) left out for being hidden behind other things, through whatever hides it. Same as setting `Graphics.DebugView`, and wins over it |
| `--debug-view unlit` | Shows each surface's plain colour with no light, shadow or reflection on it, and sky blue where there is nothing, to judge a texture or a colour on its own. See [Seeing without light, and as wireframe](rendering.md#seeing-without-light-and-as-wireframe) |
| `--debug-view wireframe` | Draws the edges of every triangle in place of the filled surfaces, to see how a model is built. Not in the browser |
| `--log-input` | Writes each key, mouse button and focus change the game gets to the console, such as `input: key down Space`. For the [browser](web.md), where the page's query string gives the options; on the desktop it does nothing |
| `--link path` | Lets another program on this machine [look inside the game](game-link.md), change its components, pause it and step it, through a socket file at this path. Only in a game run from source, and only when playing in a window |

## Data and baking

| Option | What it does |
| --- | --- |
| `--saves folder` | Keeps [saved games](saves.md) in this folder. Without it, they go in the user data folder |
| `--user-data folder` | Keeps [user data](user-data.md) in this folder, the [bakes made while playing](rendering.md#baking-without-a-build-step) in its `Bakes` folder, and the [pipeline cache](rendering.md#the-pipeline-cache) in it. Runs without a window use a throwaway folder unless you give one |
| `--check-content` | Checks the game's data, prints every mistake and exits with 1 when there are any. See [Checking content](#checking-content) |
| `--bake` | Bakes the frame's lighting into the first content root, then exits. See [Baking lighting](#baking-lighting) |
| `--bake-check` | Exits with 1 when the frame's bake is missing or stale, saying what changed |
| `--bake-quality preview\|final` | How long `--bake` traces: `preview` for a quick look, `final`, the default, for the one to keep |

`--check-content`, `--bake` and `--bake-check` run on their own, without the capture options or each other.

## Checking content

`--check-content` finds the mistakes in a game's [JSON data](content.md#mistakes-are-caught-early) without playing it, for CI or after an edit:

```
dotnet run -c Release --project MyColony -- --check-content
```

It starts the game without a window, so it loads its catalogs as it always does, and needs no GPU.
Where play stops at the first catalog with a mistake, this goes on and lists the mistakes of them all, one a line:

```
items/axe.json:4: chopPower must be a number
recipes/bow.json:3: makes points at bow, but there is no Item called that
```

It exits with 1 when there are mistakes, and otherwise with 0 after a line such as `No mistakes in items, recipes.`
Every [scene file](ecs.md#scenes-in-files) and [prefab](ecs.md#prefabs) is checked too, whether or not the game uses it.
The game's [own rules](content.md#rules-of-your-own) are checked at the end, on every record that could be read.
When a rule says how to fix what it finds, that is a second line under the mistake, which starts with four spaces and `fix: `.
A rule that throws an error is named on the error output with the first file it failed on, and the exit code is 1.
When a rule looks up a record that is missing because of another mistake, that line says so. Fix the other mistake first.
An [inner game](inner-games.md) started by the end of `Load` is checked with it.
Run from source, it also writes the [schemas](content.md#your-editor-can-help), so they can be brought up to date without opening the game.
Where the files can't be written, such as a read-only checkout, it says so and the exit code still tells about the content.
JSON that doesn't parse fails the build before the check starts, as in play.

The game's constructor and `Load` run, but no tick and no `Draw`.
When they stop with an error, often because a record they need has a mistake, the mistakes found so far are printed and the error output says why it stopped.
What the game loads after that isn't checked, nor are its own rules, and the schemas are left as they were.
An error while the game closes is printed there too, but the exit code still tells about the content.

Not yet:

- Data a game loads later, such as between levels. Only what's loaded by the end of `Load` is checked.
- Files in a folder no catalog reads, other than `scenes`.
- A rule about a whole catalog, such as that one item is the first. A rule gets one record at a time.
- Schemas for the catalogs of an inner game. Its files are checked, but only the outer game's schemas are written.

## Screenshots

`--screenshot` renders the exact moment through the real renderer, so it needs a GPU.
Pictures come straight from the renderer, so other windows can't end up in them.
The same seed and ticks give the same picture, down to the byte, for a game built with [`Super.targets`](#in-the-build).

Before it saves, it keeps rendering that moment until the [light probes](rendering.md#bounced-light) near the camera are all drawn, so the bounced light is settled rather than still filling in.
It stops waiting after 2,048 frames, which a big scene without ray tracing can reach, and then says so.
`--probe-frames N` waits at most `N` frames instead, such as `--probe-frames 128` for a quicker shot.
The nearest probes are drawn first, so a shot that stops early has most of its bounced light, but it isn't the picture the full wait gives.
Use the same number for shots you compare.
No frame of a screenshot run waits for the display, so this goes as fast as the GPU can draw.
A screenshot is one still moment, so it has no [motion blur](rendering.md#motion-blur); take a `--record` to see the streaks.

A screenshot or a recording runs under the GPU backend's validation and prints how many messages it gave.
On Vulkan that's the validation layer, and on Direct3D 12 (`--gpu d3d12`) it's the debug layer, which comes with Windows' Graphics Tools, an optional feature in Windows' settings.
Without that feature a validated Direct3D 12 shot stops with `Direct3D 12's debug layer was asked for but isn't installed. Add Graphics Tools in Windows' optional features.`
On Windows 10 the debug layer still runs, but Direct3D 12 can't hand its messages to the engine there, so the count stays at 0; check Direct3D 12 changes on Windows 11.
Without the Vulkan SDK's validation layer, a validated Vulkan shot stops too, rather than quietly validating Direct3D 12 instead.
Check that count before showing a change.
When only the picture matters, `--no-validate` leaves validation out, which about halves the time, and the line says `not validated` instead.

`dotnet run` checks every project for changes before it starts the game, which takes a few seconds each time.
To take several shots of the same build, build once and start the program itself:

```
dotnet build -c Release MyColony
MyColony/bin/Release/net10.0/MyColony --seed 42 --ticks 6000 --screenshot day-200.png
```

When a [test invariant](testing.md#invariants) fails, its message gives the options that take you back to that tick.

## Videos

`--record` plays to `--ticks`, then saves `--seconds` of video.
A game that calls `Display.Quit()` while recording ends the video there, so it can stop once what it shows is done; `--seconds` is then the longest it runs.
It needs a GPU, and [ffmpeg](https://ffmpeg.org) on the PATH (`winget install Gyan.FFmpeg`, or on a Mac `brew install ffmpeg`).
A video runs as fast as the machine can make it, and the same seed gives the same frames and the same sound.
Unlike `--screenshot`, it doesn't wait for the light probes to settle.

The video includes the game's sound.
It's written beside the video as `file.wav`, added to the video at the end, and then deleted.
If adding it fails, the video is kept without sound, the WAV stays next to it, and one line says why:

```
Couldn't add sound to day-200.mp4: {error}. The sound is in day-200.wav.
```

## Scripted input

`--script` plays a named list of key presses, mouse moves, clicks and drags, so a screenshot can show a tooltip, a hover or a drag in progress.
A game lists its scripts in `IGame.Scripts`:

```csharp
public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
{
    ["tooltip"] = new InputScript().MoveMouse(SlotCenter(2)).Wait(30),
    ["drag"] = new InputScript().Drag(SlotCenter(0), SlotCenter(5)),
    ["craft"] = new InputScript().Click("craft").Wait(5),
    ["build"] = new InputScript().Press(Key.B).Click("build.Cabin").Wait(5),
};
```

| Step | What it does |
| --- | --- |
| `MoveMouse(position)` | Moves the cursor, in screen pixels, whatever the [interface scale](interfaces.md#scale) |
| `MoveMouse(id)` | Moves the cursor to the middle of the view given `.Id(id)` |
| `MoveMouse(() => position)` | Moves the cursor to where the function says when the step plays, such as a spot in the world under the camera |
| `MoveMouse(ui => position)` | The same, given the interface's last layout: `ui.ScreenMiddle(id)` is a view's middle in screen pixels |
| `Click(position)` | Moves there and clicks the left button |
| `Click(id)` | Clicks the middle of the view given `.Id(id)` |
| `Hold(button)`, `Release(button)` | Presses or lets go of a mouse button |
| `Press(key)` | Taps a key: down on one tick and up on the next. It takes a tick |
| `Hold(key)`, `Release(key)` | Holds a key down, or lets it go |
| `Type(text)` | Types the text, as into a focused [text field](interfaces.md#text-fields). It takes a tick |
| `Press(control)` | Taps an [action](input.md), whatever it's bound to. It takes a tick |
| `Hold(control)`, `Release(control)` | Holds an action as a button, or hands it back to its bindings |
| `Hold(control, vector)` | Holds an action at a vector, as a stick leaned that way, until `Release(control)` |
| `Drag(from, to)` | Presses at one place, moves and lets go at the other |
| `Drag(fromId, toId, button)` | The same between two views found by id, with any button (left if left out) |
| `Scroll(notches)` | Turns the wheel |
| `TouchDown(position, finger)`, `TouchDown(id, finger)` | Puts a finger down, in screen pixels or on the middle of a view. The finger is 0 if left out |
| `TouchMove(position, finger)`, `TouchUp(finger)` | Moves a finger that's down, or lifts it |
| `Tap(id)` | Taps the middle of a view: down, and up a tick later. It takes two ticks |
| `Swipe(from, to, ticks)`, `Swipe(id, by, ticks)` | Drags a finger over a few ticks (4 if left out) and lifts it at once, so a list flings on |
| `LeaveWindow()` | Moves the cursor out of the window |
| `Wait(ticks)` | Waits before the next step |

A script written with actions keeps working when the keys are rebound, and it's the way to script a stick: `new InputScript().Hold(Control.Move, new Vector2(0f, 1f)).Wait(60).Press(Control.Jump)`.
The game needs an `Actions<TControl>` for that enum, and a script that plays one it doesn't have stops the run and says so.

An id is looked up when its step plays, in the layout last drawn, so a script needs no pixel positions and keeps working when the layout changes.
An id no view has stops the run and lists the ids that are on screen.
A test plays the same scripts with [`run.Play(script)`](testing.md#what-a-run-gives-you), counting from the next tick.

Set `--ticks` past the end of the script.
While a script plays, the window ignores real input.
Asking for a name the game doesn't have lists the ones it does.
The [Crafting example](../examples/Crafting) has `tooltip`, `dragging`, `scrolled` and `crafted`:

```
dotnet run --project examples/Crafting -- --script tooltip --ticks 40 --screenshot tooltip.png
```

## Playing with vsync

```
dotnet run -c Release --project MyColony -- --vsync
```

A game draws as fast as the machine can unless it says otherwise, so the frame rate shows what it can really do, and fast movement may tear.
`--vsync` waits for the display on each frame instead, which stops the tearing and holds the frame rate at the display's, often 60.
Displays that can't run without vsync keep it on either way.
It does the same as setting [`Graphics.Screen.Vsync`](rendering.md#graphics-settings) to true from code.

## Capturing from code

Ask for `GameCapture` in your constructor and call it from anywhere in the game:

```csharp
internal sealed class MyColony(GameCapture capture) : IGame
{
    public void OnRaidStarted()
    {
        capture.Screenshot("captures/raid.png");
        capture.StartRecording("captures/raid.mp4", framesPerSecond: 60);
    }

    public void OnRaidEnded() => capture.StopRecording();

    // Load, Update and Draw as usual.
}
```

- `Screenshot` saves the next frame as a PNG, and creates the folders for you.
- `Screenshot(path, neutralLut: true)` stamps the neutral colour table on it, as `--neutral-lut` does.
  Turn `Graphics.Picture.ColorLut` off first so the game's own table isn't in the picture.
- The game plays on at its own frame rate while it records, and the video keeps to the rate you gave it.
  It leaves frames out when the game draws faster than that, and shows some twice when it draws slower.
  `--record` is the way to a video that never stutters: it draws every frame the video needs, however long that takes.
- Recording includes the game's sound, as `--record` does.
  The sound device is paused while recording, so you hear nothing through the speakers.
- While it records in a window, the game doesn't wait for the GPU to finish each frame, and ffmpeg encodes on the side.
  It waits only when ffmpeg falls eight frames behind, as when it can't encode the video's frame rate in time.
  The game then plays in slow motion, and the video still shows it at its usual speed.
  A smaller window or a lower frame rate helps.
  Each picture reaches the video a couple of frames after it was drawn, and the last couple before `StopRecording` are left out.
  A recording stopped within its first couple of frames saves no video, and a line on the console says so.
- `StopRecording` waits for the file to be finished.
  Closing the game finishes it too.
- Resizing the window ends the recording.
- `StartRecording(path, height: 720)` scales the video to 720 pixels high and keeps its shape.
  The game still draws at the window's size, so a height above the window's adds no detail.
  The most is 8192 pixels, or less for a wide window: a video can't be wider than 16384.
- With no window there are no pictures, so in a headless test `Screenshot` and `StartRecording` never make a file.

## Changing the window in play

Ask for `GameDisplay` in your constructor to switch between a window and fullscreen while the game runs.
`SetMode(WindowMode.BorderlessFullscreen)` covers the current monitor, and `SetMode(WindowMode.Windowed)` brings the window back.
`SetMode(WindowMode.Fullscreen, size)` covers it too, and switches the monitor to that size, one of the monitor's `Sizes`; leaving it puts the desktop's size back.
Without a size, fullscreen keeps the size it has, so moving it to another monitor keeps its resolution.
On Windows, where the driver has `VK_EXT_full_screen_exclusive`, fullscreen also has the monitor to itself, so frames skip the desktop's compositor; borderless never does, so switching away from it is quick.
Pass a `WindowSize` with windowed mode to pick a new size.
Windowed mode has a title bar and frame, even when the game opened with `Borderless`; `Framed` says whether the window has them.
`Quit()` ends live play after the frame in progress, as closing the window does; don't end the process from the game, which skips the engine's shutdown.
The change applies between ticks.
`Size` and `Monitor` report the window and monitor in the operating system's units, which can differ from pixels on high-DPI screens.

`Monitors` lists the connected monitors, each with its name, where it is on the desktop and the sizes it supports, which a game can offer as window sizes.
`MonitorIndex` says which of them the window is on.
Pass `monitor:` to `SetMode` with an index into the list to show the window or fullscreen there.
Borderless fullscreen always has the monitor's desktop size.
A window that moves to another monitor lands in the middle of it.

The ColorCube example switches to fullscreen with F8, to a 960 by 540 window with F9, and to the next monitor with F10.

## Cooking content

`super-cook` turns a game's content sources into the cooked content it reads: a `content.manifest` and its objects.
The build runs it for you (see [In the build](#in-the-build)), so you only need it as a command for scripts and build servers.

```
dotnet run --project tools/Super.Cook.Tool -- --content examples/Crafting/content --out out/content
```

| Option | What it does |
| --- | --- |
| `--content dir` | A content root. Give it once for each root. At least one is needed |
| `--only glob` | Cooks only the files of the root before it that match, such as `props/**`. See [Cooking part of a root](#cooking-part-of-a-root) |
| `--out dir` | Where the cooked content goes. Needed |
| `--target name` | The platform to cook for, `desktop` by default |
| `--cache dir` | Keeps cooked results in this folder. See [The cache](#the-cache) |
| `--no-cache` | Cooks everything again and keeps nothing |
| `--cache-limit size` | The most the cache keeps, such as `8GB`, `500MB` or `none`. 4 GB by default |
| `--dev-file path` | Also writes `content.dev.json` there, for a game run from source |
| `--watch` | Cooks again whenever a source changes. See [Watch mode](#watch-mode) |
| `--workers n` | How many sources to cook at once. One per processor by default, at most 8 |
| `--timings` | Prints where the time went. See [Where the time goes](#where-the-time-goes) |
| `--verbose` | Prints a line for each source too |

Each problem prints as one line that MSBuild and editors link to the file and line:

```
C:\game\content\items\axe.json(3): error SUPER001: 'o' is an invalid start of a property name.
```

A cooker can also leave a note, which says what it did rather than what's wrong, such as making a second UV set for lighting that a model lacked.
Notes print as `<file>: note: <message>`, only on the cook that did the work.

The last line counts what happened and how long it took, such as `Cooked 2, from cache 56, 0 errors, in 0.4 s.`
The exit code is 0 when it cooked and 1 on any error.
A failed cook leaves the content folder as it was, so the last good content stays.

### The cache

A file that hasn't changed isn't cooked again: its result is kept in a cache and used next time.
The cache is in `~/.super/cache`, or in the folder named by the `SUPER_CACHE` environment variable, and `--cache` picks a folder for one run.
Deleting the cache is always safe, since the next cook makes it again.

When a source does change, its slow steps are kept too, so editing one material graph of a model runs only that graph again.

The cache stays under a limit, 4 GB by default.
After each cook, the files used least recently are deleted until it fits.
What the cook just used is never deleted, so a game bigger than the limit still cooks quickly the second time, and the cook warns that the cache is over its limit.
Set the limit with `SUPER_CACHE_SIZE`, such as `SUPER_CACHE_SIZE=8GB`, or for one run with `--cache-limit`.
`none` or `0` turns the limit off.

`super-cook cache` shows where the cache is and what it holds:

```
super-cook cache
C:\Users\you\.super\cache
1.3 GB in 417 files, limit 4.0 GB.
  objects                         1.0 GB     247 files
  steps/graph-run                 257 MB      23 files
  steps/mask                       24 MB       6 files
  records                          35 KB      38 files
  steps/compressed-texture        9.6 KB     102 files
  other                           8.7 KB       1 file
```

`super-cook cache --trim` trims it to its limit now, or to `--cache-limit` when given.
It keeps every file used in the last two hours, in case a cook is running.
`super-cook cache --clear` deletes it.
Both take `--cache` for a cache somewhere else, and both delete only the cache's own files.

The content folder's objects are hard links to the cache's copies when the two are on the same drive, so a cooked texture takes its space once, not once per game.

### Cooking part of a root

A shared asset folder can hold far more than one game uses.
`--only` after a `--content` picks which of that root's files are cooked:

```
super-cook --content assets --only "fox/**" --only "props/rock_*/**" --out out/content
```

The globs match names from the root, the same way `cook.json` rules do.
Files left out are still there for the cooker, so a model still finds the textures beside it, but the game can't load them.
A glob that matches nothing is a warning, since it's most likely a typo.
Each root has its own globs, and a root with none is cooked whole.

### Where the time goes

`--timings` prints a summary before the last line: the time of each step of the cook, the time each phase took added up over every source, the slowest sources, and why sources weren't taken from the cache:

```
Cook took 3.104 s with 8 workers.
  list sources                     0.004 s
  read settings                    0.021 s
  cook                             3.010 s
  save cache index                 0.012 s
  trim cache                       0.025 s
  write manifest                   0.057 s
Cache 1.3 GB of 4.0 GB.
Time in each phase, added up over every source (more than the wall clock when cooking in parallel):
  write store                      9.870 s
  model cooker, untimed            2.112 s
  ...
Slowest 15 cooked:
    1.204 s    42.7 MB  models/remains/skeleton/skull.glb
  ...
Why sources weren't taken from the cache:
    233  no record
      4  input changed
```

"No record" means the source is new, or its bytes, settings or cooker changed.
"Input changed" means a file it reads besides itself, such as a texture, changed.
For a model with material graphs, most of the time is usually in `run graphs` and `bake masks`.

`--verbose` adds one line for each source, with its phases and why it wasn't taken from the cache.
A cook started by a build or a game has no options of yours, so set `SUPER_COOK_TIMINGS=1` or `SUPER_COOK_VERBOSE=1` in the environment to get the same output there.

### Watch mode

`--watch` cooks once, then watches every root and cooks again a moment after files change.
It prints problems the same way, then a line such as `Cooked. 2 cooked, 56 from cache, in 0.412 s.` or `Not cooked: 1 errors. Took 0.003 s.`
A failed cook keeps the old manifest.
It stops when stdin closes, so the game that started it ends it.

### One asset

```
dotnet run --project tools/Super.Cook.Tool -- file --content assets fox/fox.glb fox.rmodel
```

`super-cook file --content dir name output` writes the cooked bytes of one asset, or one part named `file#part`, to the output file.
A model is written with its textures inside, so the file stands alone.
It fails when nothing cooked has that name, and lists the parts when the name was cooked in parts.

### Publishing a cooked folder

```
super-cook publish bin/Release/net10.0/content publish/content
```

`super-cook publish cooked output` copies the manifest of a cooked folder and the objects it names, as hard links where the drive allows, and says how much it left out.
Anything else in the output folder is deleted, so give it a folder of its own.
`dotnet publish` runs it for you.

```
super-cook publish bin/Release/net10.0/content page/content --served served --page "fox/fox.glb;hero/*.fbx"
```

`--served dir` splits the publish for a browser, which fetches content as the game needs it.
The output folder gets the manifest, every data file, every sound and the assets `--page` names, and the served folder gets every other object, laid out as `objects/ab/abcd…`, or in pack files with `--pack`.
`--page` takes names split by semicolons, and `*` matches anything, so `hero/*` is every asset under `hero`.
A `--page` name that matches no asset fails the publish.
A browser publish runs it for you, with the project's `SuperPageContent` items as `--page`; see [Content that arrives as it's needed](web.md#content-that-arrives-as-its-needed).

```
super-cook publish bin/Release/net10.0/content publish/content --pack 64MB
```

`--pack size` writes the objects into pack files in `packs`, each of at most that size, rather than a file each, and `packs.index` beside the manifest.
Each object is deflated on its own, unless that wouldn't make it smaller, and the command says what the packs came to.
`--pack none` sets no limit, so everything goes in one pack.
With `--served`, the page's objects are packed in the output folder and the others in the served folder, and the one index in the output folder covers both.
`dotnet publish` packs at 64 MB unless the project sets `SuperPackSize` or turns `SuperPackContent` off; see [Shipping](content.md#shipping).

### In the build

`dotnet build` cooks a game's content.
A game that uses the Super package needs nothing in its project file for that.
A game in this repository references the engine's projects instead, and imports `src/Super.Build/Super.targets`:

```xml
<Import Project="..\..\src\Super.Build\Super.targets" />
```

Either way, `SuperContent` items say which folders to cook:

```xml
<ItemGroup>
  <!-- Optional. With none, the "content" folder beside the project is used when it exists. -->
  <SuperContent Include="content" />
  <SuperContent Include="..\..\assets\content" />
  <!-- Only cooks part of a root: globs split by semicolons. -->
  <SuperContent Include="..\..\assets" Only="props/**;textures/**" />
</ItemGroup>
```

`Only` works like [`--only`](#cooking-part-of-a-root) for that root.

`SuperBundle` items cook the [bundles](content.md#bundles) a game mounts while it runs, each on its own, into `bin/<config>/bundles/<Bundle>`:

```xml
<ItemGroup>
  <SuperBundle Include="bundles" Only="meadow/**" Bundle="meadow" />
  <SuperBundle Include="..\..\assets" Only="props/fern_02/**" Bundle="meadow" />
</ItemGroup>
```

Every item with the same `Bundle` is a root of that bundle, and `Only` works as it does for `SuperContent`.
A bundle's manifest names only what the bundle holds, even what the game's own content holds too.
`dotnet publish` copies each one to `bundles/<Bundle>` beside the program, and a browser publish beside the page, with all its objects served.

After the build, the cooked content is in `bin/<config>/content`, with `content.dev.json` beside it.
Cook errors are build errors with file and line.
`SuperTarget` picks the target, `desktop` by default.
`dotnet publish` copies `content` beside the program and leaves `content.dev.json` out, so a shipped game never thinks it's running from source.

A build skips the cook when nothing it reads has changed since the last one.
The cook still runs while the last one had a warning or an error, so they show in every build until they're fixed.
To cook anyway, delete `obj/<config>/<framework>/super-cook.done`.

The Super package brings `super-cook` already built.
A game in this repository builds the tool itself, always in Release, so a fresh clone needs nothing first.

A game run from source keeps `super-cook --watch` running from the tool's `bin` for as long as it runs, so another build that writes a new tool there fails until the game is closed.
When several builds or games run at once, set `<SuperCookFromCopy>true</SuperCookFromCopy>` in the game's project: the tool then runs from a copy in `obj/super-cook`, one for each version of the tool, so nothing holds its `bin`.
A copy unused for a day is deleted, unless a cook is still running from it.

`dotnet publish` with a runtime, such as `-r win-x64`, compiles the game ahead of time (ReadyToRun), so the shipped game starts sooner.
`-r win-arm64` does the same for [Windows on ARM](getting-started.md#on-windows-on-arm), and leaves out the native libraries built for x64 alone.
To turn it off, set `<PublishReadyToRun>false</PublishReadyToRun>` in the game's project.

`dotnet publish -r browser-wasm` publishes the game as a web page instead; see [Playing in a browser](web.md).

`Super.targets` also turns off tiered compilation, so the game's code is compiled once, fully optimized.
With it on, the same `--seed` and `--ticks` can give a slightly different picture from run to run.
To turn it back on, set `<TieredCompilation>true</TieredCompilation>` in the game's project.

## Baking lighting

```
dotnet run --project MyGame -- --bake --bake-quality preview
dotnet run --project MyGame -- --bake-check
```

A game [bakes missing lighting by itself](rendering.md#baking-without-a-build-step) as it runs.
`--bake` is for baking a scene in one go, at one quality, without playing it, and saving the bake with the game's content.

`--bake` plays `--ticks` ticks, then bakes the frame's [baked space](rendering.md#baked-lighting) with [`Renderer.Baking.Bake`](rendering.md#making-a-bake) and saves it in the game's first content root as `lighting/<name>.lightbake`.
It then bakes each baked chunk the frame draws and saves it as `lighting/<name>/<hash>.lightbake`.
Chunks with the same contents share one file.
For each file it prints the path, how long it took, the samples each texel got, the share of texels no ray could light, and any `Mixed` lights that found no shadow mask channel:

```
C:\Code\MyGame\content\lighting\gallery.lightbake: 11.3 MB
  time: 16.3 s
  samples: 1024 a texel
  invalid texels: 5.74%
  Mixed lights without a shadow mask channel: 123, 124, 125, 126
0 validation messages
```

Without `--ticks` it plays two seconds first, so a light that sways or flickers has been seen to [move](rendering.md#moving-lights) and is left out of the bake, as it is in play.
A light that only starts moving later is baked in, so pick `--ticks` where every light that will move already does.

`--bake-quality preview` traces 64 samples a texel for a quick look, and `final`, the default, traces 1,024.
`--bake` exits with 1 when there were validation messages, or when a bake can't be made, such as when the frame has no baked space or chunk, or its static draws don't fit the lightmap.
The message says what to change, and nothing is saved.

`--bake-check` plays the same way, then compares the frame with the bake in the cooked content.
It prints one line for each file and exits with 0 when every bake is fresh, or 1 when any is missing or stale, naming what changed out of `draws`, `lights`, `environment` and `settings`:

```
lighting/gallery.lightbake: stale, its lights changed
```

`--bake` needs the game run from source, where the build says where the content is.
`--bake-check` works in a published game too, so a release can be checked as shipped.
Since `--bake-check` reads the cooked bake, build after `--bake` before checking; `dotnet run` does.
See [Baked lighting](content.md#baked-lighting) for how a bake is cooked.

The capture and bake options never bake in the background or read bakes cached on this machine, so they draw only cooked bakes and give the same picture everywhere.

## Planned

- `--headless` and `--json`, for a run with no GPU that prints a result a script can read:

```
dotnet run --project MyColony -- --headless --seed 42 --ticks 20000 --json
{ "seed": 42, "ticks": 20000, "passed": true }
```

Until then, run headless through [a test](testing.md).
