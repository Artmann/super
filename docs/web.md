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

The folder holds everything a web server needs and nothing else: `index.html`, `loader.js`
and `style.css`, which are the page, and `_framework`, which holds the runtime, the game's
code and its cooked content. The content is cooked as for the desktop, except that light bakes
are packed with Deflate, which the browser can unpack. It goes into the bundle, so the game reads
`content/` as it always does, from memory.

A Release publish compiles the game ahead of time to WebAssembly, which makes frames faster.
It takes a few minutes; for a quicker build while you work, turn it off:

```
dotnet publish MyGame -c Release -r browser-wasm -p:RunAOTCompilation=false -o publish/web
```

The publish trims away code the game doesn't use. Content is read into records by
reflection, which the trimmer can't follow, so your game's own assembly is kept whole, and the
engine keeps the types content can hold, such as `TileLevel`, `Curve` and `Spline`.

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

`index.html?seed=7&size=640x360&ticks=60&shot=/shot` takes the same shot as
`--screenshot shot.png --seed 7 --size 640x360 --ticks 60` on the desktop.
`BrowserShotTests` uses it to check that Shapes, Hamlet and Courtyard, with their materials,
textures, surface shaders, decals and baked light, look the same in Chrome as on the desktop.

![Courtyard with its baked light, on the desktop through Vulkan and in Chrome through WebGPU](media/browser-courtyard.webp)

`window.superStats` on the page holds the number of times the page has called the game for a
frame and the average time each call takes, in milliseconds.

An option only the desktop can run, such as `--screenshot` or `--record`, prints a sentence to
the console saying so, and the game plays anyway. The options that go with them, such as
`--ticks` and `--seconds`, are left out too.

## How fast it is

Measured with the Tiles example on one machine, served from the same machine:

| | Desktop | Browser, no AOT | Browser, AOT |
| --- | --- | --- | --- |
| The game's update and draw, per frame | 0.04 ms | 0.45 ms | 0.31 ms |
| Size of the folder | | 13 MB | 24 MB |
| Until the first frame | | 6 s | 8.5 s |

The content arrives with the runtime: Tiles' three files, about 10 KB, took 0.1 s. A light bake
is cooked with Deflate for the browser instead of Brotli, which .NET there can't unpack, so
it's a little larger: Courtyard's is 3.4 MB in the browser and 3.2 MB on the desktop. An AOT build
takes about three minutes. A real server compresses the files, so players download less than
the folder's size.

## What doesn't work yet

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
- Sound.
- Physics.
- Saves and [user data](user-data.md) that last after the tab closes.

## What never will

Some parts of Super need the desktop and won't come to the browser:

- [Changing code while the game runs](hot-reload.md).
- [Cooking content](command-line.md#cooking-content). Content is cooked when you publish.
- `--profile`, `--record`, `--screenshot` and `--bake`.
- Starting other programs.
