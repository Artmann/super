# Playing in a browser

A Super game can be published as a web page.
The same project and the same `Game.Run` call build for the desktop and for the browser, and you only pick the browser when you publish.
The browser target is still being built: a game runs and draws there, but some of what the desktop draws is missing (see [What doesn't work yet](#what-doesnt-work-yet)).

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

The folder holds everything a web server needs and nothing else.
`index.html`, `loader.js`, `gpu.js`, `audio.js`, `audio-worklet.js` and `style.css` are the page, and `_framework` holds the runtime, the game's code and the part of its cooked content the page starts with.
The rest of the content is in a few pack files in `content/packs`, and the game fetches it as it needs it; see [Content that arrives as it's needed](#content-that-arrives-as-its-needed).
Only the manifest and the objects it names are published, not the older objects a cook keeps for a game still running.

A Release publish compiles the game ahead of time (AOT) to WebAssembly, which makes frames faster but takes a few minutes.
For a quicker build while you work, turn it off:

```
dotnet publish MyGame -c Release -r browser-wasm -p:RunAOTCompilation=false -o publish/web
```

An AOT build is larger to download, but starts sooner.

The publish trims away code the game doesn't use.
Content and user data are read into classes by reflection, which the trimmer can't follow, so your game's own assembly is kept whole.
Keep the classes you store in `UserData` in your game's assembly, and the components your [scene files](ecs.md#scenes-in-files) use.

To keep the download small, a browser publish leaves out the culture data that formats numbers and dates in the player's language.
Numbers and dates format the same everywhere, as they would on a desktop set to English.
A game that formats for the player's language turns it back on:

```
dotnet publish MyGame -c Release -r browser-wasm -p:InvariantGlobalization=false -o publish/web
```

A browser publish also leaves out the native symbol map, which only names native frames in a crash's stack.
`-p:WasmEmitSymbolMap=true` puts it back.

### Your own shaders

A browser draws with WebGPU, which takes WGSL, so a browser publish turns the shaders in your game's `Shaders` folder into WGSL too.
That needs naga as well as the Vulkan SDK, once per machine:

```
cargo install naga-cli
```

The build finds naga in `~/.cargo/bin`, or where `-p:Naga=` says.
A shader naga can't convert fails the browser publish with naga's message.
[Vertex parts](rendering.md#moving-vertices) aren't converted, so the browser draws those meshes unmoved.
A desktop build never converts your shaders, so it doesn't need naga and isn't stopped by one that can't convert.
The engine's own shaders come already converted, in the Super package.

## Serving the folder

A browser won't run the page from a `file://` address, so serve the folder over HTTP.
Any static file server works.
For a quick look:

```
cd publish/web
python -m http.server 8000
```

Then open `http://localhost:8000`.
The page shows how much has arrived while it loads, and an error, if there is one, in place of the game.

The canvas fills the page and follows its size.
The player's browser controls the page's size and full screen, so `GameDisplay` requests are ignored.
[`Screen.DrawOnDemand`](rendering.md#drawing-on-demand) is ignored too: the page draws every frame it gets.

Keys, the mouse, touch, the wheel and the first gamepad reach the game's [input](input.md).
The page keeps the keys the browser needs for itself: F5, F11, F12, and any key pressed with Ctrl or Cmd held.
Ctrl and Cmd on their own still reach the game.

A hidden tab stops getting frames.
When it comes back, the game plays on from where it was rather than catching up on the time it was away.

## Content that arrives as it's needed

The page starts with only part of the game's content: the manifest, every JSON file, every sound, and what the project lists as page content.
Models, textures and the rest stay on the server in [pack files](content.md#shipping) in `content/packs`, and the game fetches each object out of its pack the first time it loads something that uses it.
It asks the server for just that object's bytes, with a `Range` request, and they arrive compressed.
A server that doesn't answer `Range` requests sends the whole pack instead, and the page keeps it for the objects it asks for next.
So a game with a lot of content starts about as soon as a small one, and a player only downloads what they reach.

Every object that arrives is kept in the browser's Cache Storage, so a reload, or the next visit, reads it from the disk instead of the network.
Before anything reads an object, its bytes are checked against the hash the manifest names, and bytes that don't match are refused.
The browser keeps the cache only for a secure page, which `localhost` and any `https://` address are.
Served from another machine over plain `http://`, the game fetches every object each time.

A model that hasn't arrived isn't drawn, so a game with no loading screen shows its world as the objects come in.
A texture, sky or colour table the frame needs that hasn't arrived holds the frame back, and the page keeps showing the last one until it comes.
Wait for content as a loading screen does, with `content.IsLoaded`, or with `await content.Ready()`; see [Loading screens](states.md#loading-screens).

Content that a game reads the moment it names it, rather than over the next frames, can't be fetched then, as a browser can't wait.
JSON and sounds are always in the page for that reason.
A model whose rig the game reads in `Load`, with `content.Rig`, must be listed as page content:

```xml
<ItemGroup>
  <SuperPageContent Include="fox/fox.glb" />
  <SuperPageContent Include="heroes/*.fbx" />
</ItemGroup>
```

A name is the asset's name, the path under the content folder, and `*` matches anything.
A name that matches no asset fails the publish.
Reading one that isn't in the page before it arrives throws, saying to list it or to fetch it first:

```csharp
await content.Fetch("heroes/knight.fbx");
var rig = content.Rig("heroes/knight.fbx");
```

To read [a model's shape](content.md#a-models-shape), name the model and wait until it has loaded:

```csharp
content.Model("props/statue.glb");
await content.Ready();
GeneratedMesh statue = content.Models.Read("props/statue.glb", new Surface { Color = gold });
```

`content.Fetch` and `SuperPageContent` aren't enough here.
They bring the model's own file, but its geometry can be an object of its own, which comes when the model loads.
Reading the shape before both have arrived throws a `ContentException`.

When an object can't arrive, such as when the network is down, what needs it fails, and the game keeps running.
`content.Failed` lists what failed, one line each, `content.IsLoaded` stays false and `content.Ready()` fails with the same lines.
`content.Retry()` tries them again:

```csharp
if (content.Failed.Count > 0 && input.Pressed(Key.R))
{
    content.Retry();
}
```

A game can fetch from somewhere else, such as a CDN, by adding its own sources.
Sources are tried in order, and a game that adds any uses only its own, so add the browser's cache first to keep it:

```csharp
services.AddContentSource(new BrowserCacheSource());
services.AddContentSource(new HttpSource("https://cdn.example.com/my-game/content/"));
```

`HttpSource` takes an address relative to the page in a browser, and an absolute one elsewhere.
`FolderSource` reads a folder laid out as `objects/ab/abcd…` or holding pack files, and with `keeps: true` keeps what arrives from the others.
A class of your own can be a source by implementing `IContentSource`.

A [bundle](content.md#bundles) the game cooks with `SuperBundle` items is published beside the page, in `bundles/<name>`, and `content.Mount("bundles/<name>")` fetches it from there.
None of a bundle's objects are in the page, so its JSON and sounds arrive when it's mounted, and the rest as the game loads it.

On the desktop the content is beside the program and nothing is fetched.
A desktop game with sources of its own waits for an object as it reads it, so it reads as it does from the folder.

The hash proves an object is the one its manifest names, not that the manifest itself can be trusted.
Serve the page and its manifest from a place you trust.
The readers of models, textures and the other cooked files aren't hardened against crafted bytes.

## Every example in one page

One command in the repository publishes every example for the browser, writes a gallery page that plays them, and serves it:

```
dotnet run -c Release --project tools/Super.WebExamples
```

An example is a folder in `examples` whose project imports `Super.targets`.
Each one goes to `publish/examples/<Name>/`, and `publish/examples/index.html` shows a card for each, with a picture taken on the desktop and the line about it from the README.
A card opens the game in the page, with buttons to the next and previous one.
The command then serves the folder from port 8000, or the first free one after it, and opens the gallery until you press Ctrl+C.
It sends each example's `content/packs` and `content/objects` as immutable and everything else as `no-cache`, as [a host should](#putting-it-online).

To play them again later without publishing again, serve what's there:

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

The first run takes several minutes, and a run with nothing changed takes seconds.
The examples are trimmed together, so each page is a little bigger than it would ship; `--own-trim` shows a page at its real size.

An example that doesn't publish is left out of the gallery.
The command prints its errors, and what dotnet said about it is in `publish/examples/logs/<Name>.log`.

Banners, Cannonball and Skylark use physics, so they need Jolt built for WebAssembly first; see [Physics](#physics).

The pictures are taken again only for examples whose page changed, while you already play.
Delete `publish/examples/pictures` to take them all again.

### Checking every example

`--check` plays each published example, one at a time, in a headless Chrome on this machine's GPU:

```
dotnet run -c Release --project tools/Super.WebExamples -- --check --no-serve --no-pictures
```

Each example warms up for 8 seconds and is then measured for 8 more.
It fails when the page logs an error or a WebGPU error, fails to start, plays fewer than 16 frames, or leaves its canvas one colour.
The engine's warnings are listed without failing.
The run prints a table of each one's frame rate and frame times, and writes `check.json` and a picture of each canvas to `publish/examples/check`.

It finds Chrome where it installs itself, or where `SUPER_CHROME` says.

### Playing them on the website

The website in `website/` plays the same builds on each example's page.
It loads `<Name>/index.html` from `NEXT_PUBLIC_GAMES_URL`, which is `/games` unless you set it.
Copy `publish/examples` to `website/public/games` to play them on a local build of the site.
The live site gets them from the Games workflow, which publishes them on each push to main and uploads them to a Cloudflare R2 bucket.
See `website/README.md` for how to run and deploy the site.

## Putting it online

The published folder is a static site.
Copy it to any host that serves files, such as itch.io, GitHub Pages, Netlify or a bucket behind a CDN, since nothing runs on the server.

A host should send `.wasm` files as `application/wasm`, which most do, and compress what it sends.
The content in `content/packs` is already compressed, so it's small on any host.
The rest of the folder isn't, so the host's gzip or Brotli is what makes the runtime and the game's code small, often to about a third.

A file in `content/packs` is named by the hash of its bytes, so it never changes, and a host can send it with `Cache-Control: public, max-age=31536000, immutable`.
The same goes for `content/objects`, which a project with `SuperPackContent` off has instead.
The rest of the page changes with each publish, so send it with `Cache-Control: no-cache`, which lets the browser keep it but check it first.

To put a game on itch.io:

1. Publish it, then zip what's inside the folder, so `index.html` is at the top of the zip and not in a folder of its own.
2. Make a new project, set Kind of project to HTML, and upload the zip.
3. Tick "This file will be played in the browser".
4. Under Embed options, give the viewport the size you want the game to show at, such as 960 by 540. The page has its own full screen button. Leave "Mobile friendly" off, as no phone has been tried yet, and "SharedArrayBuffer support" off, as the game doesn't use it.

itch.io takes an HTML game of at most 1,000 files and 500 MB once unzipped, with no file over 200 MB.
Pack files are what keep a game under the file limit: a published game has a handful of them, 64 MB each at most, where it would have one file for every object.
If a game is still too big, baked masks and large textures are usually most of it: see [`maskSize`](rendering.md#wear-and-dirt) and the [texture settings](content.md#rules-and-sidecars).

On a page like itch.io's, the game runs in a frame inside the site's page, and a frame gets no keys until the player clicks into it.
So when the page is in a frame and doesn't have the focus, it shows "Click to play" over the game, which plays on behind it.
That click gives the game the keys and lets the browser play sound, and doesn't reach the game itself.
A page opened on its own takes the keys at once and shows no cover.

![Tiles in a frame, dimmed under "Click to play", and the same frame after the click](media/web-click-to-play.webp)

Every game on itch.io is served from the same address, so they share one `localStorage`.
Super keeps each game's [user data](#user-data) under its own `Id`, so games don't read each other's.

## Sound

The game's sound plays in the browser through the same mixer as on the desktop, so a game needs nothing extra for it.
Browsers won't play sound until the player has clicked, tapped or pressed a key on the page, so the game is silent until then.
It plays in stereo, or for [headphones](audio.md#headphones-and-other-choices) when the player chose them.
Sounds started before that still keep time with the game, so an ambience that began while the page was silent is part way through when the sound comes on.

The game mixes sound at the end of each frame and keeps a little ready.
On a slow machine sound plays a little late instead of breaking up, but one very long frame, such as one that loads a large model, can leave a short gap.
A hidden tab gets no frames, so its sound stops until the tab comes back.

`window.superAudio` on the page holds the sound's state (`running` once it plays), and how many times it broke up (`underruns`).

## Physics

[Physics](physics.md) runs in the browser through the same Jolt as on the desktop, so a game needs nothing extra for it.
Jolt is linked into the page's WebAssembly, which makes the publish slower, so a game that doesn't reference `Super.Physics` skips it.
It adds about half a megabyte to the download.

![Cannonball 200 ticks in, the stuntman flying through the same crates on the desktop and in Chrome](media/browser-cannonball.webp)

The Super package carries Jolt built for the browser.
To publish a game with physics from this repository, build it once with the wasm-tools workload installed:

```
pwsh third_party/joltc/build.ps1
```

It takes a few minutes and puts the libraries in `third_party/joltc/lib`.

[Cloth](physics.md#cloth) and [characters](physics.md#characters) work in the browser too, as Banners shows.
Cloth is heavy per-frame work: Banners plays at about 38 frames a second built with `--aot`, and about 5 without it.

## User data

[User data](user-data.md) lasts in the browser as it does on the desktop, so a best time saved today is there when the player comes back tomorrow.
Each file is copied into the page's `localStorage` as it's written, and put back before the game starts when the page loads again.
A game needs nothing extra for it.

![Skylark's title showing a best time, read from the user data folder on the desktop and from localStorage in Chrome](media/browser-skylark-best.webp)

The keys start with `super/` and the game's `Id`, such as `super/skylark/Records.json`, because sites such as itch.io serve many games from one address.
A browser keeps about 5 MB for each address, which is plenty for settings and records but not for large saves.
A browser that refuses storage, such as one in a private window, says so once in the console, and the game's user data lasts only until the tab closes.

A file the game can't read is set aside as `.broken`, as on the desktop.
To look at what a game has kept, open the browser's developer tools and find Local storage under Application.

`?user-data=/somewhere` gives the game a folder that is only in memory, for a run that mustn't touch the player's own.

## The mouse, full screen and gamepads

When a game sets `input.Mouse.Locked`, the page locks the pointer to the canvas the next time the player clicks or presses a key, as browsers only allow it then.
While it's locked, the mouse moves the game's `Mouse.Delta` without stopping at the edge of the page.
Esc lets it go, and the next click locks it again while the game still asks.
`HideCursor` hides the arrow over the canvas.

A button in the top right corner makes the page fill the screen.
It shows for a couple of seconds when the mouse moves, and hides while the pointer is locked and once the page is full screen.
Esc leaves full screen.

The first gamepad reaches the game once a button on it has been pressed, because that's when browsers first show a gamepad to a page.
Touches reach the game's `input.Touches`, and a tap presses UI as a click does.

## Browsers that can play it

The game draws with WebGPU, so it needs a browser that has it, such as a recent Chrome, Edge or Safari.
Beyond the WebGPU every browser has, the game needs one thing: a shader that reads 32 textures, where WebGPU promises only 16, because the lighting pass reads every image of the frame at once.
Desktop GPUs give 48 or more, and so do most phones, but Chrome's software WebGPU, SwiftShader, gives 16.
A browser with no WebGPU, a GPU the browser doesn't offer it on, or a GPU without that limit shows a sentence saying which, in place of the game.
Chrome on Android offers it on Qualcomm and ARM GPUs, but not on the Samsung Xclipse GPU of Exynos phones, such as many Galaxy S24s.

The page also asks for features the game uses when the GPU has them and does without otherwise:

| Feature | Without it |
| --- | --- |
| `texture-compression-bc` | The page unpacks the block-compressed textures itself, which takes longer to load, and leaves out the levels of a texture larger than 1024 pixels. See [phones](#phones) |
| `rg11b10ufloat-renderable` | The ambient occlusion's bounce light is drawn into a format twice the size, which looks the same and takes a little more memory |

The renderer needs neither `texture-formats-tier1` nor `texture-formats-tier2`, which older browsers and some GPUs lack.
The GPU errors the browser reports go to the console, and the first 20 are kept in `window.superGpuErrors`.

`Game.Run` draws into the page's canvas for you.
If you make a renderer yourself, `RendererSurface.Canvas()` draws into the canvas, once the page has asked for the GPU as Super's `loader.js` does.

The browser has one thread, so content is loaded on it between frames.
A frame that starts a large model or texture can take longer than one that doesn't.
The game's `Load` runs in one go and the page can't redraw until it ends, so heavy work there, such as a large terrain, shows as a freeze.

### Phones

Textures are cooked as BC4, BC5, BC6H and BC7, which desktop GPUs read and most phones don't.
Without them the page unpacks each texture as it loads.
Unpacked pixels take two to four times the memory, so a texture larger than 1024 pixels loses its largest levels, and a 2048 one then takes no more than its blocks would.
A texture with no smaller levels keeps its size.

This has been tried only in a desktop browser told to do without the feature, with `?gpu-without=texture-compression-bc`, not on a phone.
Expect memory to be the next limit, since a phone's browser closes a page that uses too much:

- At the default graphics settings the renderer's own images take about 440 MB even at 640 by 360, most of it for light and reflection probes. `?graphics=low` takes about 75 MB.
- Courtyard's textures take about 500 MB as blocks or unpacked, so it's likely too large for any phone. Crypt's take about 160 MB unpacked.
- Unpacking takes time on the page's one thread: about 8 seconds for Courtyard on an M1, and far more in a build without AOT.

## Arguments in the query string

The page turns its query string into the game's [command line](command-line.md), so `index.html?seed=3&log-input` starts the game as `--seed 3 --log-input` would.
A name with a value becomes `--name value`, and a name alone becomes `--name`.

`--log-input` is useful here, since it writes each key, mouse button and focus change the game gets to the browser's console, such as `input: key down A`.

An option only the desktop can run, such as `--screenshot` or `--record`, prints a sentence to the console saying so, and the game plays anyway.

The page keeps a few names for itself, which never reach the game:

| Name | What it does |
| --- | --- |
| `frames=timer` | Plays frames on a 16 ms timer instead of the browser's animation frames, for a test browser that doesn't animate. A hidden tab still pauses |
| `size=640x360` | Holds the canvas at that many pixels instead of filling the page, as `--size` does a window |
| `shot=/path` | Plays `ticks` ticks, renders until the picture settles as `--screenshot` does, then posts the canvas as a PNG to `/path` on the page's server. If the game fails, it posts the reason as text instead |
| `ticks=60` | How many ticks a `shot` plays first |
| `listen=/path` | Plays for `seconds` seconds, then posts the sound's state and frame times to `/path` as JSON. If the game fails, it posts the reason as text instead |
| `seconds=8` | How long a `listen` plays |
| `check=/path`, `warmup=8` | Used by [`--check`](#checking-every-example) to measure the page and post its report |
| `gpu-without=a,b` | Treats those WebGPU features as missing from the GPU, such as `gpu-without=rg11b10ufloat-renderable`, to see how the game looks on a GPU without them |

`index.html?seed=7&size=640x360&ticks=60&shot=/shot` takes the same shot as `--screenshot shot.png --seed 7 --size 640x360 --ticks 60` on the desktop.
The repository's `BrowserShotTests` use this to check that examples look the same in Chrome as on the desktop.
Before rendering each frame of a shot, the browser waits for all the content the game has asked for, so the shot shows the same frames as the desktop, auto exposure included.
Run the quick one, which needs no GPU, with `--filter "Web=Smoke"`.

![Courtyard with its baked light, on the desktop through Vulkan and in Chrome through WebGPU](media/browser-courtyard.webp)

`window.superStats` on the page holds how many frames the page has played, the average time each takes in milliseconds, and `firstFrameMs`, how long after the page began loading the first frame was done.

## How fast it is

The game's own code runs several times slower in the browser than on the desktop, more so without AOT.
Keep that in mind for heavy per-frame work: the Reef example has an eighth of its fish in the browser, as all of them played too slowly there.

The browser draws every tab with the same GPU, so another tab or program using the GPU slows the game down too.

## What doesn't work yet

These are planned for the browser:

- Ray tracing. WebGPU can't trace rays, so the browser draws as `--no-trace` does on the desktop: shadows come from shadow maps and the light probes see only what they capture.
- Baking light. A bake runs on the desktop. The browser draws a space's bake, but not [chunk bakes](rendering.md#baked-lighting), so a baked chunk is drawn with its lights live.
- FSR. The browser smooths edges with TAA.
- A [toon](rendering.md#toon-shading-and-outlines) `Ramp`. A toon surface with a ramp is fully lit wherever light reaches it. `Steps` work as on the desktop.
- Clamped material textures. The browser repeats every material texture, so a clamped one can bleed at its edges.
- Game-defined compute dispatches. The browser skips them.
- A [buffer for the frame's surface shaders](rendering.md#a-buffer-for-the-frame). `shaderFrameData` reads zeros.
- Phones. The page no longer refuses them, but none has been tried, and the memory a game uses may be too much. See [phones](#phones).
- A character's contact solve callbacks. The browser can't call back into C# with more than 8 arguments, and Jolt's two solve callbacks take 10, so the build leaves them out. Super doesn't use them, but a game calling JoltPhysicsSharp's own `CharacterContactListener` won't hear them.
- Fetching a model's textures together. A model's shared textures arrive one after another.
- Letting go of fetched content. An object that arrived stays in memory until the page closes, even after the game unloads what used it.
- Clearing old content from the browser's cache. Cache Storage keeps the objects of earlier publishes until the player clears the site's data.
- Retrying a sky or colour table. One that failed to arrive holds every frame back until `content.Retry()` brings it.
- Retrying a decal's or overlay's texture. One that failed draws clear, and stays clear after a retry.

## What never will

Some parts of Super need the desktop and won't come to the browser:

- [Changing code while the game runs](hot-reload.md).
- [Cooking content](command-line.md#cooking-content). Content is cooked when you publish.
- `--profile`, `--record`, `--screenshot` and `--bake`.
- Starting other programs.
