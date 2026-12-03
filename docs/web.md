# Playing in a browser

A Super game can be published as a web page. The same project and the same `Game.Run` call
build for the desktop and for the browser; you only pick the browser as the runtime when you
publish. The browser target is still being built: a game runs and draws there, but some of
what the desktop draws is missing (see [What doesn't work yet](#what-doesnt-work-yet)).

![Hamlet with its materials and baked light, on the desktop through Vulkan and in Chrome through WebGPU](media/browser-hamlet.webp)

## Publishing

The browser build needs the .NET WebAssembly tools, once per machine:

```
dotnet workload install wasm-tools
```

Then publish with `-r browser-wasm`:

```
dotnet publish MyGame -c Release -r browser-wasm -o publish/web
```

The folder holds everything a web server needs and nothing else: `index.html`, `loader.js`,
`gpu.js`, `audio.js`, `audio-worklet.js` and `style.css`, which are the page, and `_framework`, which holds the runtime, the game's
code and its cooked content. The content is cooked as for the desktop, except that light bakes
are packed with Deflate, which the browser can unpack. It goes into the bundle, so the game reads
`content/` as it always does, from memory.

A Release publish compiles the game ahead of time to WebAssembly, which makes frames faster.
It takes a few minutes; for a quicker build while you work, turn it off:

```
dotnet publish MyGame -c Release -r browser-wasm -p:RunAOTCompilation=false -o publish/web
```

The publish trims away code the game doesn't use. Content and user data are read into classes
by reflection, which the trimmer can't follow, so your game's own assembly is kept whole, and
the engine keeps the types content can hold, such as `TileLevel`, `Curve` and `Spline`. Keep the
classes you store in `UserData` in your game's assembly.

To keep the download small, a browser publish leaves out the culture data that formats numbers and
dates in the player's language, about a megabyte. Numbers and dates format the same everywhere, as
they would on a desktop set to English. A game that formats for the player's language turns it
back on:

```
dotnet publish MyGame -c Release -r browser-wasm -p:InvariantGlobalization=false -o publish/web
```

A browser publish also has no native symbol map, which only names native frames in a crash's
stack. `-p:WasmEmitSymbolMap=true` puts it back.

## Serving the folder

A browser won't run the page from a `file://` address, so serve the folder over HTTP. Any
static file server works. For a quick look:

```
cd publish/web
python -m http.server 8000
```

Then open `http://localhost:8000`. The page shows how much has arrived while it loads, and an
error, if there is one, in place of the game.

The canvas fills the page and follows its size. Desktop `GameDisplay` requests are ignored in a
browser. The player's browser controls the page's size and fullscreen mode. Keys, the mouse, touch, the wheel and the first
gamepad reach the game's [input](input.md). The page keeps the keys the browser needs for
itself: F5, F11, F12, and any key pressed with Ctrl or Cmd held. Ctrl and Cmd on their own still
reach the game. A hidden tab stops getting frames, and
when it comes back the game plays on from where it was rather than catching up on the time it
was away.

## Every example in one page

One command in the repository publishes every example for the browser, writes a gallery page that
plays them, and serves it:

```
dotnet run -c Release --project tools/Super.WebExamples
```

An example is one of the folders in `examples` whose project imports `Super.targets`, which is what
makes its page. ComputeGrid doesn't, so it isn't published.

Each example goes to `publish/examples/<Name>/`, and `publish/examples/index.html` shows a card for
each: a picture taken on the desktop, the name and the line about it from the README's table of
examples. A card opens the game in the page, with buttons to the next and the previous one and a
link that opens it on its own. When it's done, the command serves the folder on this machine, from
port 8000 or the first free one after it, and opens the gallery in the browser until you press
Ctrl+C. To play them again later without publishing again, serve what's there:

```
dotnet run -c Release --project tools/Super.WebExamples -- serve
```

| Option | What it does |
| --- | --- |
| `--only Hamlet,Reef` | Publishes only these. The ones published before stay in the gallery |
| `--aot` | Compiles ahead of time, for faster frames, at several minutes an example |
| `--own-trim` | Trims and publishes each example by itself, as `dotnet publish` does, so each page is as it ships. Slower |
| `--no-pictures` | Skips the pictures, which run each example on the desktop for a moment |
| `--no-serve` | Stops once the gallery is written, without serving it |
| `--check` | Plays each example in a headless Chrome and fails the run if one doesn't render cleanly. See below |
| `serve` | Serves the gallery without publishing |

### Checking every example

`--check` plays each published example, one at a time, in a headless Chrome on this machine's GPU,
before the pictures are taken. Each plays for 8 seconds after its first frame to warm up, as the
browser compiles each pipeline the first time it is drawn with and the light probes are still
filling in, and is then measured for 8 more. An example fails when the page logs an error or a
WebGPU error, fails to start, plays fewer than 16 frames in those 8 seconds, or leaves its canvas
one color. The run prints a table of each one's frames, median fps, 95th-percentile frame time,
median .NET time a frame and time to its first frame, and writes `check.json` and a picture of
each canvas to `publish/examples/check`. Frame times don't fail the check yet.

```
dotnet run -c Release --project tools/Super.WebExamples -- --check --no-serve --no-pictures
```

It finds Chrome where it installs itself, or where `SUPER_CHROME` says. The page itself does
the measuring when it's opened with `?check=/path&warmup=8&seconds=8`, and posts its report to
`/path` on the gallery's server.

The engine's notices, such as a light kept out of the bake while it moves, go to the console as
warnings, not errors. The check lists them without failing.

One MSBuild run publishes the examples side by side, so the engine builds once for all of them. It
builds in `publish/browser-build`, apart from each project's `bin` and `obj`, so a desktop build
doesn't make it build the engine again. The first run fills that folder and takes about seven
minutes for every example. After that, a run with nothing changed takes about 16 seconds, and a
run after a change to the engine or to one example's code about half a minute. A change to
the cook's own code takes longer once, as what it affects is cooked again: a change to the model cooker
writes the models again from the graph runs, masks and unwraps the cache keeps, and only a
change to the code that makes those makes them again. Each page is linked into the gallery rather than copied, and a
file that didn't change is left alone.

The examples are trimmed together, in one run of the trimmer, which keeps the code that any of
them uses. Trimming each one by itself spends most of its time on the framework and the engine they
all share, about 90 seconds of an engine change against 11 for one run. Each page comes out about 6%
bigger than it would ship, since it keeps code only the other examples use. `--own-trim` trims each
by itself, to see a page at the size it ships. The shared trim lives in
`tools/Super.WebExamples/SharedTrim.targets`, and it needs every example to trim with the same
settings; the build stops and names the example that differs.

Examples that use the same assemblies also share one runtime. The trim gives them the same
framework and engine, byte for byte, so only the first of them is published the long way, and each
of the others gets a page made from that one's files with its own swapped in: its trimmed assembly,
its cooked content and web shaders, and the `dotnet.boot.js` that lists them. Publishing each in
full took about 20 seconds of every run. All the examples without physics share one runtime, and
the ones with physics another, since they add the physics library. A page made this way holds the
game's assembly as a plain `.dll` where a full publish wraps it as `.wasm`; the runtime loads either,
but a host that refuses to serve `.dll` files would need the full publish. `--own-trim` and `--aot`
publish every example in full. When the example that would be published in full doesn't build, the
others of its runtime say so and aren't published either.

A browser publish runs each game's project a second time, nested, with properties of its own.
`src/Super.Build/Super.targets` keeps those properties from the projects the game references, so
the engine libraries it already built count as the same build. Without that, every library was
built and asked again under the new properties, about 40 seconds of an engine change.

A card's picture is taken again only when the example's published page changed since it was taken,
a few at a time. That is every picture after a change to the engine, which takes a minute or more,
so the gallery is served first and the pictures are taken while you play. A card keeps its old
picture until the new one is done, and a reload shows the new ones. The pictures run the built
game itself with `--no-validate`, since validation about doubles how long a shot takes. Delete
`publish/examples/pictures` to take them all again.

An example that doesn't publish is left out of the gallery. The command prints its errors, and what
dotnet said about it is in `publish/examples/logs/<Name>.log`. The whole run's output is in
`publish.log` beside it, and the desktop build for the pictures in `desktop.log`. Cannonball and
Skylark use physics, so they need Jolt built for WebAssembly first, with
`third_party/joltc/build.ps1`.

## Putting it online

The published folder is a static site: copy it to any host that serves files, such as itch.io,
GitHub Pages, Netlify or a bucket behind a CDN. Nothing runs on the server.

A host should send `.wasm` files as `application/wasm`, which most do, and compress what it sends.
The folder isn't compressed, so the host's gzip or Brotli is what makes the download small: Tiles'
12 MB folder is about 4.4 MB gzipped. A host that can't compress sends the full size.

To put a game on itch.io:

1. Publish it, then zip what's inside the folder, so `index.html` is at the top of the zip and not
   in a folder of its own.
2. Make a new project, set Kind of project to HTML, and upload the zip.
3. Tick "This file will be played in the browser".
4. Under Embed options, give the viewport the size you want the game to show at, such as 960 by
   540. The page's own button makes it full screen, so itch.io's full screen button is optional.
   Leave "Mobile friendly" off, as phones can't play it yet, and "SharedArrayBuffer support" off,
   as the game doesn't use it.

itch.io limits how many files and how many megabytes an HTML upload can have; a Super publish is a
few hundred files, well inside them.

On a page like itch.io's, the game runs in a frame inside the site's page, and a frame gets no
keys until the player clicks into it. So when the page is in a frame and doesn't have the focus,
it shows "Click to play" over the game, which plays on behind it. The click that lifts the cover
gives the game the keys and lets the browser play its sound, and doesn't reach the game itself.
A page opened on its own takes the keys at once and shows no cover.

![Tiles in a frame, dimmed under "Click to play", and the same frame after the click](media/web-click-to-play.webp)

Every game on itch.io is served from the same address, so they share one `localStorage`. Super
keeps each game's [user data](#user-data) under its own `Id`, so games don't read each other's.

## Sound

The game's sound plays in the browser as it does on the desktop, through the same mixer, so a
game needs nothing extra for it. Browsers won't play sound until the player has clicked, tapped
or pressed a key on the page, so the game is silent until then. Sounds started before that keep
time with the game all the same: an ambience that began while the page was silent is part way
through when the sound comes on, as it would be on the desktop.

The browser has no thread to spare for sound, so the game mixes at the end of each frame, enough
to keep about a tenth of a second ready, and an AudioWorklet plays it. When frames come slower,
it keeps more ready, up to three tenths of a second, so sound on a slow machine plays a little
late instead of breaking up. A single frame that takes longer than that, such as one that loads
a large model, can leave a short gap. A hidden tab
gets no frames, so its sound stops until the tab comes back.

`window.superAudio` on the page holds the sound's state (`running` once it plays), the frames
played and sent at 48 kHz, how many times it broke up (`underruns`) and the loudest sample.

## Physics

[Physics](physics.md) runs in the browser as on the desktop, through the same Jolt, so a game
needs nothing extra for it. Jolt is a native library, and the publish links it into the page's
WebAssembly. That takes longer than a publish without it, so a game that doesn't reference
`Super.Physics` skips it. A tick of a box falling on the ground takes about 0.16 ms in Chrome,
and Jolt adds about half a megabyte to what a player downloads.

![Cannonball 200 ticks in, the stuntman flying through the same crates on the desktop and in Chrome](media/browser-cannonball.webp)

The Super package carries Jolt built for the browser. To publish a game with physics from this
repository, build it once with the wasm-tools workload installed:

```
pwsh third_party/joltc/build.ps1
```

It takes a few minutes and puts the libraries in `third_party/joltc/lib`.

## User data

[User data](user-data.md) lasts in the browser as it does on the desktop, so a best time saved
today is there when the player comes back tomorrow. The game's folder is in the page's memory,
and each file in it is copied into the page's `localStorage` as it's written. When the page loads
again, the files are put back in the folder before the game starts. A game needs nothing extra
for it.

![Skylark's title showing a best time, read from the user data folder on the desktop and from localStorage in Chrome](media/browser-skylark-best.webp)

The keys start with `super/` and the game's `Id`, such as `super/skylark/Records.json`, because
sites such as itch.io serve many games from one address and every game there shares one
`localStorage`. A browser keeps about 5 MB for each address, which is plenty for settings and
records but not for large saves. A browser that refuses storage, such as one in a private window
with storage turned off, says so once in the console, and the game plays with user data that
lasts only until the tab closes.

A file the game can't read is set aside as `.broken` in the storage too, as it is in a desktop's
folder. To look at what a game has kept, open the browser's developer tools and find Local
storage under Application.

`?user-data=/somewhere` gives the game a folder that is only in memory, for a run that mustn't
touch the player's own.

## The mouse, full screen and gamepads

When a game sets `input.Mouse.Locked`, the page locks the pointer to the canvas the next time
the player clicks or presses a key, as browsers only lock it then. While it's locked, the mouse
moves the game's `Mouse.Delta` without stopping at the edge of the page, and Esc lets it go; the
next click locks it again while the game still asks. `HideCursor` hides the arrow over the
canvas. Mouse movement is raw, without the system's acceleration, where the browser allows it.

A button in the top right corner makes the page fill the screen. It shows for a couple of
seconds when the mouse moves, and hides while the pointer is locked and once the page is full
screen. Esc leaves full screen.

The first gamepad the browser sees reaches the game as on the desktop, once a button on it has
been pressed, which is when browsers first show a gamepad to a page. Touches reach the game's
`input.Touches`, and a tap presses UI as a click does.

## Browsers that can play it

The game draws with WebGPU, so it needs a browser that has it: a recent Chrome, Edge or
Safari. Before the game starts, the page asks for a high-performance GPU and these
WebGPU features: `float32-filterable`, `rg11b10ufloat-renderable`, `texture-compression-bc`,
`texture-formats-tier1` and `texture-formats-tier2`. A browser with no WebGPU, or a GPU without
one of the features, shows a sentence saying which, in place of the game. The page asks for every
limit the GPU has, as the lighting pass reads more textures at once than WebGPU's defaults allow.
The GPU errors the browser reports go to the console, and the first 20 are kept in
`window.superGpuErrors`.

The texture formats are block compressed, as on the desktop, which desktop GPUs have and most
phones don't. A phone's browser can't play the game yet.

A renderer draws into the page's canvas with `RendererSurface.Canvas()`, once the page has asked
for the device as Super's `loader.js` does. `Game.Run` makes that renderer for you and draws the
game's views into it each frame, as a window does on the desktop.

The browser has one thread, so content is read and prepared on it, between frames, within the
same upload budget as on the desktop. A frame that starts a large model or texture can take
longer than one that doesn't.

## Arguments in the query string

The page turns its query string into the game's [command line](command-line.md), so
`index.html?seed=3&log-input` starts the game as `--seed 3 --log-input` would. A name with a
value becomes `--name value`, and a name alone becomes `--name`.

`--log-input` is worth knowing here: it writes each key, mouse button and focus change the game
gets to the browser's console, such as `input: key down A`.

The page keeps a few names for itself, which never reach the game:

| Name | What it does |
| --- | --- |
| `frames=timer` | Plays frames on a 16 ms timer instead of the browser's animation frames, for a test browser that doesn't animate. A hidden tab still pauses. |
| `size=640x360` | Holds the canvas at that many pixels instead of filling the page, as `--size` does a window. |
| `shot=/path` | Plays the game for `ticks` ticks at once, renders until the picture settles as `--screenshot` does, then posts the canvas as a PNG to `/path` on the page's server. If the game fails, or WebGPU refused any call, it posts the reason as text instead. |
| `ticks=60` | How many ticks a `shot` plays first. Without `shot`, `ticks` goes to the game, which leaves it out as it does every desktop-only option. |
| `listen=/path` | Plays the game for `seconds` seconds, then posts `window.superAudio` as it was halfway through and at the end, with `window.superStats`' frames, frame time and first frame, to `/path` as JSON. If the game fails, it posts the reason as text instead. |
| `seconds=8` | How long a `listen` plays. |

`index.html?seed=7&size=640x360&ticks=60&shot=/shot` takes the same shot as
`--screenshot shot.png --seed 7 --size 640x360 --ticks 60` on the desktop.
`BrowserShotTests` uses it to check that Shapes, Hamlet and Courtyard, with their materials,
textures, surface shaders, decals and baked light, look the same in Chrome as on the desktop.

![Courtyard with its baked light, on the desktop through Vulkan and in Chrome through WebGPU](media/browser-courtyard.webp)

It also checks that Cannonball's stuntman, 200 ticks in, flies through the same crates in the
browser as on the desktop, which only matches when Jolt runs there.

For user data, it gives the page's storage a best time before Skylark loads and checks that
its title shows it, and gives it a broken file and checks that it's set aside as `.broken`.

`BrowserShotTests` also plays Forest with `listen` in a Chrome told to allow sound without a
click, and checks that its ambience plays and doesn't break up once the game has loaded.

It also checks that Shapes draws in the browser, and that in a frame it shows "Click to play"
until it's clicked.

CI runs one of its tests on every pull request, on a Windows runner with no GPU: Shapes publishes,
and its page starts and says which WebGPU features it lacks. Chrome's only WebGPU there is
SwiftShader, in software, which has none of the storage formats in `texture-formats-tier1` and
`texture-formats-tier2` that the renderer writes, so no game can draw a frame on it. Run it with
`--filter "Web=Smoke"`.

The loading bar only moves forward: it counts the files the runtime fetches, and as the runtime
finds more files to fetch the total grows, so a bar drawn from the count alone would jump back.
Once everything has arrived it says "Starting" and waits for the browser to show that before it
runs the game, because the game's `Load` runs in one go and the page can't redraw until it ends.
Whatever `Load` does is a freeze of that length, so heavy work there shows: in the browser a
generated mesh's lightmap unwrap or a terrain of many chunks takes several times longer than on
the desktop.

`window.superStats` on the page holds the number of times the page has called the game for a
frame, the average time each call takes, in milliseconds, and `firstFrameMs`, how long after the
page began loading the first frame was done.

An option only the desktop can run, such as `--screenshot` or `--record`, prints a sentence to
the console saying so, and the game plays anyway. The options that go with them, such as
`--ticks` and `--seconds`, are left out too.

## How fast it is

Measured with the Tiles example on one machine, served from the same machine:

| | Desktop | Browser, no AOT | Browser, AOT |
| --- | --- | --- | --- |
| The game's update and draw, per frame | 0.04 ms | 0.45 ms | 0.31 ms |
| Size of the folder | | 12 MB | 28 MB |
| Size of the folder, gzipped | | 4.4 MB | 8.7 MB |
| Until the first frame | | 3.7 s | 2.1 s |

The first frame is timed in a headless Chrome from a fresh profile, so nothing was cached, with
the files served from the same machine; over a real connection the download adds to it. An AOT
build is larger to download but starts sooner, as the browser compiles its WebAssembly while it
arrives instead of the runtime interpreting the game's code as it starts.

The content arrives with the runtime: Tiles' three files, about 10 KB, took 0.1 s. A light bake
is cooked with Deflate for the browser instead of Brotli, which .NET there can't unpack, so
it's a little larger: Courtyard's is 3.4 MB in the browser and 3.2 MB on the desktop. An AOT build
takes about three minutes. A real server compresses the files, so players download less than
the folder's size.

The page plays no frame while the GPU still has two frames to draw, and the game's clock catches up
on the next one. Without that, a GPU slower than the display builds a queue of frames that only
grows, and as the browser draws every tab through the same GPU, the whole browser froze while
Tiles ran. With the light probes folded in one dispatch instead of one per probe, Tiles' GPU work
fell from about 18 ms to about 2.5 ms a frame, and a frame shows about 17 ms after it is sent
instead of 130 ms. What is left is the renderer's own C# under the WebAssembly interpreter, about
16 ms a frame without AOT, which an AOT build should shorten.

Reef has an eighth of its fish in the browser, 780 instead of 6,240, as each fish's steering
and draw cost many times what they do on the desktop under the interpreter. With all of them
it played at 1 to 2 fps in the gallery, which isn't built with AOT; with an eighth it plays at
about 15. An AOT build played it with all of them at about 45 fps in a headless Chrome on an idle
machine, at the default graphics quality. Most of a frame there is
the light probes: a frame draws 32 of them, six faces each, and on WebGPU, which has no
multiview, all those faces are drawn into one atlas in a single pass rather than one pass a face.
Each probe draws far-off models at their simplest version, since a face is only 16 pixels across.
A lower `ProbeQuality` draws fewer a frame and plays faster. A game or another tab using the GPU
or the CPU slows it down a lot, as the browser draws every tab with the same GPU.

## What doesn't work yet

Game-defined compute dispatches are available on Vulkan. The browser skips them.

These are planned for the browser and come in later stages:

- Ray tracing. WebGPU can't trace rays, so the browser draws as `--no-trace` does on the
  desktop: shadows come from shadow maps and the light probes see only what they capture.
- Baking light. A bake runs on the desktop. The browser draws a space's bake, its lightmaps and
  its light probes, but not [chunk bakes](rendering.md#baked-lighting): a baked chunk is drawn
  as if it had no bake, with its lights live.
- FSR. The browser smooths edges with TAA.
- A [toon](rendering.md#toon-shading-and-outlines) `Ramp`. In the browser a toon surface with a
  ramp is fully lit wherever light reaches it, without the ramp's colours. `Steps` band as on the
  desktop.
- Clamped material textures. The browser repeats every material texture, so a clamped one can
  bleed at its edges.

## What never will

Some parts of Super need the desktop and won't come to the browser:

- [Changing code while the game runs](hot-reload.md).
- [Cooking content](command-line.md#cooking-content). Content is cooked when you publish.
- `--profile`, `--record`, `--screenshot` and `--bake`.
- Starting other programs.
