# Rendering

This page covers how your game looks: lights, shadows, the sky, materials, effects and the settings a player can change.
Super draws with [Rendition](../src/Rendition/README.md), a renderer that draws with Vulkan or, on Windows, [Direct3D 12](#choosing-the-gpu-backend).
You don't call it directly.
You describe the world with entities, or with `Draw` on a `View`, and Super hands that to Rendition each frame.

Every game gets these with no setup:

- Realistic (physically based) shading, with up to eight suns and up to 1,024 point and spot lights.
- Soft sun [shadows](#shadows) that stay sharp where things touch the ground.
- Reflections of the sky, of what's on screen, and from [reflection probes](#reflections).
- [Ambient occlusion](#ambient-occlusion): darker corners, creases and ground under things.
- Smooth edges (anti-aliasing) that work on moving things, and bloom round bright lights.
- [Glass](#glass) that bends and frosts what's behind it, clear-coated car paint, and glowing surfaces.
- [Height maps](#height-and-detail-maps) that sink mortar between bricks, and detail maps for fine grain.
- [Occlusion maps](#occlusion-maps) that darken cracks in a texture.
- [Toon shading](#toon-shading-and-outlines) with ink outlines, mixed freely with realistic surfaces.
- [Skin and wax](#skin-and-wax) that let light spread under the surface.
- Cut-out leaves and grass that [keep their shape far away](#models).
- Soft, lit [particles](views.md#particles) for dust and smoke.
- Culling and simpler versions of distant models, so big scenes stay fast.
- [Tone mapping](#tone-mapping), colour grading, [colour tables](#a-colour-table), sharpening, vignette and grain.

And these when a scene asks for them:

- [Bounced light](#bounced-light) that carries colour from wall to floor, without leaking through walls.
- [Baked lighting](#baked-lighting) for the finest light in fixed places.
- A [physical sky](#the-sky) worked out from the sun, with [clouds](#clouds) and a [night sky](#night).
- [Fog](#fog), with [volumetric fog](#volumetric-fog) that shows shafts of sunlight and halos round lamps.
- [Auto exposure](#auto-exposure) that adapts like a camera, [depth of field](#focus) and a [tilt-shift](#tilt-shift).
- [Decals](#decals) for grime, rust and footprints.
- [Puddles](#puddles), [water](#water) and [planar reflections](#planar-reflections) in flat floors.
- [Wind](#wind) that sways plants, and [grass](#grass) that grows over the ground.
- [Wear and dirt](#wear-and-dirt) on edges and in hollows.
- A [render scale](#graphics-settings) and [AMD FSR](#upscaling) to draw fewer pixels on slow GPUs.

The [Courtyard example](../examples/Courtyard) uses most of them.
On the left is an early version of the Courtyard, and on the right how it looks with these features, at the same seed and frame:

![The Courtyard before and after: on the left even dark-red bricks, star-shaped ivy, rows of bright green grass tufts, round stepping stones in smooth brown mud and a plain crate on a deck; on the right bricks from plum to pale buff, ivy of leaf cards, grey and sandstone flagstones, coarse mud with gravel, a puddle that mirrors the yard, weathered deck boards and a window that reflects the courtyard](media/courtyard-realism.webp)

## Graphics settings

Every effect is on by default, at its best.
A game that must run fast on modest hardware turns off what it doesn't need:

```csharp
Game.Run<MyGame>(new GameOptions
{
    Title = "My game",
    Graphics = new Graphics
    {
        Lighting = { AmbientOcclusion = false, Reflections = false },
        Screen = { MaxFramesPerSecond = 144 },
    },
});
```

The settings come in groups: `Screen`, `Shadowing`, `Lighting`, `Atmosphere`, `Surfaces`, `Picture`, `Baking` and `Drawing`.
To change them while the game runs, ask for `Graphics` in a constructor and set them.
The next frame follows, so they can back an options menu.
For ready-made sets a player picks from, see [quality presets and profiles](#quality-presets-and-profiles).

`Graphics.Fastest()` turns off every effect that costs GPU time and sets `Drawing.MeshDetail` to 0.5.
It also stills cloth, which costs processor time rather than GPU time.
It's a starting point: turn back on only what your game needs.
It keeps point and spot lights, particles, and what costs nothing or saves time: materials, baked lighting, `Specular`, `EnvironmentLight`, `Emissive`, colour grading, the colour table, retro pixels, culling, simpler models, depth-first drawing and fades.
It leaves `RenderScale` at 1, since a smaller picture is something the player sees.

An effect that's off skips its GPU work, not only its look.
In the Crypt, `Graphics.Fastest()` halves the GPU time of a frame:

![Crypt with every effect on, 4.4 ms of GPU a frame, and with Graphics.Fastest, 2.0 ms](media/graphics-fastest.webp)

In the table, a switch (true or false) says what you see when it's off.
Settings that take a value say so.
A value out of range is refused with an exception.

| Setting | What it does |
|---|---|
| `Screen.Vsync` | Off by default, so frames come as fast as the machine draws them and fast movement may tear. On, each frame waits for the display. `--vsync` turns it on too |
| `Screen.MaxFramesPerSecond` | The most frames drawn a second. 0, the default, is no limit. A limit saves power |
| `Screen.UnfocusedMaxFramesPerSecond` | The frame limit while the player is in another window. -1, the default, keeps to `MaxFramesPerSecond`. 0 draws nothing until the window has focus again, and pauses streaming and bakes. The game still ticks; read [`input.Window.HasFocus`](input.md#pausing-in-the-background) to pause it |
| `Screen.DrawOnDemand` | Off by default, so frames come one after another. On, the window draws only when something it shows has changed, and the GPU rests in between. See [drawing on demand](#drawing-on-demand) |
| `Screen.RenderScale` | How large the scene is drawn against the window, from 0.5 to 2. 1 is the default. Above 1 the scene is drawn larger and shrunk, which smooths thin things such as grass and railings for about 4× the work at 2. Below 1 it's drawn smaller, which is faster, and TAA rebuilds the picture at the window's size from recent frames, so it stays close to full sharpness (see [upscaling](#upscaling)). The interface, screenshots and recordings stay at the window's size. `--render-scale` sets it too |
| `Screen.Upscaler` | What smooths edges: `Upscaler.Taa`, the default, `Upscaler.Fsr` or `Upscaler.Stretch`. See [upscaling](#upscaling). `--upscaler` sets it too |
| `Screen.AntiAliasing` | Off, edges show their pixels and moving things stay sharp. Changing it waits for the GPU once, so do it from a menu, not every frame |
| `Screen.UploadBudget` | Milliseconds a frame for sending models and textures to the GPU as they [stream in](states.md#loading-screens), from 0.25 to 33. 2 is the default. More loads faster but makes those frames slower |
| `Screen.Backend` | Which GPU library draws: `GpuBackend.Auto`, the default, `Vulkan` or `Direct3D12`. Read at the next start. See [choosing the GPU backend](#choosing-the-gpu-backend). `--gpu` wins over it |
| `Shadowing.SunShadows` | No sun shadows, often the biggest saving. Ambient occlusion still darkens nooks |
| `Shadowing.ShadowResolution` | How many texels across each sun shadow map is: 1024, 2048 (the default) or 4096. Each step up sharpens shadows for 4× the memory |
| `Shadowing.ShadowCascades` | How many sun shadow maps are drawn, from 1 to 4 (the default). Fewer saves GPU time, and 3 or fewer saves memory, but shadows stop sooner: with 2, they reach about a ninth as far as with 4 |
| `Shadowing.ContactShadows` | No thin dark line where things meet the ground, only what the shadow maps show. See [shadows](#shadows) |
| `Shadowing.LightShadows` | Point and spot lights cast no shadows, so they shine through walls |
| `Shadowing.SoftShadows` | Shadows filtered over a fixed texel or so instead of sharp where things touch and blurred with distance: four shadow reads a pixel instead of up to fifty. Shadows that are sharp anyway, such as from a small sun or with pixel-snapped lighting, look much the same. Sharp shadows with soft edges are the cost: what the soft filter blurs with distance comes out hard |
| `Lighting.LocalLights` | Point and spot lights give no light, so the sun and sky light the scene alone. Light already in a bake stays |
| `Lighting.LocalLightResolution` | How many pixels sum the point and spot lights each frame. `Full`, the default, has every pixel work out every light that reaches it. `Half` sums them for one pixel in four and shares the sum with the pixels beside it on the same surface, which is cheaper on flat surfaces where [many lights overlap](#many-lights-at-once). It takes effect only with `Specular` off |
| `Lighting.AmbientOcclusion` | Corners and creases are as bright as open ground. The [screen bounce](#light-bounced-across-the-screen) goes off with it. A material's [occlusion map](#occlusion-maps) still works |
| `Lighting.OcclusionResolution` | How many pixels work out [ambient occlusion](#ambient-occlusion) each frame. `Half`, the default, does one pixel in four and fills in the rest, and is hard to tell from `Full`. Pick `Full` with `AntiAliasing` off. `Quarter` does one pixel in sixteen: the cheapest and the softest, for wide, gentle occlusion; thin things lose theirs, and it needs `OcclusionHistory` or `AntiAliasing` on to blend its frames |
| `Lighting.OcclusionHistory` | Ambient occlusion and the screen bounce are no longer averaged over recent frames. Each frame is blurred on its own instead, so shade turns softer and small detail washes out |
| `Lighting.DetailedOcclusion` | Ambient occlusion takes four steps each way instead of eight and blurs by depth alone, not by the normals too: about a third cheaper, and a little coarser in small creases |
| `Lighting.ScreenBounce` | Surfaces on screen no longer [light their neighbours](#light-bounced-across-the-screen). The light probes still bounce light |
| `Lighting.LightProbes` | No [bounced light](#bounced-light): shade takes its soft light from the sky alone. Frees the probes' memory, about 170 MB at `High` |
| `Lighting.ProbeQuality` | How many light probes follow the camera and how many are updated a frame: `Low`, `Medium` or `High` (the default). `High` uses about 170 MB, `Medium` 73 MB and `Low` 43 MB, and `Low`'s probes reach half as far and fill in more slowly |
| `Lighting.Reflections` | Shiny surfaces, water and glass reflect only the sky: nothing on screen and no [reflection probes](#reflections) |
| `Lighting.RayReflections` | Fill missing screen reflections with [ray queries](#ray-tracing) on supported Vulkan GPUs. Off by default, on in Ultra |
| `Lighting.ReflectionResolution` | How many pixels look for screen reflections each frame. `Half`, the default, looks the same as `Full` when still. `Full` stays sharper in fast movement, and suits `AntiAliasing` off |
| `Lighting.PlanarReflections` | [Mirror planes](#planar-reflections) and puddles no longer mirror the scene, only what's on screen and the probes. Saves drawing the scene a second time at half size |
| `Lighting.MultiscatterSpecular` | Rough metals come out darker than they should. It costs almost nothing, so leave it on |
| `Lighting.Specular` | No shine: no highlights, reflections or clear coat, and glass doesn't reflect. For judging the diffuse light, not for speed |
| `Lighting.EnvironmentLight` | The sky lights everything with one flat colour instead of brighter light from above and the sky's colours in reflections |
| `Lighting.Emissive` | No glows: lamps and screens show only the light that falls on them. [Bakes](#baked-lighting) keep the glow they were made with |
| `Atmosphere.Fog` | Clear air, whatever `SkySettings.Fog` asks for. [Haze](#the-sky) stays |
| `Atmosphere.FogScattering` | Fog leaves what's behind it sharp, whatever its `Scattering` asks for. See [scattering](#scattering) |
| `Atmosphere.Haze` | Distant things keep their colours instead of fading into the sky |
| `Atmosphere.AerialPerspective` | Under a [physical sky](#the-sky), far surfaces don't fade into the air. It costs almost nothing |
| `Atmosphere.Stars` | A [night sky](#night) has no stars. The moon stays |
| `Atmosphere.Clouds` | A [physical sky](#clouds) is clear: no clouds, in the sky, in reflections or as shadows |
| `Atmosphere.VolumetricClouds` | The [clouds](#clouds) are a flat painted layer instead of lit, heaped volumes. They stay in the same places and still cast shadows, for much less GPU time |
| `Atmosphere.CloudShadows` | No [cloud shadows](#clouds) drifting over the ground |
| `Atmosphere.VolumetricFog` | Plain height fog only: no shafts of sunlight or halos round lamps. Saves about 35 MB at 1600 by 900. See [volumetric fog](#volumetric-fog) |
| `Atmosphere.FogVolumes` | [Fog volumes](#fog-volumes) are left out. They only show while `VolumetricFog` is on |
| `Atmosphere.VolumetricFogCellSize` | How many scene pixels across one cell of the volumetric fog's grid is, from 4 to 32. 8 is the default. Halving it shows finer shafts for about 4× the memory and work. See [the grid's cost](#the-grids-cost) |
| `Atmosphere.VolumetricFogSlices` | How many slices deep the volumetric fog's grid is, from 16 to 128. 64 is the default. More keeps shafts sharp further out |
| `Atmosphere.Underwater` | An `Underwater` entity is ignored, so the camera never looks under [water](#water) |
| `Surfaces.Materials` | Every surface is plain light-grey clay, so you can judge lighting and shapes without textures. Glows, cut-outs, glass and puddles still work. `--no-materials` turns it off too |
| `Surfaces.WearAndDirt` | No [worn edges and dirty hollows](#wear-and-dirt) |
| `Surfaces.HeightMaps` | Surfaces with a [height map](#height-and-detail-maps) are flat, shaded only by their normal maps |
| `Surfaces.Subsurface` | [Skin and wax](#skin-and-wax) are plain matte, and light doesn't shine through thin parts |
| `Surfaces.Decals` | No [decals](#decals) |
| `Surfaces.Puddles` | Every surface is dry. See [puddles](#puddles) |
| `Surfaces.Wind` | Nothing sways in the [wind](#wind) |
| `Surfaces.Grass` | No [grass](#grass): the ground shows bare |
| `Surfaces.Cloth` | No [cloth](physics.md#cloth) moves: every sheet hangs still in its rest pose, and its simulation costs nothing |
| `Surfaces.Particles` | No [particles](views.md#particles) are drawn. The game can still emit them. [Simulated](views.md#simulated-particles) ones stop and let go of their GPU memory, and start again warmed up when it's turned back on |
| `Surfaces.ParticleCollision` | [Simulated particles](views.md#running-into-the-scene) that `Collide` fly on through the scene instead of running into it |
| `Picture.Bloom` | No glow round bright things |
| `Picture.LensDirt` | A clean lens, with no [lens dirt](#lens-dirt) |
| `Picture.AutoExposure` | Views that ask for [auto exposure](#auto-exposure) keep the fixed `PostSettings.Exposure` |
| `Picture.DepthOfField` | Everything is in [focus](#focus), with no [tilt-shift](#tilt-shift) either |
| `Picture.MotionBlur` | No [motion blur](#motion-blur): every frame is sharp, which some players prefer |
| `Picture.ColorGrading` | Contrast, saturation, lift, gain, temperature, tint, hue shift, channel mixer, tones and split toning are neutral. Exposure, bloom, tone mapping and the colour table stay |
| `Picture.ColorLut` | No [colour table](#a-colour-table). It costs nothing either way |
| `Picture.Vignette` | The corners are as bright as the middle |
| `Picture.Grain` | No film grain |
| `Picture.Dither` | No final dither, which hides banding in smooth gradients |
| `Picture.Sharpening` | No sharpening |
| `Picture.ScreenEffects` | None of the [screen effects](#screen-effects) a game sets, except the fade, which a game uses to say something |
| `Picture.ChromaticAberration` | No colour fringes from [screen effects](#screen-effects) |
| `Picture.SpeedBlur` | No blur at speed from [screen effects](#screen-effects) |
| `Picture.Flashes` | No flashes from [screen effects](#screen-effects), for players sensitive to flashing light. The fade stays |
| `Picture.LensFlare` | No [lens flare](#lens-flare) |
| `Picture.Paint` | No [oil-paint look](#paint) |
| `Picture.Retro` | No [retro pixels](#retro-pixels), whatever a [look](#looks) asks for |
| `Baking.BakedLighting` | Every bake is ignored, so [baked areas](#baked-lighting) are lit live. Shows what a bake changes |
| `Baking.BakeOnArrival` | Areas without a fresh bake stay lit live instead of [baking as the game runs](#baking-without-a-build-step) |
| `Baking.BakeBudget` | GPU milliseconds a [background bake](#baking-without-a-build-step) may take each frame, from 0.5 to 33. Null, the default, gives 4 from source and 2 in a published game |
| `Drawing.MeshDetail` | How soon models switch to simpler versions with distance, from 0.5 to 2. 1, the default, switches where the change is under a pixel. 0.5 switches twice as soon, for fewer triangles |
| `Drawing.GrassDetail` | How far [grass](#grass) reaches, from 0.25 to 2. 1 is the default. The blades drawn go with its square, so 0.5 draws about a quarter as many |
| `Drawing.Culling` | Every model is drawn, seen or not. Only for checking that culling hides nothing it shouldn't |
| `Drawing.OcclusionCulling` | Models hidden behind walls and other things are drawn anyway. [Occlusion culling](#occlusion-culling) leaves out what the camera can't see for what is in front of it. Only for seeing what it saves |
| `Drawing.SizeCulling` | Models too small to see are drawn anyway. Size culling leaves out a model that would cover fewer than `Drawing.SmallestPixels` pixels across, and a shadow map leaves out what would cover fewer of its texels |
| `Drawing.SmallestPixels` | How many pixels across a model must cover to be drawn, from 0 to 16. 1, the default, leaves out only what is smaller than a pixel, which nobody sees go. 2 or 3 saves more in a crowded scene, at the cost of small things popping in. A model with [`AlwaysDrawn`](cameras.md#what-each-camera-draws) is never left out |
| `Drawing.VisibilityRanges` | Models' own [visibility ranges](#visibility-ranges) are ignored: every model goes by `Drawing.SmallestPixels` alone and casts a shadow wherever it's drawn. Only for seeing what the ranges save |
| `Drawing.MergedModels` | The parts of a far-off place are drawn at any distance and the [merged model](#merged-models) that stands in for them never. Only for seeing what the merging saves |
| `Drawing.SimplerModels` | Every model is drawn at full detail at any distance, and a model's [own simpler levels](#your-own-simpler-models) are never drawn. Only for seeing what the simpler versions change |
| `Drawing.DepthFirst` | Large surfaces are no longer drawn depth first, so hidden surfaces get shaded for nothing. Only for measuring what it saves |
| `Drawing.Fades` | Nothing [fades with distance](#fading-with-distance): fades become hard cuts, and model swaps can pop |
| `Drawing.PictureCameras` | The most [cameras that draw into pictures](cameras.md#picture-cameras) in one frame, from 0 to 64. 4 is the default and Low sets 2. Past it, the ones that have waited longest draw first. 0 turns them off, and every picture keeps what it showed last |

A few settings rebuild GPU resources when changed, so the next frame waits for the GPU once: `ShadowResolution`, `RenderScale`, `Upscaler`, `ProbeQuality`, `ReflectionResolution`, `OcclusionResolution`, `LocalLightResolution` and the volumetric fog grid.
Change them from a menu, not every frame.

A switch that is off also leaves its part out of the lighting pass, which then runs faster than it would with the part only skipped.
Subsurface, toon shading and outlines are left out the same way while no material has them.
So are the point, spot and area lights' parts while none of them reaches the view, the area lights' while the scene has none, and the light limit's and daylight fade's while neither is set.
The first frame with a new mix waits while the lighting pass is built for it, once: after a switch changes, when the first material with one of those looks is made or the last one goes, or when the first area light, light limit or daylight fade comes or the last one goes.
A point or spot light coming into view never waits, as the pass with the lights is built beside the one without.

Anti-aliasing, reflections, planar reflections, ambient occlusion, bloom, the lens flare, decals and the sun's shadows also give back the memory of their screen-sized images or shadow maps while they're off.
Switching one waits for the GPU and starts the anti-aliasing history again, so it suits an options screen, not a change every few frames.

A frame with nothing in its world, such as a menu over a plain background, skips the effects that would change nothing in it by itself.
The light probes and their memory wait for the first frame with something to light.

Tone mapping and glass have no switch.
Without tone mapping bright light clips to flat white, and without glass windows would vanish, so neither would show anything useful.

Some switches are for looking, not for speed.
With `Specular` off, the Courtyard's puddle and window lose their reflections and only the diffuse light is left:

![The Courtyard's window and puddle with Specular on, and off](media/graphics-specular.webp)

With the finishing touches off (`Vignette`, `Grain`, `Sharpening` and `ColorGrading`), the colours are flatter and the corners no darker than the middle:

![The Courtyard by default, and with Vignette, Grain, Sharpening and ColorGrading off](media/graphics-post.webp)

With `Emissive` off, the Crypt's lantern goes dark.
The torch and candle flames are particles, not glowing surfaces, so they still burn:

![The Crypt's lantern with Emissive on, and off](media/graphics-emissive.webp)

A key that flips `Materials` makes a handy lighting check:

```csharp
internal sealed class MyGame(Graphics graphics, Input input) : IGame
{
    public void Update(GameTime time)
    {
        if (input.Pressed(Key.M))
        {
            graphics.Surfaces.Materials = !graphics.Surfaces.Materials;
        }
    }
}
```

![The Shapes example with its materials, and with Materials off](media/graphics-materials.webp)

Recordings and profiles keep vsync and ignore the frame limit, so they come out the same on every machine.
They, and screenshots, do follow the effect switches.

### Drawing on demand

An editor, a board game or a menu stands still most of the time, and drawing the same picture again only heats the GPU.
With `Screen.DrawOnDemand` on, the window rests while nothing it shows changes: no frame is drawn or presented, and the last one stays up.
The game asks for frames with `GameDisplay.Redraw()` when it changes something its `Draw` shows:

```csharp
internal sealed class Board(Graphics graphics, GameDisplay display) : IGame
{
    private float _angle;
    private float _target;

    public void Load() => graphics.Screen.DrawOnDemand = true;

    public void Update(GameTime time)
    {
        if (_angle < _target)
        {
            _angle = MathF.Min(_angle + 2f * time.DeltaSeconds, _target);
            display.Redraw();
        }
    }
}
```

Call `Redraw()` on every tick while something moves, and once when something jumps.
After the last call, frames go on for about 50 more, until the blend between ticks and the anti-aliasing have settled.
Some things make that longer:

- Auto exposure adds a few seconds, as it may still be adapting.
- Each [reflection probe](#reflections) that updates `Always` adds a frame, so each is photographed at least once more after the scene stands still.
  Such a probe doesn't keep the window awake by itself, however many there are: at rest its picture stays as it is.
- Light probes add as many frames as they need to fill in after the camera moved far enough to need new ones, which can be as little as half a metre, or a light changed.
  On a GPU that doesn't trace rays, the near probes are drawn three times after a light changed, so little of the old light is left at rest.
  A lamp takes some hundreds of frames, and a new sun or sky about 3,000 at `ProbeQuality.High`.

Calling `Redraw()` is harmless with the setting off, in a test, in a recording and in an inner game.

These bring frames by themselves:

- Input: a key, a mouse button, the mouse moving, the wheel, typed text, a touch or a gamepad in use, and the cursor entering or leaving the window.
- The window: its size, its mode, its focus, being restored after it was minimized, and the system asking for its picture again.
- The interface: any change to what it shows, such as a state it reads, a hover, an animation, a blinking caret or a toast.
- What the engine moves: an open scene that changes, a [cutscene](cutscenes.md), a [transition](transitions.md), a [look](#looks) easing in, the split screen, a `view.Animate` on its way, debug shapes and an [inner game](inner-games.md) that isn't `Hidden`.
- What the engine is still working on: models and textures streaming in, light and reflection probes filling in, bakes being made or read, and saved content, code and shaders swapped in.
- The [stats panel](interfaces.md#showing-how-the-game-runs) while it's open, a screenshot, a recording and a scripted player.

The game asks for everything else its picture shows:

- Entities, the camera, lights and the sky, whether `Update` or a system changed them.
- `Graphics` settings that code changed.
- Particles, animated models, wind, water, clouds and anything else that moves with time.
  A scene that always moves should call `Redraw()` on every tick, or leave the setting off.
- A picture painted by code, or by a second camera.

While the window rests the game still ticks at its own rate, sounds play and the interface is kept up to date, but the game's `Draw` isn't called.
So keep what the game must do on every tick in `Update`.
The frame limits and vsync hold for the frames that are drawn.
Only play in a desktop window follows the setting.

Not yet:

- A game in a browser draws every frame.
- On a GPU that traces rays, light probes that fill in also gather their bounces again, so after such a move of the camera about 400 more frames come at `ProbeQuality.Low` and 800 at `High`, not 50.
- [Bounced light](#bounced-light) doesn't catch up with everything before the window rests.
  Moving, adding or removing a model, or a light whose colour shifts by less than about a third, marks no light probes as out of date.
  The frames after `Redraw()` refresh only some of them, so shade near a wall that was removed can keep the old light until something else brings frames.
  The probes far from the camera can keep some of an old light too.
- Auto exposure counts the real time since the last frame, so the first frame after a long rest may adapt at once instead of over seconds.
- An interface sound that comes with no change to see waits for the next frame that is drawn.
- A minimized window draws nothing, so what the renderer is still filling in never finishes, and without a `MaxFramesPerSecond` the loop meanwhile runs as fast as it can. A minimized window does that with the setting off too.
- Resting still costs some CPU time, as the loop wakes on every tick and spins for the last 2 ms of each wait to keep its pace.

### Quality presets and profiles

`Graphics.For` gives a ready-made set of settings for `GraphicsQuality.Low`, `Medium`, `High` or `Ultra`.
`High` is the same as `new Graphics()`, every effect at its best.
The others change:

| Quality | What changes from `High` |
|---|---|
| `Low` | Render scale 0.75, 1024 shadow maps, 2 cascades, `MeshDetail` 0.5, `GrassDetail` 0.5, `ProbeQuality.Low` and a 1 ms bake budget. Off: contact shadows, light shadows, light probes, ambient occlusion, the screen bounce, reflections, planar reflections, auto exposure, depth of field, motion blur, paint, decals, fog scattering, volumetric fog, volumetric clouds and height maps |
| `Medium` | Render scale 0.85, 3 cascades, `MeshDetail` 0.75, `GrassDetail` 0.75, `ProbeQuality.Medium` and a 2 ms bake budget. Off: depth of field, volumetric fog and volumetric clouds |
| `Ultra` | 4096 shadow maps, `MeshDetail` 1.5, `GrassDetail` 1.25, `RayReflections`, `ReflectionResolution.Full`, `OcclusionResolution.Full` and 128 volumetric fog slices |

`Medium` loses a little sharpness.
`Low` also loses the bounced light, the darkening in corners and what the puddle reflects from the screen, though the puddle still mirrors the sky:

![The Courtyard's barrel, window and puddle at High, Medium and Low, with the GPU time of each](media/graphics-quality.webp)

Presets keep vsync off, no frame limit and drawing on demand off, since those are the game's or the player's choice rather than a quality.
For the same reason, `graphics.Apply` leaves `Screen.Backend` as it is, so a menu that applies a preset keeps the player's backend.
`graphics.Apply(profile)` switches a running game to another set of settings.
It copies every setting but `DebugView` and `Screen.Backend`, and the next frame follows.
An options menu can do this:

```csharp
internal sealed class Options(Graphics graphics, Gpu gpu, UserData userData)
{
    public void Pick(GraphicsQuality quality)
    {
        graphics.Apply(Graphics.For(quality));
        graphics.Save(Path.Combine(userData.Folder, "graphics.json"));
    }

    public GraphicsQuality FirstChoice => gpu.RecommendedQuality;
}
```

`Gpu` is a service that says which GPU the game draws with: its `Name`, `Kind` (`Discrete`, `Integrated`, `Virtual` or `Unknown`), `MemoryBytes`, `CanTrace` and `Backend`, the [backend](#choosing-the-gpu-backend) drawing, `Vulkan`, `Direct3D12` or, in the browser, `WebGpu`.
It's filled in once the window has made its device, so read it from the first `Update`, not in `Load`.
It stays `Unknown` in tests without a window.
`gpu.Info` has it all as one value, with the `DriverVersion` too.
`gpu.RecommendedQuality`, or `Graphics.Recommend(gpu.Info)`, guesses a quality to start a player on.
A GPU built into the processor, or a virtual one, gets `Low`.
A card of its own gets `Low` under 3 GB, `Medium` under 6 GB, `High` under 12 GB and `Ultra` above that.
An unknown GPU gets `High`.
It's a first guess for a player who hasn't chosen, not a measurement.

`graphics.Save(path)` writes every setting but `DebugView` to a JSON profile, and `Graphics.Load(path)` reads one back.
Each group is an object of its own, and choices are written by name, such as `"Screen": { "Upscaler": "Fsr" }`.
A profile written by hand only needs what it changes:

```json
{
  "Atmosphere": { "VolumetricFog": false },
  "Shadowing": { "ShadowCascades": 2 },
  "Baking": { "BakeOnArrival": false }
}
```

To build on a preset instead of the defaults, name it in `"Extends"`: `Low`, `Medium`, `High`, `Ultra` or `Fastest`, in any case.
This is `Low` with reflections back on and three cascades:

```json
{ "Extends": "Low", "Lighting": { "Reflections": true }, "Shadowing": { "ShadowCascades": 3 } }
```

`Save` writes every setting and no `Extends`, so a saved profile keeps what it held even if a later version changes the presets.
An unknown name, a setting outside its group (such as `{ "Bloom": false }`), or a value a setting refuses stops the load with an `InvalidDataException` naming the file.

`--graphics` picks a preset or profile from the [command line](command-line.md): `low`, `medium`, `high`, `ultra`, `fastest`, `auto` for the recommended quality, or a path ending in `.json`.
It keeps the game's own `Vsync`, `MaxFramesPerSecond`, `UnfocusedMaxFramesPerSecond`, `DrawOnDemand` and `Backend`, unless a profile file names them in `"Screen"`.

### Choosing the GPU backend

On the desktop the renderer draws with Vulkan or, on Windows, Direct3D 12.
`Graphics.Screen.Backend` picks which, and is a player's choice that a graphics settings screen can offer:

- `GpuBackend.Auto`, the default, starts on Vulkan, and on Windows falls back to Direct3D 12 when Vulkan can't start.
- `GpuBackend.Vulkan` uses only Vulkan.
- `GpuBackend.Direct3D12` uses only Direct3D 12.

A profile writes it as `"auto"`, `"vulkan"` or `"d3d12"`, such as `"Screen": { "Backend": "d3d12" }`.
Any other value stops the load with an `InvalidDataException` naming the file and the three choices.
It's read when the window opens, so a change takes effect at the next start.

`--gpu auto`, `--gpu vulkan` or `--gpu d3d12` picks it from the [command line](command-line.md), and wins over the setting.
Asking for Direct3D 12 anywhere but Windows stops the game with `Direct3D 12 needs Windows; pick --gpu vulkan or auto on this machine.`
In the browser the game always draws with WebGPU, whatever the setting says.

`auto` falls back when Vulkan's library is missing, or Vulkan can't make an instance, a device, its stores, the window's surface or the window's swapchain, or the GPU lacks what the renderer needs.
`--validate` without the Vulkan SDK's validation layer stops the game rather than falling back, so the run doesn't quietly validate Direct3D 12 instead.
Under `auto`, Direct3D 12 refuses to start when the game's shaders folder lacks a `.dxil` it needs, which happens when the game was built without the Vulkan SDK's `dxc`, and the run stays on Vulkan.
It writes one line to the error output saying why, such as `Vulkan couldn't start (No GPU supports Vulkan 1.3 with presentation), so this run draws with Direct3D 12.`
When every backend fails, the game stops with an error that gives each one's reason.
A backend picked by name has no fallback, so its own error stops the game.
The window needs no Vulkan to open, so it stays the same window whichever backend draws into it.

On Windows, `auto` also remembers when Vulkan crashes.
Before a played game starts on Vulkan, it writes a mark naming the GPU and its driver version to `gpu-backend.json` in the player's [user data](user-data.md#gpu-backend-record) folder, and takes it away once the game has shown frames for 5 seconds, or when the player closes the game sooner.
When the GPU stops responding on Vulkan, the game writes that down and exits at once with `The GPU stopped responding on Vulkan. The next start will use Direct3D 12.`
A mark left behind by a crash counts the same way.
The next `auto` start on the same GPU and driver then starts on Direct3D 12, with Vulkan as its fallback, and says why, such as `Vulkan failed on this GPU last time (its device was lost), so this run draws with Direct3D 12.`
A new driver version tries Vulkan again.
That Direct3D 12 start writes its own mark, and puts the record of Vulkan failing back once the game has shown frames for 5 seconds, so later starts stay on Direct3D 12.
When Direct3D 12 crashes too before then, its mark is left behind, and the next start tries Vulkan again, saying `Direct3D 12 stopped before it had drawn for 5 seconds last time, after Vulkan had failed on this GPU, so this run tries Vulkan again.`
A game that crashes on both backends so goes back and forth between them rather than staying on one that doesn't work.
When the GPU stops responding on Direct3D 12, the game exits at once, saying so and [what is known of it](#when-the-gpu-stops-responding).
Direct3D 12 needs each shader's DXIL from the build, so it can't run a surface shader a game makes while it plays, such as a material graph's.
When `auto` started such a game on Direct3D 12, making that shader throws `NotSupportedException` with `Direct3D 12 can't run surface shaders a game makes while it plays, such as material graphs, so the next start draws with Vulkan.`, and the record then keeps that game on Vulkan from the next start on, whichever driver it has.
On a backend picked by name, the message says to draw the game with `--gpu vulkan` instead.
`--gpu vulkan`, `--gpu d3d12` and a backend picked in the settings ignore the record, and screenshots, recordings, profiles, bakes and tests never read or write it.

The two backends draw the same picture, but some of the renderer's features run on Vulkan only:

| Feature | Vulkan | Direct3D 12 |
|---|---|---|
| [Ray tracing](#ray-tracing) | Yes, on a GPU that can trace | No: probes and shadows fall back as on a GPU that can't trace |
| [FSR upscaling](#upscaling) | Yes | No: TAA smooths edges and upscales instead |
| [Baking](#making-a-bake) | Yes | No |
| Multiview | Yes | No |
| [Saved shaders](hot-reload.md#shaders) reload while the game runs | Yes | No: a rebuild shows the change |
| Models a compute shader [places](#placed-models) | Yes | No: they aren't drawn |
| Cube captures, such as the environment and reflection probes | Every face in one pass | One face a pass |

The stats panel's last row names the GPU and the backend drawing, such as `NVIDIA GeForce RTX 4060 Ti, Direct3D 12`, and `GpuInfo.Backend` tells a game which it is.

Direct3D 12 spends more CPU time on the same frame, about 2.5 to 3.5 ms for Shapes and Forest against Vulkan's 0.7 to 1.6 ms, mostly because it captures cubes one face at a time.

Not yet:

- Ray tracing on Direct3D 12 (DXR).
- FSR on Direct3D 12.
- Baking on Direct3D 12.
- Intel's Haswell and Broadwell GPUs on Direct3D 12, whose resource binding tier 1 is below what it needs.
- Live shader reload on Direct3D 12, which runs DXIL that only the build makes.
- A game's shaders made at run time, such as material graphs, on Direct3D 12, which needs each shader's DXIL from the build.
  Under `auto`, such a game stays on Vulkan once it has made one.
- Switching backend without restarting the game.
- Multiview on Direct3D 12, so cube captures draw two faces a pass as on Vulkan.
- FSR on Windows on ARM, as AMD's library is built for x64 alone.
- A list of known bad drivers that `auto` sends straight to Direct3D 12.
- Falling back when Vulkan starts and makes its swapchain but fails while making the first pipelines.
- Exclusive fullscreen on Direct3D 12, which draws fullscreen in a borderless window.
- Remembering a crash anywhere but Windows, where `auto` has no other backend to fall back to.
- Telling Vulkan's crashes apart from the game's own: a game that crashes in its first 5 seconds on Vulkan, for any reason, starts on Direct3D 12 next time.
- The renderer's own GPU memory in the stats panel on Direct3D 12, which shows 0 of 0 MB.
- A run on a real Snapdragon laptop; Windows on ARM is checked in CI on WARP only.

### The debug view from a game

`Graphics.DebugView` sets what the frame shows from game code, so a key can toggle `DebugView.Probes` or [`DebugView.Hidden`](#seeing-what-is-hidden).
The [Hamlet](../examples/Hamlet/README.md) does this with P.
It's `DebugView.None` by default and costs nothing then.
`--debug-view` on the command line wins over it while it names a view.
`DebugView.Trace` needs a GPU that can [trace rays](#ray-tracing).
On a GPU that can't, a game's `Graphics.DebugView = DebugView.Trace` is ignored and the lit scene is shown, while `--debug-view trace` exits with an error.
`DebugView.Wireframe` is ignored the same way where the GPU can't draw triangles as lines, which is only the browser.

### Seeing without light, and as wireframe

`--debug-view unlit` shows each surface's base colour with no light, shadow, fog or reflection on it, and sky blue where nothing is drawn.
Use it to judge a texture or a material's colour on its own, or to tell a dark material from a dark corner.
It needs nothing special of the GPU.

`--debug-view wireframe` draws the edges of every triangle in the surface's base colour, a pixel wide, and nothing inside them.
Use it to see how a model is built, how many triangles a distant one still has, and what sits behind a wall.
Nothing is left out for being [hidden behind other things](#seeing-what-is-hidden) while it's on, since lines hide nothing.

From code, set [`Graphics.DebugView`](#the-debug-view-from-a-game) to `DebugView.Unlit` or `DebugView.Wireframe`, which a game or an editor can put on a key or a button.
Both show colours as they are: anti-aliasing, bloom, depth of field, motion blur, auto exposure, the grade and the screen effects are left out, as in the [trace view](#ray-tracing).
The interface and [debug drawing](debugging.md) are drawn over them as usual.

![The Hamlet with every surface in its plain colour, the houses white under red and grey roofs on green ground, with no shadows](media/debug-view-unlit.webp)

![The Hamlet as lines, the ground a net of triangles and the furniture showing through the walls of the houses](media/debug-view-wireframe.webp)

Not yet:

- Glass, water, particles, fog and everything else that blends over the lit scene, which both views leave out.
- Grass and decals as lines: they stay filled in the wireframe view.
- A surface that only glows, such as a lamp or a lit window, shows its base colour, which is often black.
- [Simulated particles](views.md#simulated-particles) start again when the wireframe view goes off. They carry on unseen through the unlit view.
- The wireframe view in the browser, as WebGPU can't draw triangles as lines. A game's `DebugView.Wireframe` is ignored there, and `Renderer.Gpu.NoWireframeReason` says why.
- A run of the unlit view in a browser: it is checked on Vulkan and Direct3D 12 only.
- Wireframe over the shaded scene.
- Picture cameras and a split screen, which show nothing in these views.
- A screenshot with either view still waits for the light probes to settle, though it shows none of their light.

### Upscaling

A render scale below 1 draws the scene smaller than the window, which is faster.
The upscaler rebuilds the full picture from it.
The camera shifts by a fraction of a pixel every frame, so recent frames together hold more detail than any one of them, and a scene drawn at 0.67 of the window's size comes back close to one drawn at full size.
The interface is drawn afterwards at the window's own size, so text and icons stay pixel-perfect.

There are three upscalers:

- `Upscaler.Taa`, the default, is the engine's own anti-aliasing. Below a render scale of 1 it blends the frames at the window's size, the way Unreal's TAAU does. It runs everywhere, in the browser too.
- `Upscaler.Fsr` hands the job to AMD FSR 3.1. It's a little sharper on thin moving things such as grass, and costs a little more.
- `Upscaler.Stretch` blends the frames at the scene's own size and then stretches the picture to the window. It's a little cheaper and softer, and is what a render scale below 1 did before TAA upscaled.

```csharp
Graphics = new Graphics { Screen = { RenderScale = 0.67f } },
```

`--render-scale 0.67` with `--upscaler taa`, `--upscaler fsr` or `--upscaler stretch` picks them from the command line.
At a render scale of 1 or more, TAA and stretch are the same.
With `AntiAliasing` off, no upscaler runs and the scene is stretched.

![The Courtyard's brick wall at full size, and at render scale 0.67 with TAA and with stretch](media/upscaling.webp)

FSR is used only while `AntiAliasing` is on and the render scale is 1 or less.
It needs `amd_fidelityfx_vk.dll` next to the game, which the build copies there.
Without it the renderer says so once and uses TAA.
That library is built for x64 Windows alone, so a Mac and a game published for Windows on ARM (`-r win-arm64`) use TAA.

At a render scale of 1, FSR costs more than TAA and looks about the same.
At 0.67 the two come out close on a still picture, so TAA stays the default and FSR is there for games that want it:

![Grass and a window in the Courtyard with TAA, FSR at render scale 1 and FSR at 0.67](media/fsr.webp)

Only FSR is supported.
NVIDIA's DLSS is not; see the [roadmap](roadmap.md).

### Ray tracing

On a GPU that supports ray queries, the renderer turns them on and `Renderer.Gpu.CanTrace` is true.
Nothing requires it: players without it get the same game.
Rays update the [light probes](#bounced-light), fill missing reflections when requested and draw the trace debug view below.

Set `graphics.Lighting.RayReflections = true` or `renderer.Settings.RayReflections = true` for the main camera.
Ultra enables this automatically.
Leave reflections and specular lighting enabled.
Once the camera has a previous frame, polished opaque surfaces can reflect geometry outside the view or hidden behind another object.
The extra pass uses the same half or full resolution as screen reflections.
It adds scene construction and shading work, particularly with many local lights.
Browsers, Direct3D 12 and devices without ray queries keep the existing screen and probe reflections.
Picture cameras also keep that path.

The reflected hit includes diffuse lighting, probe bounce and glow, with no second mirror bounce.
Rays skip glass and water as blockers and use the mesh and material limits of the trace view below.
Standing water with a planar mirror keeps its own reflection.
Rough surfaces, rays that miss and hits beyond 40 metres still rely on screen and probe information.

`--no-trace` turns ray tracing off even on a GPU that has it, so you can see what other players get.
It works in the window and with `--screenshot`, `--record` and `--profile`.

`--debug-view trace` shows what rays can see instead of the lit scene: each surface's base colour, unlit, and sky blue where a ray hits nothing.
Use it to check that the ray tracing scene holds what you expect.
Cut-out leaves show holes, wind-swayed parts sit at rest, and skinned characters, swimming draws and ghosts are missing, because rays don't see them yet.
From code, set `FrameView.Picture.DebugView` to `DebugView.Trace`.
`Renderer.Render` throws on a GPU that can't trace, and `Renderer.NoTraceReason` says why.
See [the command line](command-line.md).

![The Courtyard lit on the left and in the trace view on the right: the same bricks, ivy, barrel, wheel and flagstones as flat base colours, with a sky-blue background where rays hit nothing](media/trace-view-courtyard.webp)

![The Crypt lit by candles on the left and in the trace view on the right: the pillars, walls, altar and chest in their unlit base colours, with candles and torches showing as flat white](media/trace-view-crypt.webp)

### GPU priority

When another game or a video draws at the same time, the GPU shares its time between them, and your frame rate can drop.
`GameOptions.GpuPriority` asks for your game's work to go first:

```csharp
Game.Run<MyGame>(new GameOptions { GpuPriority = GpuPriority.High });
```

It's set when the window opens and can't change while the game runs.
On Windows, `High` raises the process's priority in the GPU scheduler.
It also asks the driver for a high-priority queue, which some drivers refuse (NVIDIA's on Windows does), and then the game runs at normal priority.
With validation on, that refusal shows as two errors from the Vulkan loader.

Other programs, and the desktop, get less of the GPU while your game draws.
Leave it at `Normal`, the default, unless the game is meant to run beside other heavy programs.

### When the GPU stops responding

A driver that crashes, hangs or is reset takes the GPU away from the game, and nothing can be drawn after that.
In play, the game then exits at once with code 1, as waiting on a lost GPU can hang, and writes what is known to the error output.
No exception reaches `AppDomain.UnhandledException`, so set `GameOptions.OnGpuLost` to put the loss in your own log or crash report:

```csharp
Game.Run<MyGame>(new GameOptions { OnGpuLost = loss => File.WriteAllText(crashFile, $"{loss}\n{loss.Error}") });
```

`GpuLoss` has the GPU with its driver's version, the error with its `Code` and stack trace, and on Direct3D 12 the driver's own reason, such as `DXGI_ERROR_DEVICE_HUNG`.
As text it's one line, such as `The GPU stopped responding on Direct3D 12. (DXGI_ERROR_DEVICE_REMOVED, reason DXGI_ERROR_DEVICE_HUNG; NVIDIA GeForce RTX 4070, driver 32.0.15.6094)`.
The stack trace shows which call noticed, which can be a few frames after the work that failed.

It runs on the main thread just before the exit, so keep it short: write a file, and send it at the next start.
Screenshots, recordings, profiles and bakes throw `GpuLostException` instead.

Not yet:

- Which pass the GPU was running when it stopped.
- A reason on Vulkan, which only says that the device was lost.

### The pipeline cache

Building the renderer's pipelines is much of what a game does before its first frame.
The driver keeps what it built in a pipeline cache, which the game writes to `Pipelines.cache` when it closes and reads when it starts, so the next start builds them faster.
The file sits beside the [bake cache](#baking-without-a-build-step): `%LOCALAPPDATA%\<id>\Pipelines.cache` on Windows, `~/Library/Caches/<id>/Pipelines.cache` on macOS and `$XDG_CACHE_HOME/<id>/Pipelines.cache` or `~/.cache/<id>/Pipelines.cache` on Linux.
With [`--user-data`](command-line.md) it's in that folder instead.
A cache another GPU or driver wrote is ignored, and the game starts with an empty one.
Deleting the file is safe: the next start builds every pipeline again.

Pipelines are built side by side on half of the CPU's threads, 7 at most, while the rest of the game starts.
The first frame waits only for the ones it draws with, so a game that starts in a menu doesn't wait for every pipeline a 3D scene needs.

Screenshots, recordings, profiles and bakes keep no cache unless `--user-data` gives them a folder.

## Lights

A light is a component, and the [world](ecs.md) adds every light to each frame:

```csharp
world.Spawn(new Sun(Direction: new Vector3(1f, 2f, 1f), Color: new Vector3(3f)));
world.Spawn(new Sun(Direction: new Vector3(-1f, 0.5f, -1f), Color: new Vector3(0.4f, 0.5f, 0.8f)));
```

`Direction` points towards the light.
Colours are linear, so a bright light goes well past 1.
One sun casts the shadows: the first, unless you pick another with `CastsShadows: true`.
Marking two suns in one frame throws.

```csharp
world.Spawn(new Sun(new Vector3(-1f, 0.5f, -1f), new Vector3(0.4f, 0.5f, 0.8f)));
world.Spawn(new Sun(new Vector3(1f, 2f, 1f), new Vector3(3f), CastsShadows: true));
```

Shadows, ambient occlusion, the sky, the finish and outlines are components too.
When several entities have the same one, the newest wins, and removing it brings back the one before.
When you [draw by hand](views.md), calls such as `view.Lights.Sun(direction, color, shadows)` in `Draw` add to the frame or override the world's setting for that frame.

### Rectangle, disk and tube lights

Use an `AreaLight` for a luminous window or a shaded lamp.

```csharp
world.Spawn(new AreaLight(new Vector3(0, 3, 0), Vector3.UnitX, Vector3.UnitZ, Vector3.One, 6f) { Disk = true });
```

The two perpendicular vectors point from the centre to the edges in metres.
Their cross product faces the lit side, down in this example.
Both lengths must be positive and shorter than the range.
By default the light fills a rectangle.
Set `Disk` to light its inscribed ellipse.
Colour sets overall brightness independently of the emitter's area.
For one frame call `view.Lights.Area(key, light)`.

For a neon tube set `Tube = true` and leave `Disk` false.
`Right` runs from the centre to one end and the length of `Up` sets the radius.
The tube shines around its axis and goes dark when seen end-on.

From code, set `Emission = new LightCookie(2, 2, [255, 255, 64, 64])` to dim the lower half of a window.
Rectangles and disks average four quadrants of the image with the top towards `Up`.
Tubes use four vertical strips from the negative to the positive end of `Right`.
The mask dims total output by its mean and uses no spot cookie slots.
Fine detail within a region is lost.

An area light takes one local light slot and runs live without shadows or baking.
Opaque surfaces evaluate four directions, which can resolve as separate highlights on polished surfaces.
Shared diffuse lighting, glass, fog, probes and particles use the centre direction.

### Point and spot lights

![The Crypt example: torches, candelabras, a lantern's beam and 126 candles](media/crypt.webp)

A point light shines every way, like a candle or a torch.
A spot light shines in a cone, like a lantern's beam.

```csharp
world.Spawn(Transform.At(torch.Flame), new PointLight(default, new Vector3(3.2f, 1.5f, 0.5f), 9f) { Radius = 0.5f });
world.Spawn(Transform.At(candle.Wick), new PointLight(default, new Vector3(0.12f, 0.06f, 0.02f), 1.4f) { Shadows = false });
world.Spawn(Transform.At(new Vector3(0.3f, 1.2f, 0.4f)), new Parent(guard),   // shines where the guard faces
    new SpotLight(default, default, new Vector3(6f, 5.5f, 4.5f), 7f) { InnerAngle = 0.25f, OuterAngle = 0.4f });
```

A light's position and direction count from its entity's `Transform` and `Parent`.
So `default` puts the light at the entity, a spot light with no direction points along the entity's +z, and a lantern carried by a character goes where the character goes.
To make a torch flicker, add a `Flicker` to the light's entity:

```csharp
world.Spawn(Transform.At(torch.Flame), new PointLight(default, new Vector3(3.2f, 1.5f, 0.5f), 9f), new Flicker());
world.Spawn(Transform.At(lantern), new PointLight(default, glow, 6f), new Flicker(Depth: 0.08f, Speed: 9f, Ripple: 0.05f));
```

It brightens and dims the light around the colour you gave it, and never changes that colour, so the light is back as it was when you remove the `Flicker`.
`Depth` is how far it sways, where 0.1 is a tenth brighter and a tenth dimmer, and `Speed` is how fast, in radians a second.
`Ripple`, `RippleSpeed` and `RipplePhase` add a second, usually faster, sway on top, so the flame doesn't beat like a clock.
Each entity starts at its own point in the sway, so a row of candles isn't in step.
Set `Phase` to pick the point yourself, for a picture that must repeat exactly.
It works on point and spot lights, and a scene file can hold it as `"flicker": { "depth": 0.08, "speed": 9 }`.
For a pattern of your own, `new Flicker(...).At(seconds)` gives the brightness at a time, or change the colour in `Update` with `world.Get<PointLight>(torch)`.

Drawing by hand, `view.Lights.Point(key, light)` and `view.Lights.Spot(key, light)` add a light for one frame, at a place in the world.
The key names the light from frame to frame, which keeps its shadow steady, so use the ID of the thing holding it:

```csharp
view.Lights.Spot(lantern.Id, new SpotLight(lantern.Position, -Vector3.UnitY, new Vector3(6f, 5.5f, 4.5f), 7f)
    { InnerAngle = 0.25f, OuterAngle = 0.4f });
```

The colour is how bright the light is a metre away.
It dims with the square of the distance and fades smoothly to nothing at its range, so a small range is cheaper and keeps a candle's light on its own table.
A light can dim by a [drawn falloff](#drawn-falloff) instead.
A spot light is full inside its inner angle and fades out by its outer one.
Both angles are in radians from the light's direction, and the outer one must be under a right angle.

#### Many lights at once

Every pixel works out every light whose range reaches it, so a room with eighty torches that each reach across it costs eighty lights a pixel, unless a light limit stops them early (see the light limit).
Keep ranges short where you can.
Where the lights must overlap, and the game draws without highlights, set `Lighting.LocalLightResolution` to `Half`:

```csharp
game.Graphics.Lighting.Specular = false;
game.Graphics.Lighting.LocalLightResolution = LocalLightResolution.Half;
```

One pixel in four then sums the lights, and the pixels beside it that face the same way and are lit at the same place, or lie on the same surface right next to it, take its sum.
A pixel with no such neighbour works its own lights out, so the edges of things stay sharp.
On a flat surface lit where it is, a pixel between two sums takes a blend of them, so a hard shadow's edge or a tight spot's is a pixel softer than at `Full`, and a soft shadow's grain holds still from frame to frame.
That makes it a saving for flat surfaces: a curved surface, or one with a normal map, has pixels that each face their own way, so they share nothing and cost what they did at `Full`.
A surface lit texel by texel with [`lightSurfaceAt`](#what-a-shader-can-read) looks the same as at `Full` while a texel is two pixels or more across.
It has no effect with `Specular` on, since a highlight is each pixel's own.
It also drops the sheen a matte surface keeps with `Specular` off where the view and a light both skim it, from every pixel, so a floor seen at a low angle with a light beyond it comes out a little darker than at `Full`.
Seen from above, or lit from the viewer's side, the two look the same.
Flat foliage, such as a card with a sprite on it, shares its sums too, with the light that shines through it from behind.
There a light limit counts the light on its face in the colour of all its light, which is exact while the lights in front and behind are of one colour.
Toon and subsurface materials, lightmapped surfaces and water are lit pixel by pixel either way, as are glass and particles.

#### Light cookies

A spot light can shine through a grayscale picture, such as the gaps in a roof or the bars of a window.
White lets the light through and black stops it:

```csharp
var cookie = new LightCookie(width, height, values); // One byte a pixel. Make it once and share it.
view.Lights.Spot(key, spot with { Cookie = cookie, CookieRoll = 1.2f });
```

The picture spans the outer angle, so it is dark outside the picture, and `CookieRoll` turns it around the direction.
The cone's own fade still applies, so set the inner angle near the outer one to let the picture give the shape.
Each byte is the share of the light it lets through, so 128 is about half.
The greys of a picture painted to be looked at are gamma-encoded and come out brighter than they look, so convert them to linear first.
It is kept at 128 pixels square, and one frame's lights can use 16 different cookies, counting the lights out of view; one more throws.
Changing or turning a cookie updates the light probes round the light, and changing it updates the reflection probes it reaches.
Bakes leave cookies out.

`Radius` is the size of the light's glowing part, 0.1 m by default, and must be less than the range.
No surface gets brighter than it would be that far from the light.
Without it, a torch a hand from a wall blows the stone out white while the room stays dim.
Raise it for lights in brackets, sconces and lamps against walls; the Crypt's torches use 0.5.
A bigger radius also gives softer shadows.

![A torch on a pillar with the default radius of 0.1 and with 0.5](media/torch-radius.webp)

#### Drawn falloff

A physical light is far brighter beside it than across the room, which suits a realistic scene and fights a drawn one, such as a top-down game where a torch should light an even disc.
`Falloff` dims a light by a curve you choose instead of the square of the distance:

```csharp
view.Lights.Point(torch.Id, new PointLight(torch.Flame, new Vector3(2.6f, 1.7f, 0.6f), 10f)
{
    Falloff = new LightFalloff(FadeStart: 0.02f, Curve: 0.6f),
    Wrap = 0.5f,
});
```

The light is full from its centre to `FadeStart`, a share of its range from 0 to 0.99, and eases to nothing at the range.
The default of 0.85 is a disc with a sharp edge, and a low value fades across the whole range.
`Curve` is a power on the result: under 1 lifts the dim tail, so the light reads as reaching its range, and over 1 gathers it round the middle.
`Core`, 0 by default, also divides it by 1 + `Core` × (distance / range)², for a hot middle with a long, dim tail.
The colour is then how bright the light is right at it, not a metre away, and no surface gets brighter than that.
A white light of colour π shows a surface facing it in its base colour.

`Wrap`, from 0 to 1, lifts the light on surfaces that face it at a grazing angle.
At 0 a floor lit from a low torch is dim a few steps away, because the light skims it; at 1 only a surface facing straight away is dark.
It works with or without a drawn falloff, and changes the diffuse light of opaque surfaces only: highlights, toon surfaces, glass and particles are lit as before.

#### Light limit

`view.Lights.Response.Limit(most)` limits how much light an opaque surface shows in a frame, so torches that overlap, or one against a wall, don't burn the surface out:

```csharp
view.Lights.Response.Limit(1.2f);                 // at most 1.2 times a surface's base colour
view.Lights.Response.FadeInDaylight(0.25f, 1f);   // torches fade out where the sun and sky already light the ground
```

The limit counts the suns, the sky's soft light and the point and spot lights together, in times the surface's base colour under a white light straight on, so 1 shows the colour as painted.
Light under the knee, 0.6 of the most unless you pass another, is left alone.
Above it the light bends towards the most without reaching it, so a brighter spot still shows as brighter, and it keeps its colour.
Where the point and spot lights at a spot have bent most of the way from the knee to the most, further lights there count for less and then aren't worked out, since they would add next to nothing: lighting a matte room packed with torches costs little more than a well lit one, though their shadows are still drawn.
They fade out before they stop, so the surface shows no edge there.
That counts the lights' own light before ambient occlusion, so a crease under many lights is darker than if every light were worked out, by up to a third in a deep one.
Where lights of different colours overlap that far past the limit, the spot takes the colour of the ones worked out.
It holds for surfaces that take only a light's diffuse light: with `Specular` on, and on toon, subsurface, foliage and lightmapped surfaces, every light is worked out, as it is in a frame that fades its lights in daylight.
The picture from above stops them as a matte surface does, whatever `Specular` is.
Reflections, glow and a toon rim aren't limited.
Light a surface shader hands over with `lightSurfaceBy` isn't either, unless you pass `ownLight: true`: then it counts with the rest and bends with it, so a shader's own light, such as bounce light it samples, can't burn out a surface the lights already fill, and still shows in full where they don't.

`view.Lights.Response.FadeInDaylight(start, end)` fades point and spot lights out on surfaces the suns and the sky already light, counted the same way and before ambient occlusion.
The lights are full where that light is under `start` and gone where it is over `end`, so a torch tuned for a cave doesn't tint a sunlit field, and still lights the shade beside it.

Both last one frame, as the lights do, and without the calls nothing is limited or faded.

Not yet:

- A [bake](#baked-lighting) dims every light by the square of the distance and without wrap, whatever its `Falloff` and `Wrap`.
- The limit and the daylight fade don't reach glass, particles or the halo in [fog](#fog).
- The limit and the daylight fade have no component: a world sets them with the view calls.

Lights cast soft shadows unless you set `Shadows = false`.
Shadows are what cost the most, so turn them off on small lights, such as rows of candles.
A point light's shadow costs six times as much as a spot light's.
All lights share one shadow atlas, and a light that's bigger on screen gets a sharper shadow.
When they don't all fit, the sharpest shadows get coarser until they do.
Only when the coarsest shadows don't fit either do the lights smallest on screen lose theirs.
The shadows get sharper again once the lights fit with a quarter of the atlas to spare, so a light coming and going doesn't have them all drawn again.
A light keeps its coarser shadow after that while it is about as big on screen as the shadow is wide.
A light's shadow is only redrawn when the light, or something in its reach, moves or changes shape, so a flickering torch in a still room costs little.
Animated characters and plants in the wind redraw the shadows of the lights that reach them every frame.
So does a surface whose [shader moves its vertices](#moving-vertices), unless the game says it is holding still.

A surface with `SurfaceFeatures.NoLightShadows` casts no shadow from point and spot lights, and still casts the sun's.
Traced light probes and bakes don't read it, so there the surface still blocks those lights.
Use it for flat cards such as sprites, which a light beside them would turn into a long wedge of shadow.
Baked lights still count it as a caster.
A surface with `SurfaceFeatures.NoShadows` casts no shadow from the sun either, for what has a shadow of another kind, such as a blob decal under a character.
Contact shadows read the depth on screen, so they still find it.
Traced light probes and bakes don't read it either, so use it for what moves, not for what a bake holds still.

A frame can have up to 1,024 lights, and one more throws.
Each part of the screen only works through the lights that reach it, so hundreds of small lights are fine.
Up to 256 can reach any one spot, and more are dropped there.
The Crypt has about 150 lights, and the Hamlet about 200 at night.

Point and spot lights light models, glass and [particles](views.md#particles), but glass and particles get no shadows from them.
In [fog](#fog) they glow with a halo; `Volumetric` sets how strongly, and 0 leaves the light out of the fog.
`Graphics.Lighting.LocalLights` turns them all off.

### Light modes

Every light takes a mode: `LightMode.Mixed` (the default), `Realtime` or `Baked`.
Suns take it as `Mode`, and point and spot lights as the `Mode` property.
The mode only matters once a [bake](#baked-lighting) exists.
It says how the bake treats the light: `Realtime` is never part of a bake, `Baked` is only part of one, and `Mixed` is both, baked bounce with live direct light.
Until a bake exists, every light is lit live whatever its mode.

A baked space keeps the shadows of its Mixed lights in a shadow mask with four channels.
The sun takes one when it's Mixed, and Mixed lights whose ranges overlap need different channels.
So at most four Mixed lights can reach the same place.
A light that finds no channel left keeps only its live shadows.

A frame shares those four slots between every bake it draws: the space and each placed chunk.
The space's lights keep their slots, sun first, and each chunk's Mixed lights take what's left.
A chunk light that finds no free slot keeps only its live shadow that frame, and its key is in `Renderer.Baking.LastFrame.UnslottedLights`.

On a baked surface, a Mixed light is shadowed by its mask channel.
A light with a live shadow takes the darker of the two, so moving things still cast shadows, and past the sun's last [cascade](#shadows) the mask takes over.
A light with `Shadows = false` is still shadowed by the walls the bake saw.

## Shadows

The sun's shadows come from shadow maps: pictures of the scene seen from the sun.
Several maps, called cascades, cover the view, sharp near the camera and coarser further out.

```csharp
world.Spawn(new Shadows(40f, Cascades: 3));
```

Put `Shadows` on any entity, such as one made for the level.
Drawing by hand, `view.Lights.Shadows(40f, cascades: 3)` sets them for one frame.

The first number is the radius of the sharpest map, in metres.
0 turns the sun's shadows off for the frame, such as at night when the sun gives no light: no map is drawn and nothing looks one up.
Each extra cascade covers three times the radius of the one before.
Cascades hand over gradually, so there's no line where sharpness changes, and shadows fade out at the end of the last one instead of stopping at an edge.
Shadow edges don't shimmer as the camera moves.
Things out of frame, such as a tree behind the camera, still cast shadows into it.
An orthographic camera centres every cascade on its target instead.

`Strength`, from 0 to 1, sets how dark the sun's shadows are.
1 is the default, and 0 leaves the sun unshadowed, including contact shadows and baked shadows.

```csharp
world.Spawn(new Shadows(7f, Cascades: 3, SunSize: 0.02f));
```

`SunSize` is how wide the sun looks, in radians, from 0 to 0.5.
It sets how fast a shadow blurs with distance from what casts it.
The default of 0.12 is a soft, hazy sun.
A shadow's edge blurs to 0.75 metres wide at most, however far off what casts it is.
The real sun is about 0.01, which lets a canopy several metres up throw crisp dappled light.
0 gives hard edges everywhere.

A shadow map is too coarse for the last centimetre where a barrel stands on the floor, so the sun also has contact shadows.
They draw a thin dark line where things touch the ground:

```csharp
world.Spawn(new Shadows(7f, Cascades: 3, SunSize: 0.02f, Contact: 0.3f));
```

`Contact` is how far each pixel looks towards the sun for something in the way, in metres.
The default of 0.25 suits barrels, crates and people, and a longer one reaches under bigger things at no extra cost.
0 turns them off, as `Graphics.Shadowing.ContactShadows` does.
They only show inside the first cascade, and only see what's on screen.
Materials marked `foliage` get none.

## Ambient occlusion

Ambient occlusion darkens corners, creases and the ground under things, where the surfaces around hide part of the sky's soft light.

```csharp
world.Spawn(new AmbientOcclusion(Radius: 1.2f, Strength: 0.7f));
```

Drawing by hand, `view.Indirect.AmbientOcclusion(radius, strength, direct, contrast)` sets it for one frame.

`Radius` is how far, in metres, a point looks for surfaces round it, and must be above 0.
`Strength`, from 0 to 4, is how dark they make it, and 0 turns it off.
The shade the surfaces cast is multiplied by it, so 1 is the shade as it would really fall, and more is darker than that, up to none of the light.
The defaults, a radius of 0.6 and a strength of 0.9, suit rooms and streets seen from head height.
A wider radius darkens whole alcoves and the space under a cart, but loses fine creases.
`Direct`, from 0 to 1, is how much of that darkening the light of suns and lights with a shadow takes too, whether the shadow comes from a shadow map or a bake's shadow mask.
At 0, the default, only their shadows block them, which is how light behaves.
Raise it for a drawn look, where a wall's foot should stay dark in full sunlight, such as `new AmbientOcclusion(Radius: 0.3f, Strength: 1f, Direct: 0.5f)`.
`Contrast`, from 0.25 to 4, is the power the shade is raised to, after the strength.
At 1, the default, it changes nothing.
Below 1 it deepens faint shade more than deep shade, which draws a firm line where things meet instead of a soft gradient: `new AmbientOcclusion(Radius: 0.2f, Strength: 1.5f, Direct: 0.5f, Contrast: 0.6f)`.
Above 1 it thins faint shade and keeps the deepest creases.
A [light limit](#light-limit) flattens bright light, and mild shade with it, so a scene lit above its limit needs a strength above 1 or a contrast below 1 for creases to show in daylight.
A light without a shadow always takes all of it, since nothing else blocks it.
A surface lit somewhere else with `lightSurfaceAt` takes the occlusion found at each of its own pixels.
A surface with `Features = SurfaceFeatures.NoOcclusion` takes none of it, and still shades what stands beside it.
Use it for a flat card, such as a sprite standing on the ground, which the ground would otherwise shade all over.
Its own [occlusion map](#occlusion-maps) still counts.
Reflections fade in the same corners, so a gap behind a barrel doesn't shine.
It only knows what the camera sees.

Each frame's result is noisy, so it's averaged over the last eight frames.
That keeps shade crisp, but it takes a moment to catch up: the floor a figure just left stays dark briefly.
Turn `Graphics.Lighting.OcclusionHistory` off to blur each frame on its own instead, which is softer everywhere.

![The Crypt's statue in plain clay three times: an older, blurrier version, with OcclusionHistory off, and with it on](media/occlusion-history.webp)

## Light bounced across the screen

Light that lands on a surface also lights the surfaces next to it.
A red ball tints the floor under it red, a sunlit floor lights the underside of a table, and a glowing panel lights the wall beside it.
The screen bounce adds this for what the camera sees, with nothing to bake:

```csharp
world.Spawn(new ScreenBounce(Strength: 1.5f, Radius: 3f));
```

Drawing by hand, `view.Indirect.ScreenBounce(strength, radius)` sets it for one frame.

`Radius` is how far, in metres, a point looks for surfaces that light it, more than 0 and at most 8.
The default of 2 suits rooms and furniture.
`Strength`, from 0 to 2, scales the light they give: 1, the default, is what they really pass on, and 0 turns it off.

It adds to the [light probes](#bounced-light), which carry light round corners and from off screen, by finding the close, coloured light the probes are too coarse for.
It only knows what the camera sees.
[Baked](#baked-lighting) surfaces keep the bounce their bake gave them, and toon surfaces keep their flat shading.
It's worked out with ambient occlusion, so with `AmbientOcclusion` off there's no screen bounce either.

The probes already give most of the bounce, so the difference is gentle.
In the Shapes example the floor lights the shapes' lower sides, and the ground takes a little of each shape's colour:

![The Shapes example with the screen bounce off, and on](media/screen-bounce-shapes.webp)

In the Crypt, the lit floor and the candles brighten the front of the chest:

![The Crypt's chest and candles with the screen bounce off, and on](media/screen-bounce-crypt.webp)

## Bounced light

Sunlight on a brick wall bounces off and lights the ground near it, tinted the colour of the brick.
A lamp in a white room lights the whole room, not only what faces it.
Without bounced light, a yard in shadow looks blue and flat, and a lamp-lit room is black wherever the lamp doesn't reach.

The renderer keeps light probes round the camera for you, with no setup.
Each probe records the light reaching it from every direction, and surfaces take their soft light from the probes round them instead of from the sky.
The probes see the sun, the sky, point and spot lights, glowing surfaces and light already bounced, so light bounces again with every update.
Each probe also knows how far away the surfaces it sees are, so light doesn't leak through walls.

![The Courtyard's brick wall right of the window, lit by a box of probes captured once at load on the left and by the live probes round the camera on the right. The two nearly match: the live probes leave the wall a shade darker](media/probes-courtyard.webp)

The probes sit in four nested boxes centred on the camera, 0.5, 1, 2 and 4 metres apart, so detail is finest close by and the far boxes still reach a long way.
As the camera moves, the boxes slide with it.
There's no pause while loading: the scene starts lit by the sky and fills in over the first frames, nearest probes first.
The first seconds after a load can look blotchy until the probes even out.

On a GPU that can [trace rays](#ray-tracing), probes are updated with rays, hundreds a frame.
Without it, each probe update draws the scene six times, so far fewer fit in a frame and the bounce takes longer to fill in and to follow changes.
`Graphics.Lighting.ProbeQuality` sets how many are updated a frame.

Probes update when something changes near them.
A point or spot light that moves, turns, is switched off or changes colour by more than about a third marks the probes in its range, so a flickering flame leaves them alone.
A change to the sun, the sky, or the `Materials`, `SunShadows` or `LightShadows` switches marks them all.
A probe keeps its old light until it's redone, so changes fade in rather than flash.
Without ray tracing, the probes are redone in turn even when nothing near them changes, so a model that moved shows in their light after a while.
Once the light has evened out and nothing they see changes, after a few minutes, that slows to a quarter and costs that much less GPU time, until something moves again.

Probes only give soft, diffuse light; reflections don't change.
See-through, skinned and swimming things don't show in the probes.
Without ray tracing, a lamp only shadows the probes while it lights the view, so a lamp out of view lights them through walls.

```csharp
world.Spawn(new LightProbes(Min: new(-1f, 0f, -4f), Max: new(1f, 2.5f, 4f), Spacing: 0.25f));
```

A `LightProbes` entity adds your own box of probes, for a place that needs finer detail than the camera's probes, such as a narrow corridor at 0.25 metres.
Inside it, its probes win over the camera's.
The box holds at most 4,096 probes, so 1 metre spacing covers about 15 by 15 by 15 metres, and a bigger box throws.
`Spacing` must be more than zero, and `Max` above `Min` on every axis.
A frame has one box.
The Gallery keeps one over the whole building, which lights its rooms more smoothly than the camera's probes alone.
Drawing by hand, `view.Indirect.LightProbes(min, max, spacing)` sets the box for one frame.

In a [baked space](#with-a-fresh-bake) with a fresh bake, surfaces take their soft light from the lightmap instead, and anything else in the space reads the bake's own probes first.

`Graphics.Lighting.LightProbes` turns all of this off and frees the probes' memory.
A [screenshot](command-line.md#screenshots) waits for the probes near the camera to be drawn, so it shows the bounce as it will be.

`--debug-view probes` shows the probes as small spheres over the lit scene, for the finest box and your `LightProbes` box.
Each sphere shows the light that probe gives a surface facing the same way, so a probe beside a red wall is red on the wall's side.
A probe not drawn yet is a grey wireframe.
From code, set `FrameView.Picture.DebugView` to `DebugView.Probes`, or [`Graphics.DebugView`](#the-debug-view-from-a-game) in a game.

![The same corner of the Courtyard with its probes updated by rasterising on the left and by tracing rays on the right: the two come out nearly the same in colour, the traced side a shade brighter, as the rasterized probes are still filling in](media/probes-courtyard-paths.webp)

## Baked lighting

Baking works out the light in a fixed place ahead of time, with a path tracer, and saves it to a file.
The result is finer than live light probes, with soft bounce and contact shade, and it costs less to draw.

```csharp
world.Spawn(new BakedLighting("crypt", Min: new(-8f, -1f, -12f), Max: new(8f, 6f, 12f), ProbeSpacing: 1f));

foreach (var house in village.Houses)
{
    world.Spawn(house.Transform,
        new BakedPiece("house-garden", Min: new(-6f, 0f, -8f), Max: new(6f, 7f, 8f), EdgeBlend: 0.5f));
}
```

A frame names the parts of the world whose lighting is baked.
Until an area is baked, naming it changes nothing on screen.
A game run from source [bakes them as it runs](#baking-without-a-build-step), and [`--bake`](command-line.md#baking-lighting) bakes them ahead of time.
Once an area's bake is fresh, its surfaces are lit from their lightmap.

The [Gallery](../examples/Gallery/README.md#baked-lighting) is the example to look at.
It ships with a bake, keys 1, 2 and 3 switch between live lighting, the bake and direct light only, and its README says which light has which [mode](#light-modes) and why.
The [Crypt](../examples/Crypt/README.md#baked-lighting) and the [Courtyard](../examples/Courtyard/README.md#baked-lighting) are baked spaces too.
For chunks, look at the [Hamlet](../examples/Hamlet/README.md#baked-lighting): every building is a chunk named for its kind, so its 40 buildings share seven bakes.

![Part of the Hamlet at dusk, lit live (left) and with baked chunks (right): the well shows its paving slabs and the cottages get softer contact shade, while the village looks much the same overall](media/hamlet-baked-before-after.webp)

![The Crypt by the right torch, lit live (left) and with its bake (right): the wall and pillar beside the torch are a little dimmer in the bake, and the two look nearly the same otherwise](media/crypt-baked-before-after.webp)

![The Courtyard window, barrel and wall, lit live (left) and with its bake (right): the window glass and the shade on the bricks differ slightly, and the two look nearly the same otherwise. The ivy differs because the plants sway](media/courtyard-baked-before-after.webp)

![The Gallery from above, before and after baking: the bake darkens the doorway and the deep window, and shades under the colonnade](media/gallery-baked-before-after.webp)

![The colour room before and after baking: softer contact shade under the bust's plinth, and the walls' colour bleeds onto the floor much as before](media/gallery-colour-room-baked.webp)

There are two kinds of baked area.

A `BakedLighting` entity names a space: one fixed place, baked as it stands, sun included.
Its box also holds baked probes `ProbeSpacing` metres apart, at most 4,096 of them, for things that move through it.
A frame has at most one space, and its bake is `lighting/<name>.lightbake`.
Drawing by hand, `view.Indirect.BakedLighting(name, min, max, probeSpacing)` names it for one frame.

A `BakedPiece` entity places a chunk: a piece of the world, such as a house, baked once in its own space and placed by the entity's `Transform` and `Parent`.
`Min` and `Max` are its box before the transform.
One chunk can be placed many times, and every copy with the same contents shares one bake, in `lighting/<name>/<hash>.lightbake`.
Each copy is lit by the sky and sun where it stands, so the same house can face north in one place and south in another.
A frame places at most 256 chunks.
The transform may only turn and move the chunk; one that scales, shears or mirrors throws.
Drawing by hand, `view.Indirect.BakedChunk(name, transform, min, max, texelsPerMetre, edgeBlend)` places one for a frame.

`EdgeBlend`, half a metre by default, hides the seam where a chunk meets the world beside it.
Over that many metres in from each of the chunk's four sides, its bake fades into the live light outside.
It may be at most half the box's smaller side across x and z, so give a chunk narrower than a metre `EdgeBlend: 0` or a smaller value.
Changing it needs no new bake.

`TexelsPerMetre`, 20 by default (5 cm texels), sets how fine the lightmap is, from 1 to 200.
A name is one or more letters, digits, `-` or `_`, since it names a file.
Each box must reach further than it starts on every axis, and `ProbeSpacing` must be more than zero.
Anything else throws with the value and the limit.

### Without a bake

Every frame that names a baked area, the renderer works out what its bake would be made from and checks whether a bake of exactly that exists.
A missing bake is quietly lit live, since most areas start unbaked.
A stale one is lit live too, and the game writes one line to the error output naming what changed:

```
The bake lighting/crypt.lightbake is stale, since its draws and lights changed, so its area is lit live until it is baked again.
```

Changing an area's `TexelsPerMetre` makes its bake stale.
The bake's quality, `Preview` or `Final`, doesn't.
A file that can't be read is reported the same way and lit live.

A frame with no fresh bake looks exactly as it would without its baked areas.
[`Graphics.Baking.BakedLighting`](#graphics-settings) off treats every bake as missing.

### With a fresh bake

A fresh bake replaces the sky and the [light probes](#bounced-light) for the surfaces it holds.
Each takes its soft light from the lightmap: the light from the sky, the sun and the bake's lights, bounced round the space, with no leaks through walls.
Normal maps still show their bumps.
Live lights, `Mixed` ones included, and reflections are drawn over it as usual.
Ambient occlusion still darkens corners, at half strength, since the bake already holds most of that shade.

Anything the bake doesn't hold, such as a moving character, takes its soft light from the bake's probes while it's inside the space's box.
They hold `Baked` lights too, so a character walking through a room lit only by `Baked` lamps is lit by them.
The probes fade into the live light over one `ProbeSpacing` in from each face of the box, top and bottom included.
So set the box's floor a spacing or more below the ground, to keep things standing on it in the bake's light.
Glass and particles never read light probes, so they're lit from the sky in a baked space as anywhere else.

A chunk's bake goes up to the GPU over a few frames, and the chunk is lit live until all of it is there, so it never shows half a bake.

A bake that arrives while its area is on screen, such as when a [background bake](#baking-in-the-background) finishes, fades in over `Renderer.Baking.FadeSeconds` of game time, half a second by default, from 0 to 10.
A bake that's fresh on the first frame that names its area shows at once, so loading a level or taking a screenshot never fades.

A chunk's bake stores how the sky and sun reach each surface, not the light itself, so every copy follows the frame's sky and suns with no new bake.
The sun's direct light and shadows stay live.
The sky's light is kept to its broad shape, so a sky much brighter at the horizon than overhead lights a chunk's open floor a little too brightly.
Reflection probes light chunks live but without their `Baked` lights, so a chunk with `Baked` lamps shows them missing in reflections.

For Rendition alone, `Renderer.Baking.Bakes` is where the renderer looks for bakes.
It starts as `NoBakes.Instance`.
A `LightBakeStore` reads bakes through a function that gives a file's bytes, and reports stale and damaged ones to a `TextWriter`.
Any other `IBakeStore` can stand in for it.

### Making a bake

A game doesn't need to bake by hand: [`--bake`](command-line.md#baking-lighting) bakes the frame's space and each chunk it draws and saves them, and `--bake-check` says whether each saved bake is fresh.
For Rendition alone, or a tool of your own:

```csharp
byte[] bake = renderer.Baking.Bake(view, draws, new BakeSettings(quality: BakeQuality.Preview));
File.WriteAllBytes("lighting/crypt.lightbake", bake);
```

`Renderer.Baking.Bake` path traces the frame's space into a lightmap and its probes, and returns the `.lightbake` file's bytes.
It takes the same view and draws as `Render`, waits for the GPU and draws nothing.
It throws for a view without a space, and when the settings' `TexelsPerMetre` isn't the space's.

```csharp
byte[] bake = renderer.Baking.BakeChunk(view, draws, chunk: 0, new BakeSettings(texelsPerMetre: 20));
```

`Renderer.Baking.BakeChunk` bakes one of the frame's chunks in its own space.
Only the static draws the chunk owns are in it, so the rest of the world neither shades nor lights it.
A chunk has no probes.
It throws for a chunk the frame doesn't have, a `TexelsPerMetre` that isn't the chunk's, or a chunk with no static draws.

The lightmap covers the space's static draws, apart from ones that sway in the wind or are see-through.
What each light gives depends on its mode:

- A `Baked` light is in the lightmap in full, both its direct light and its bounce.
- A `Mixed` light gives only its bounce, since its direct light stays live. Its shadow goes into a shadow mask channel (see [light modes](#light-modes)).
- A `Realtime` light, a [moving](#moving-lights) light, and a light in no baked area are left out.
- Glowing surfaces light their surroundings. Glass lets light through, dimmed by its opacity but not tinted.

A `Preview` bake traces 64 paths a texel, and `Final` 1,024, so Preview is about 16 times quicker and noisier.
A filter then smooths the noise without blurring light across creases, between surfaces or over sharp shadow edges.
`new BakeSettings(filter: false)` turns it off to show the raw trace.
Rooms lit only by light through windows can still look blotchy at `Final`.

`Renderer.Baking.LastFrame` shows what the last frame decided, or null after a frame with no baked area.
`SpaceFresh` and `ChunkFresh` say which bakes were found, `ChunkPending(i)` says a chunk's bake is still on its way to the GPU, `ModeOf(key)` gives the mode each light was drawn with, `SpaceFade` and `ChunkFade(i)` say how far each bake has faded in, and `UnslottedLights` lists the Mixed lights that found no shadow mask slot.

### Baking in the background

With `Renderer.Baking.AutoBake` set, the renderer bakes each missing or stale area by itself, a slice a frame, so the game keeps running while it bakes.
A Super game [sets it for you](#baking-without-a-build-step); this is for Rendition alone.

```csharp
// Done runs inside Render, so each write goes to another thread instead of holding up the frame. The writes are
// chained, one after another in the order the bakes finished, so a Final is never overwritten by an earlier Preview.
Task writes = Task.CompletedTask;
renderer.Baking.AutoBake = new AutoBake(
    BudgetMilliseconds: 4f, Spaces: true, Qualities: [BakeQuality.Preview, BakeQuality.Final],
    Done: done => writes = writes.ContinueWith(_ =>
    {
        string path = Path.Combine("content", done.File);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, done.Bytes);
    }, TaskScheduler.Default));
```

It starts once the lights have held still for a second (see [moving lights](#moving-lights)), bakes one area at a time, nearest the camera first, and gives every area its first quality before any gets the next.
Each slice takes about `BudgetMilliseconds` of GPU time.
`Spaces: false` bakes only chunks.

The renderer saves nothing itself.
It hands each finished file to `Done`, on the render thread, with where it goes (`done.File`, the path `--bake` writes).
Write the file on another thread, as above, and keep the writes in order.
`Done` must not throw.
Once the store reads the file, the area is drawn from its bake, which [fades in](#with-a-fresh-bake).

`Renderer.Baking.Progress` is null when nothing is baking.
Otherwise it gives the area's name, how much is done from 0 to 1, how many other areas wait, and the GPU time of the last slice.
Set `AutoBake` outside a frame, since the first one waits for the GPU.
On a GPU that can't trace rays it does nothing.

### Baking without a build step

A Super game bakes missing and stale areas as it's played, so nobody has to run `--bake` first.
Where each bake goes depends on how the game runs:

- From source (`dotnet run`), spaces and chunks are both baked, first at `Preview` and then at `Final`. A space's bake is written into the first content root as `lighting/<name>.lightbake`, so the watch cook picks it up, the game reloads it, and it's there to commit. A chunk's goes to the bake cache below.
- Published, only chunks are baked, at `Preview`, into the bake cache. A published game can't write its content, so a space whose bake is missing or stale stays lit live. Run [`--bake-check`](command-line.md#baking-lighting) before shipping.

Each finished bake prints one line, such as `Baked gallery (Preview) in 29.5 s: C:\Code\MyGame\content\lighting\gallery.lightbake`.
While an area bakes, a line in the bottom-left corner says `Baking cottage, 42%`, with `(3 more)` when other areas wait.

`Graphics.Baking.BakeOnArrival` turns this off, and `Graphics.Baking.BakeBudget` sets the GPU time a slice may take; see [graphics settings](#graphics-settings).

Chunk bakes made on the player's machine go in a cache in local app data: `%LOCALAPPDATA%\<id>\Bakes` on Windows, `~/Library/Caches/<id>/Bakes` on macOS and `$XDG_CACHE_HOME/<id>/bakes` or `~/.cache/<id>/bakes` on Linux.
`<id>` is `GameOptions.Id`, or one made from the title.
With [`--user-data`](command-line.md) it's the `Bakes` folder inside that folder instead.
The cache is capped at 512 MB, dropping the bakes used longest ago first, and a cooked bake of the same name always wins.
Deleting the folder is safe: the chunks are baked again.

Screenshots, recordings, profiles, `--bake` and `--bake-check` never bake by themselves and don't read the cache, so they draw only cooked bakes, the same on every machine.
On a GPU that can't trace rays nothing bakes, and a game run from source says why once, such as `Not baking gallery: no VK_KHR_ray_query`.

## Reflections

Shiny surfaces mirror what's on screen first.
What they'd see off the edge of the screen, and everything glass sees, comes from the sky, unless a reflection probe covers it.
A reflection probe is a photograph of the scene in every direction from one spot, so a window in a yard reflects the walls opposite rather than a sky it can't see.

```csharp
world.Spawn(Transform.At(new Vector3(3.5f, 1.6f, -1.5f)),
    new ReflectionCapture(BoxMin: new(-6.5f, -2.6f, -8.5f), BoxMax: new(6.5f, 4.4f, 8.5f)));
```

Put the probe at about head height in the middle of the space, and make its box match the space's walls, ground and roof.
Reflections are projected onto the box, so what they show lands where it really is and doesn't slide as the camera moves.
`BoxMin` and `BoxMax` are measured from the entity along the world's axes, and the box must hold the entity's position.
Towards the sides of its box a probe fades out over `Blend` metres, 0.5 by default.

Where boxes overlap, the probe with the higher `Priority` (0 by default) goes first.
Between equal priorities the smaller box goes first, so a room's probe wins inside the room and the yard's takes over at the door, with no priorities to set:

```csharp
world.Spawn(Transform.At(new Vector3(0f, 2f, 0f)), new ReflectionCapture(new(-40f, -3f, -40f), new(40f, 18f, 40f))); // the yard
world.Spawn(Transform.At(new Vector3(3f, 1.6f, 5f)), new ReflectionCapture(new(-3f, -1.6f, -3f), new(3f, 1.4f, 3f), Blend: 0.3f)); // a house in it
```

A pixel blends at most four probes.

![The Gallery's chapel without and with a probe of its own: without, the lantern's metal frame reflects the blue sky through the roof; with it, it reflects the dark chapel round it](media/reflection-probes-chapel.webp)

Probes are photographed during play, one a frame, without stopping the game.
A new probe shows within a few frames, and surfaces reflect the sky until then.
A probe is photographed again when it moves or its box changes, and otherwise as `Update` says:

| `Update` | Photographed again |
| --- | --- |
| `ProbeUpdate.OnChange`, the default | When the light on it changes: the sun, the sky, the bake, the lighting switches, or a point or spot light reaching its box appearing, going out, or changing its range, cone, cookie or shadow |
| `ProbeUpdate.OnRequest` | Only when `Version` changes, so the game says when |
| `ProbeUpdate.Always` | Over and over, taking turns with the others, while frames are drawn |

Moving the camera or objects never counts, and nor does a light's colour or position, so a flickering candle doesn't keep a probe busy.
For a probe that should follow something that moves, use `Always`.
In a window that [draws on demand](#drawing-on-demand), such a probe brings no frames of its own: it's photographed while something else does, and at least once more after the scene stands still, and then keeps that picture.
For one that should follow a lamp the game dims, use `OnRequest` and change `Version` with it:

```csharp
var chapel = world.Spawn(Transform.At(new Vector3(0f, 1.5f, 0f)),
    new ReflectionCapture(new(-4f, -1.5f, -4f), new(4f, 1.5f, 4f), Update: ProbeUpdate.OnRequest));

// When the lamp dims:
ref var probe = ref world.Get<ReflectionCapture>(chapel);
probe = probe with { Version = probe.Version + 1 };
```

The [Gallery](../examples/Gallery) shows it: L puts the chapel's lantern out, C dims the sky, and the probes catch up over the next few frames without a hitch:

![Frame times in the Gallery's colour room as the sky dims. When each probe's photograph stopped the game, the frame that dims it took 109 ms. With photographs taken in the frame, seven probes are photographed over frames 31 to 37 and no frame stands out](media/reflection-probes-frame-times.webp)

A photograph lights surfaces with the suns, the point and spot lights in range, and the soft light round them, and sees up to 100 m.
It runs no surface shaders, so a glow made by one doesn't show; a material's own `Emissive` does.
Decals, glass, particles, outlines, fog, and anything skinned, swimming or a ghost aren't in it.

A frame holds at most 64 probes, and a sixty-fifth throws.
Each takes about 1 MB of GPU memory.
Drawing by hand, `view.Indirect.ReflectionProbe(key, position, boxMin, boxMax, blend, priority, update, version)` places one for a frame, with its box in world space.
Place it every frame, like a light.
Its key must not clash with an entity's ID, since `ReflectionCapture` entities use theirs, so use a negative one.
With `Graphics.Lighting.Reflections` off, no probes are photographed.

### Planar reflections

A flat, level floor that shines, such as a wet yard, a polished hall or a still pool, can mirror the scene exactly, including what's off screen or behind things.
A `MirrorPlane` entity names the plane's height in metres:

```csharp
world.Spawn(new MirrorPlane(0f));   // the floor at 0 mirrors the scene
```

Drawing by hand, `view.Surroundings.ReflectionPlane(height)` sets it for one frame.
[Puddles](#puddles) set the plane at their level by themselves, so a scene with puddles needs nothing more.
A `MirrorPlane` takes over from them.

Each frame the scene is drawn a second time, at half size, from a camera mirrored under the plane.
A surface uses it when it lies within about 1 cm of the plane, faces up, and is smooth.
Rough surfaces blur the reflection more the further it goes from the plane, so a post in a wet floor reflects sharp at its foot and softer up its height.

![The Courtyard puddle with planar reflections off, showing a dark sheet with the probe's blurry yard in it, and on, showing the red brick wall, the stones and the grass behind the puddle in the water](media/planar-reflections.webp)

The mirror draws the scene's solid surfaces, lit, but leaves out grass, volumetric clouds, glass, particles, decals and fog, and none of the picture's effects, such as ambient occlusion or bloom.
Only one plane is mirrored in a frame, and only level surfaces take it.
The camera must stand at least 1 cm above the plane.
It costs about as much as drawing the scene again at half size.
[`Graphics.Lighting.PlanarReflections`](#graphics-settings) turns it off.

Custom transparent shaders can also read a planar capture.
Call `view.Surroundings.CaptureReflectionSources(height, textureHeight, refreshInterval)` in the frames that need it.
This replaces the standard planar pass with a capture of opaque materials marked `SurfaceFeatures.ReflectionSource`.
A marked surface with a shader of its own needs [a build of it for the mirror](#in-the-planar-reflection) to show there as it does on screen.
The capture is `textureHeight` pixels high, keeps the viewport's aspect ratio, and is read nearest at one mip level.
It refreshes whenever the mirrored view moves, and every `refreshInterval` frames while it is still.
A refresh with no marked surface in view draws nothing, so a capture with nothing to reflect costs next to nothing.
Pass a `PlanarRegion` as `region`, the part of the screen the surfaces that read it cover, in fractions of the viewport from its top-left corner.
The capture then draws only there and skips what reflects outside it, so a pool at the edge of the screen draws only the reflections that land on it.
A point on the plane shows in the capture where it shows on screen, so a surface in the plane reads it inside its own region.
Call it only while the surfaces that read it are on screen, so other frames don't draw it.
Like the standard mirror, it covers one level plane per frame.

In `transparent_surface.glsl`, project a position on the plane with `transparentPlanarUv(position)`, then read `transparentPlanarReflection(uv)`.
Its alpha is 1 where the mirror drew a surface, and 0 in empty pixels, outside the capture, or with planar reflections off.
A shader that never calls `transparentSceneColor` gets no copy of the picture behind it.
Set `SurfaceShader.CopiesSceneColor` to `false` for one that calls it but can do without, so it doesn't use up a copy.

## The look of the picture

The finish is the last step of a frame: exposure, contrast, colour and the small touches a camera adds.
Spawn a `Finish` with a `PostSettings` on any entity:

```csharp
world.Spawn(new Finish(new PostSettings
{
    Exposure = 0.2f,     // stops: +1 is twice as bright
    Contrast = 0.1f,
    Saturation = 0.1f,   // -1 is black and white
    Vignette = 0.3f,
    Sharpen = 0.4f,
    Grain = 0.01f,
    Bloom = 0.1f,                              // more glow round bright things
    Lift = new Vector3(0.03f, 0.02f, 0.05f),   // lilac in the shade
    Gain = new Vector3(0.05f, 0.02f, -0.04f),  // cream in the highlights
}));
```

When you draw by hand, `view.Effects.Finish(settings)` sets it for one frame.
A value left at zero leaves that part unchanged.
`Lift` tints the dark parts and fades out towards white, so white stays white.
`Gain` brightens each channel by its share, so it shows most in the highlights.
`Sharpen`, from 0 to 1, gives back the crispness anti-aliasing blends away, mostly on fine, faint detail, so edges get no bright halos.

| Setting | What it does |
| --- | --- |
| `Tonemapper` | The curve that fits the scene's light into what a screen shows: `Agx` (the default), `Aces`, `Neutral` or `None`. See [tone mapping](#tone-mapping) |
| `AgxLook` | The look on top of AgX. `AgxLook.Punchy`, the default, deepens mid-tones and strengthens colour; `AgxLook.Base` is the plain, softer curve |
| `Temperature` | White balance, from -1 to 1. Above 0 warms the picture, below 0 cools it. 0.1 is a gentle afternoon warmth |
| `Tint` | White balance the other way, from -1 to 1. Above 0 leans magenta, below 0 green |
| `Grade` | The finer colour grade, a `ColorGrade` (next table) |
| `Lens` | The camera lens and shutter: `FocusDistance`, `Aperture`, `FocalLength`, `TiltShift`, `MotionBlur` and `Dirt`. See [focus](#focus), [tilt-shift](#tilt-shift), [motion blur](#motion-blur) and [lens dirt](#lens-dirt) |
| `AutoExposure`, `AdaptationSpeed`, `Metering` | Let the camera set its own brightness. See [auto exposure](#auto-exposure) |
| `Screen` | Screen effects that belong to the level, such as a paper texture. See [screen effects](#screen-effects) |

The finer grade goes in `Grade`:

```csharp
world.Spawn(new Finish(new PostSettings
{
    Contrast = 0.2f,
    Grade = new ColorGrade
    {
        HueShift = 5f,
        SplitShadows = new Vector3(0f, 0.04f, 0.08f),   // teal shade
        Highlights = new Vector3(0.06f, 0.03f, 0f),     // warm highlights
    },
}));
```

| `ColorGrade` setting | What it does |
| --- | --- |
| `HueShift` | Turns every colour round the colour wheel by this many degrees, leaving grey grey. 20 moves reds towards orange and greens towards teal |
| `RedFrom`, `GreenFrom`, `BlueFrom` | The channel mixer: how much of each colour is added to the channel. `RedFrom = (0, 0.1, 0)` mixes a tenth of the green into the red |
| `Shadows`, `Midtones`, `Highlights` | Extra red, green and blue in that part of the picture only, such as `Shadows = (0, 0, 0.1)` for blue shade. Black stays black |
| `SplitShadows`, `SplitHighlights` | Split toning: the darker half leans towards one colour and the brighter half towards the other. (0, 0.04, 0.08) and (0.08, 0.04, 0) give teal shade and an orange glow |
| `SplitBalance` | Where split toning turns from shade to light, from -1 to 1. Towards 1, more of the picture counts as shade |
| `Lut`, `LutBlend` | An artist's [colour table](#a-colour-table) and how much of it shows, from 0 to 1 |

A view refuses a `Temperature`, `Tint` or `SplitBalance` outside -1 to 1, a `LutBlend` outside 0 to 1, or a `HueShift` that isn't a number.
White balance, the channel mixer and the hue shift work on the light, before the curve, the way a camera's do.
The tones and split toning come after the curve, on the colours the screen shows.
The whole grade is baked into one small table whenever a setting changes, so it costs the same however many settings you use.

The Courtyard leans its shade towards teal with `SplitShadows = (0, 0.03, 0.06)` and warms its sunlit bricks with `Highlights = (0.04, 0.015, 0)` and `Midtones = (0.02, 0.01, 0)`:

![The Courtyard's wall and flagstones before the grade, and with split toning and tones: the shaded wall and stones turn a little teal and the sunlit bricks a little warmer](media/courtyard-grade.webp)

`PostSettings.Lerp(from, to, t)` blends two finishes, for easing from day into dusk or from a room into a cave.
Numbers and colours move evenly.
Choices that can't be halfway, such as the tonemapper, switch at the halfway point, and two different colour tables or lens dirts cross through none.

```csharp
var settings = PostSettings.Lerp(day, dusk, view.SecondsSince(sunsetTick) / 30f);
```

### Tone mapping

The scene's light runs far brighter than a screen can show, so a curve squeezes it in.
You pick the curve with `Tonemapper`:

- `Tonemapper.Agx`, the default, is the curve Blender 4 uses. Bright, strongly coloured light fades gradually towards white, so a sunlit brick wall keeps the difference between its bricks.
- `Tonemapper.Aces` is punchier in the mid-tones but turns saturated highlights into one flat colour.
- `Tonemapper.Neutral` (Khronos PBR Neutral) keeps colours up to near white as they are, so a material's base colour shows true.
- `Tonemapper.None` skips the curve and the whole colour grade, including any colour table. Values above 1 clip.

AgX comes with Blender's Punchy look by default, since plain AgX reads soft and pale.
Punchy puts middle grey a little darker than ACES, so a scene moving over from ACES wants more `Exposure`.
`AgxLook.Base` is the plain curve.

```csharp
world.Spawn(new Finish(new PostSettings { Tonemapper = Tonemapper.Aces }));
world.Spawn(new Finish(new PostSettings { AgxLook = AgxLook.Base }));
world.Spawn(new Finish(new PostSettings { Tonemapper = Tonemapper.Neutral }));
```

![The Courtyard's sunlit wall at about the same brightness through ACES on the left, which runs the sunlit bricks hotter and more orange, and AgX with the Punchy look on the right, which keeps them a deeper red](media/agx.webp)

`Graphics.Picture.Dither = false` turns off the faint noise added to hide banding, including in debug views.
With it off, a frame drawn at the window's size with no sharpening, vignette, grain, transition or other last touch also skips the pass that adds them.

If you need a surface to show an exact sRGB colour, for a test or a colour chart, write the colour (converted to linear) as emissive over a black base.
Then use `Tonemapper.None`, `Dither = false`, zero exposure with auto exposure off, render scale 1, and turn off bloom, anti-aliasing, sharpening, grain, depth of field, lens flare, paint, fog, haze, reflections, baked lighting and environment light.
Blended edges and overlays still mix colours.

### A colour table

A colour table, or LUT (lookup table), is a look made in a grading tool or a paint program: it says what each colour on screen turns into.
It is laid over the picture after the curve and the tones, so it grades the picture as the tool saw it.
`Grade.LutBlend` says how much of it shows, from 0 to 1.

```csharp
ColorLut dusk = content.Lut("looks/dusk.cube");   // or "looks/dusk.lut.png"
world.Spawn(new Finish(new PostSettings { Grade = new ColorGrade { Lut = dusk, LutBlend = 0.8f } }));
```

A table comes from one of two files in the content folder:

- A `.cube` file, as DaVinci Resolve, Photoshop and most grading tools export. Only 3D tables over 0 to 1 are read, from 2 to 128 cells a side.
- A `.lut.png` strip made from the game's own picture. Take a screenshot with `--neutral-lut`, which stamps a table that changes nothing into the top left corner (1024 by 32 pixels). Grade the whole picture in a paint program, cut the strip back out at 1024 by 32 and save it as `.lut.png`. Whatever the grade did to the picture, it did to the strip.

```
dotnet run -c Release --project Hamlet -- --seed 1 --ticks 120 --size 1280x720 --screenshot grade-me.png --neutral-lut
```

`--neutral-lut` turns the game's own colour table off for the shot, so you grade from the picture without it.
The table costs nothing a frame.
`Graphics.Picture.ColorLut` turns it off.

A table stays loaded until you let it go with `content.Unload(lut)`.
A picture that still names it afterwards throws.
With Rendition alone, upload one with `renderer.Luts.Create(data)`, from `ColorLutData.Read` of a cooked table or `ColorLutData.From(size, colour => ...)`, and free it with `renderer.Luts.Destroy(lut)`.

### Screen effects

Screen effects are the finish a game drives from play: a red edge while the player is hurt, a white flash on a hit, a blur at speed, a fade to black on a fall.
Put a `ScreenEffects` component on any entity and change it every frame:

```csharp
var hurt = world.Spawn(new ScreenEffects());

// In a system, each frame:
ref var screen = ref world.Get<ScreenEffects>(hurt);
screen.Flash = MathF.Max(0f, screen.Flash - 4f * dt);              // a hit's flash, gone in a quarter second
screen.EdgeTint = new EdgeTint(new Vector3(0.8f, 0f, 0f), 1f - health);
screen.SpeedBlur = Math.Clamp((speed - 10f) / 30f, 0f, 0.5f);
```

| `ScreenEffects` setting | What it does |
| --- | --- |
| `ChromaticAberration` | Red and blue fringes that grow towards the edges, as through a cheap lens, from 0 to 1. 0.2 is a hint; a short burst near 1 sells a heavy hit |
| `SpeedBlur` | A blur streaking out from `SpeedBlurCenter`, from 0 to 1. 0.2 is a fast run, 0.6 a dive |
| `SpeedBlurCenter` | Where the blur streaks out from, as a fraction of the screen, (0, 0) at the top left. Null, the default, is the middle |
| `Flash`, `FlashColor` | Lights the picture with the colour, from 0 to 1, as a burst of light does, so the picture still shows through. A zero colour means white |
| `Fade`, `FadeColor` | Covers the picture with the colour, from 0 to 1. A zero colour means black |
| `EdgeTint`, `SecondEdgeTint` | A colour creeping in from the edges, with a strength from 0 to 1. The second goes over the first, so a green heal can show over a red hurt |
| `Desaturate` | How much colour the picture loses, from 0 to 1 (grey) |
| `Blur` | Softens the whole picture, from 0 to 1, as behind a pause menu. The interface stays sharp. A [`Backdrop`](interfaces.md#a-pause-backdrop) sets it for you |
| `Canvas`, `CanvasStrength`, `CanvasTileSize` | A texture such as paper laid over the picture, multiplied, so white leaves it unchanged. The tile size is in window pixels; 0 uses the texture's own size |

Every effect is off at 0 and costs nothing there, so you can set them every frame.
Colours are linear light, like a sun's.
Values out of range are refused with a message saying which.

`PostSettings.Screen` holds screen effects that belong to the level, such as a paper texture.
The component, or `view.Effects.Screen(effects)` when drawing by hand, lays over it: each effect it sets (anything not zero) wins, and the rest keep the finish's.
So a hit's flash keeps the level's paper.
When more than one entity has the component, the one added or changed last wins.

Only the colour fringes and the speed blur cost noticeable GPU time while they show.
These switches turn effects off:

- `Picture.ChromaticAberration` and `Picture.SpeedBlur` turn off the two that cost time.
- `Picture.Flashes` turns off flashes, for players sensitive to flashing light.
- `Picture.ScreenEffects` turns off all of them except the fade, since a game uses the fade to say something, such as that the player fell.

With Rendition alone, set `PostSettings.Screen`, and give `Canvas` a texture from `renderer.Assets.CreateTexture`.
A Super game passes one from `content.Texture("paper.png")`.

The [Cannonball](../examples/Cannonball) example blurs the screen with the stuntman's speed and flashes it red on the hit.
Each effect on its own, and Cannonball's:

![Each screen effect at work, labelled](media/screen-effects.webp)

### Lens flare

When the sun is on screen, light bouncing inside the camera's lens leaves glints across the picture: a streak and a halo round the sun, a few soft ghosts and hexagons, and a ring on the far side.
It needs no setup and is subtle by default.
It fades as something covers the light, so it dims behind a tree and goes out behind a hill, and it dims in fog and cloud.
The moon doesn't flare.

Change it for one frame with `view.Lights.LensFlare`, or keep it on an entity as a `LensFlareSettings` component, where the newest one wins:

```csharp
view.Lights.LensFlare(new LensFlareSettings
{
    Intensity = 0.5f,
    Elements = new[]
    {
        new LensFlareElement(LensFlareShape.Ghost, 0.6f, 0.1f, new Vector3(0.04f, 0.03f, 0.02f)),
        new LensFlareElement(LensFlareShape.Polygon, 1.5f, 0.12f, new Vector3(0.01f, 0.02f, 0.03f)) { Sides = 5 },
        new LensFlareElement(LensFlareShape.Ring, 2.1f, 0.25f, new Vector3(0.01f, 0.01f, 0.02f)),
    },
});
```

`Intensity` scales the whole flare; it is 1 when left out, and 0 turns the flare off.
`Elements` replaces the default set, which `LensFlareSettings.DefaultElements` holds, so you can start from it.
A flare has at most 16 elements.
Each `LensFlareElement` has a shape, a position, a size and a colour:

- The shape is `Ghost` (a soft disc with a brighter rim), `Ring`, `Polygon` (the aperture's shape, with `Sides` from 3, or 0 for six), `Streak` (a thin line across the screen) or `Halo` (a wide, faint rainbow ring round the light).
- The position is along the line from the light through the middle of the screen: 0 is on the light, 1 the middle and 2 the light's mirror across the middle.
- The size is its width in screen heights.
- The colour is linear and multiplied by the light's colour, so small values such as 0.02 suit the sun.

Up to three bright lights besides the sun can flare, such as a lighthouse lamp or a car's headlight.
Name them each frame with `view.Lights.FlareLight`, or in the settings' `Lights`:

```csharp
view.Lights.FlareLight(lampPosition, new Vector3(40f, 32f, 20f), radius: 0.3f);
```

The colour is the light's brightness.
The radius is how far round the light, in metres, something must cover to hide it, so the lamp's own glass doesn't.
A fourth light is refused.

`Picture.LensFlare` turns it off.
With Rendition alone, set `PictureSettings.LensFlare` on the frame's `Picture`, and turn it off with `RenderEffects.LensFlare`.
Hamlet under a low sun, without and with it:

![Hamlet's low sun without and with a lens flare, labelled](media/lens-flare.webp)

### Lens dirt

A lens is never quite clean, and a bright light behind the smudges and dust on it lights them up.
Give the finish a texture of that dirt and how much of it shows:

```csharp
world.Spawn(new Finish(new PostSettings
{
    Lens = new LensSettings { Dirt = new LensDirt(content.Texture("textures/lens-dirt.png"), Strength: 0.5f) },
}));
```

The texture is black where the glass is clean, and its colour is the colour the dirt lights up in.
It covers the whole picture and keeps its shape, so a picture of another shape crops its longer way.

The dirt is lit by the glow (bloom) behind it, so it shows round the sun and bright lamps and hardly at all elsewhere.
At a strength of 1 its white parts add as much light as that glow holds, and the strength can go higher.
It needs `Picture.Bloom`, but not a `Bloom` above 0.

`Picture.LensDirt` turns it off, and with no texture it costs nothing.
With Rendition alone, give `LensDirt` a texture from `renderer.Assets.CreateTexture`, and leave it null for a clean lens.

The Forest example has a dirty lens, and its L key wipes it clean.
`examples/Forest/art/lens_dirt.py` paints its texture:

![The Forest's low sun through a clean lens and through a dirty one, where dust and smudges light up in its glow](media/lens-dirt.webp)

### Paint

Paint turns the picture into an oil painting.
Flat parts such as grass, rock and leaves become brush strokes that follow their shapes, and edges between things stay hard.
It can paint the whole picture or only what is far away, so the far hills look painted while the player stays sharp.

Set it for one frame with `view.Effects.Paint`, or keep it on an entity as a `PaintSettings` component, where the newest one wins:

```csharp
world.Spawn(new PaintSettings { Amount = 1f, Near = 40f, Far = 150f });
```

The default paints nothing.

- `Amount` is how much of the painted picture shows, from 0 to 1.
- `BrushSize` is the brush's radius in pixels of a 1080-pixel-tall picture, up to 16, so it looks the same at any window size. 0, the default, gives 10.
- `Sharpness` is how hard the edges between strokes are, from 0 (soft) to 1 (crisp). Null gives 0.5.
- `Near` and `Far` paint only the distance: nothing nearer than `Near` metres, fading in to the full amount at `Far`. A `Far` of 0, the default, paints everything alike. The sky always counts as far.

Paint works before the colour grade, so the grade, vignette and grain lie over the strokes.
A thin dark line against the sky can show small steps, and busy moving parts of the picture can shimmer.
`Picture.Paint` turns it off.
With Rendition alone, set `PictureSettings.Paint` on the frame's `Picture`, and turn it off with `RenderEffects.Paint`.

The [Terrain](../examples/Terrain) example paints its far hills, from 40 to 150 metres.
Courtyard's ivy, bricks and barrel without and with the whole picture painted at an amount of 1 and the default brush:

![Courtyard's ivy-covered brick wall without and with the whole picture painted, labelled](media/paint-courtyard.webp)

### Looks

A look sets the mood of the whole picture with one choice: a colour grade, screen effects, paint, retro pixels and nudges to the sun, sky, fog and clouds.
Ask for `ArtStyle` in your game's constructor and pick one of `Looks`:

```csharp
public sealed class MyGame(ArtStyle style) : IGame
{
    public void Load() => style.Use(Looks.GoldenHour);

    public void Update(GameTime time)
    {
    }
}
```

`style.Use(Looks.Noir, seconds: 1f)` eases into the new look over a second, and slow motion doesn't stretch it.
`style.Current` is the look being shown or blended to, for a menu.
[`--look`](command-line.md) picks the look a game starts with.
The [Hamlet example](../examples/Hamlet) steps through them with L.
Here is each on the same frame of Hamlet:

![Hamlet's village at midday in each built-in look, labelled: Natural; Painterly, warm and yellow-green with broad brush strokes; Candy, bright and pastel with pink-tinted towers; Golden hour, warm orange light with a flare and darker corners; Noir, black and white with hard contrast; Horror, dark, green and hazy but still readable; VHS, a faded, warm picture with colour fringes and noise; PSX, big square pixels with a dither](media/looks.webp)

| Look | What it does |
| --- | --- |
| `Looks.Natural` | Nothing: the game's own picture |
| `Looks.Painterly` | An oil painting in warm light, with broad, crisp brush strokes and rich colour |
| `Looks.Candy` | Bright, soft and pastel: pink light, mint shade and a glow |
| `Looks.GoldenHour` | A low orange sun, teal shade, a brighter flare and darker corners |
| `Looks.Noir` | Black and white with hard contrast, deep corners and grain |
| `Looks.Horror` | Dark and sickly green but readable, under heavy cloud and a low fog |
| `Looks.Vhs` | A worn home video: faded warm colour, grey blacks, colour bleeding, noise and soft big pixels |
| `Looks.Psx` | A 1990s console: big square pixels and few shades with a dither between them |
| `Looks.SecurityCamera` | A monitor's feed: grey-green, grainy, soft and a little blocky, with dark corners. Made for a [camera's picture](cameras.md), and not in the picture above |

A look is a plain value, so make your own or change one with `with`:

```csharp
var moody = Looks.Noir with { Finish = Looks.Noir.Finish with { Grain = 0f } };
var dusk = new ArtLook
{
    Name = "Dusk",
    Finish = new PostSettings { Temperature = 0.15f, Vignette = 0.2f },
    Light = new LookLight { SunWarmth = 0.7f, Sky = -0.5f, Fog = 0.005f },
};
```

Every number in a look is added to what the game set, so a game that grades its own picture keeps that grade under any look.
The parts are:

- `Finish` is a [finish](#the-look-of-the-picture) added to the game's: a contrast of 0.2 adds 0.2 to the game's own. A colour table in it replaces the game's. The exposure meter, the tonemapper and the lens stay the game's.
- `Paint` is [paint](#paint) that takes over from the game's as its amount rises to 1.
- `Retro` is [retro pixels](#retro-pixels).
- `Light` is a `LookLight`. `Sun`, `Sky` and `Flare` make the sun, sky and [lens flare](#lens-flare) that many stops brighter. `SunWarmth`, from -1 to 1, turns the sun from cold blue to low orange. `Fog` adds fog density, where 0.01 is a light haze. `Clouds` adds cloud cover, and grows fair-weather clouds on a [physical sky](#clouds) that has none.

`ArtLook.Lerp(from, to, t)` gives a look part of the way between two.
A camera that draws into a picture takes its own look from `DrawsTo.Look`, and leaves out the window's; see [cameras](cameras.md).
Graphics switches still win: `Picture.Paint`, `Picture.Retro`, `Atmosphere.Clouds` and `Atmosphere.Fog` turn off those parts of a look.
A look that changes the sun's colour or brightness lights a baked scene live while it blends, and goes back to the bake a second after.

### Retro pixels

Retro pixels draw the picture in big square pixels, with fewer shades and a pattern of dots between them, as a 1990s console did.
They come with a [look](#looks) as a `RetroSettings`:

```csharp
style.Use(Looks.Natural with { Retro = new RetroSettings { PixelSize = 4f, Levels = 32, Dither = 1f } });
```

- `PixelSize` is how big each pixel is, in pixels of a 1080-pixel-tall picture, up to 32. 1 or less keeps every pixel.
- `Levels` is how many shades each of red, green and blue keeps, from 2 to 256. 0, the default, keeps them all.
- `Dither`, from 0 to 1, mixes the two shades either side of a colour in a fixed pattern, so a smooth slope shows as dots rather than bands.

The interface stays sharp over them.
They cost almost nothing, and `Picture.Retro` turns them off.
With Rendition alone, set `PictureSettings.Retro` on the frame's `Picture`, and turn it off with `RenderEffects.Retro`.

### Auto exposure

With `AutoExposure` on, the camera meters the picture and sets the brightness itself, so a scene lit much brighter or dimmer comes out about the same.
It ignores the darkest and brightest pixels, so deep shade and the sun's disc don't pull the picture one way or the other.
`Exposure` then shifts the result, in stops.

```csharp
world.Spawn(new Finish(new PostSettings
{
    AutoExposure = true,
    Exposure = -0.3f,        // a third of a stop darker than metered
    AdaptationSpeed = 2f,    // stops a second into the light; 0 means the default of 2
    Metering = new MeteringSettings
    {
        DarkSpeed = 1f,      // stops a second into the dark; 0 means the default of 1
        Darkest = -3f,       // don't brighten a scene darker than 1/8 any further
        Brightest = 2f,      // don't darken a scene brighter than 4 any further
        Centre = 0.5f,       // the middle of the screen counts more than the edges
    },
}));
```

When the scene gets brighter, the exposure follows at `AdaptationSpeed` stops a second, the way eyes adjust walking out of a cellar.
When it gets darker, it follows at `Metering.DarkSpeed`, which is slower by default, since eyes take longer to get used to the dark.
The first frame starts at the metered brightness, not from black.

Left alone, the meter makes a cave as bright as a field.
`Metering.Darkest` and `Metering.Brightest` stop that: they are limits in stops, and the camera adapts only as far as a scene at the limit.
With `Darkest = -3`, a cave darker than 1/8 comes out darker than the field, as it would to a player standing in it.
Either can be null for no limit.

`Metering.Centre`, from 0 to 1, makes the middle of the screen count for more, so what the player looks at sets the brightness rather than a dark wall at the edge.
At 0, the default, every pixel counts the same.

![The Courtyard with auto exposure counting every pixel the same on the left, and with a centre weight of 1 on the right, where the sunlit wall in the middle counts most and the picture comes out a little darker](media/exposure-centre.webp)

Screenshots and recordings step time at a fixed rate, so the same `--seed` and `--ticks` give the same exposure every run.
[`Graphics.Picture.AutoExposure`](#graphics-settings) turns it off.

![The Courtyard with a fixed exposure of +0.35 on the left, and with auto exposure and +0.3 of compensation on the right, which meters it to nearly the same brightness, with the shade open and the sunlit wall bright](media/auto-exposure.webp)

### Focus

Depth of field blurs what is nearer or further than the focus distance, as a camera lens does.

```csharp
world.Spawn(new Finish(new PostSettings
{
    Lens = new LensSettings
    {
        FocusDistance = 11f,   // metres to what should be sharp
        Aperture = 8f,         // the f-number; 0, the default, keeps everything sharp
        FocalLength = 35f,     // millimetres; 0 means 35
    },
}));
```

A smaller f-number, a longer lens or a nearer focus blurs more.
f/8 blurs gently; a portrait look wants f/1.4 to f/2.8 and a longer lens.
A cutscene's shots can [focus on someone and pull the focus](cutscenes.md#focus) to someone else.
`Lens.FocalLength` only sizes the blur: the field of view still comes from the camera, so set them to match if it matters.

A sharp thing never smears into a blurred background, and a blurred thing in front spreads past its own edge, as a branch close to the lens does.
Glass and particles take the blur of what's behind them.
A view refuses a negative `FocusDistance`, `Aperture` or `FocalLength`, and a focus distance no further than the focal length.
[`Graphics.Picture.DepthOfField`](#graphics-settings) turns it off.

![The Courtyard's window, barrel, puddle and near grass with everything sharp on the left, and through an 85 mm lens at f/2.8 focused on the window 11 m away on the right, where the window and the wall stay sharp and the grass and mud in front blur strongly](media/depth-of-field.webp)

### Tilt-shift

A tilt-shift lens keeps a band across the picture sharp and blurs above and below it.
Seen from above, a town then looks like a model on a table.

```csharp
world.Spawn(new Finish(new PostSettings
{
    Lens = new LensSettings
    {
        TiltShift = new TiltShiftSettings
        {
            Blur = 0.012f,     // the blur at the top and bottom, as a share of the picture's height; 0 is off
            Center = -0.05f,   // where the band is, from -0.5 at the bottom to 0.5 at the top
            Width = 0.18f,     // the band's height as a share of the picture's; 0 means 0.2
        },
    },
}));
```

The blur goes by height on the screen, not by depth, so it needs no focus distance.
It grows evenly from the band's edges, and what is below the band blurs as if it were in front of the focus, so it spreads over what's above it.
While it's on, it replaces the lens's focus and aperture.
A view refuses a negative blur, a centre outside -0.5 to 0.5 and a width outside 0 to under 1, with a message that names the value.
[`Graphics.Picture.DepthOfField`](#graphics-settings) turns it off too.
In the [Hamlet example](../examples/Hamlet) `T` turns it on.

![Hamlet at noon, sharp all over on the left, and with a tilt-shift on the right, where the middle of the village stays sharp and the near houses and the far hills blur, so it looks like a model](media/tilt-shift-hamlet.webp)

Not yet:

- Manual near and far ranges, as Unity's and Unreal's manual modes have: the blur always comes from the lens.
- A blur wider than 16 pixels: at 4K a strong blur stops growing at the top and bottom of the picture.
- A tilted band: the band is always level across the picture.

### Motion blur

What moves fast on screen streaks along its motion, as a film camera's open shutter blurs it.
It's on by default, with the shutter open for half of each frame, as film is shot.
Turning the camera streaks the whole picture, and a thing running past streaks over the still background beside it, while a still thing in front stays sharp.

![A thrown tennis ball in the Banners example, sharp without motion blur and streaked along its flight with it, while the post and hammock behind stay sharp](media/motion-blur-ball.webp)

```csharp
world.Spawn(new Finish(new PostSettings
{
    Lens = new LensSettings
    {
        MotionBlur = new MotionBlurSettings
        {
            ShutterAngle = 90f,   // degrees, from 0 to 360; 0, the default, means 180
            ObjectsOnly = true,   // only what moves by itself streaks, not the camera's turn
        },
    },
}));
```

A wider shutter streaks further: 360 smears a thing over all the distance it moves in a frame, 90 over a quarter for a crisper, more nervous look.
`ObjectsOnly` keeps the picture sharp while the camera turns, which some players find less tiring.
`MotionBlur.Off` turns it off for one view, such as a menu.
A cutscene's shots can [open their own shutter](cutscenes.md#motion-blur).

A streak is at most 4% of the picture's width each way, so a very fast thing doesn't smear across the whole screen.
The frame after a camera cut has no streaks, since the camera didn't move from the last shot, and a blend between two cameras keeps them.
Glass and particles take the streaks of what's behind them.
A view refuses a shutter angle outside 0 to 360.
[`Graphics.Picture.MotionBlur`](#graphics-settings) turns it off, and the Fastest and Low presets leave it off.
In the [Fox example](../examples/Fox), the `run` [script](command-line.md) runs the fox in circles; record it with `--record`, since a still `--screenshot` has no previous frame to streak from.

Not yet:

- Turning it off for one model, as Unreal's per-object setting does: every model with [motion vectors](#motion-vectors) streaks.
- Streaks on glass and particles of their own.
- A shutter that changes with the exposure: the angle stays as set, however bright the scene.

## The sky

Without a sky, the world sits in a plain grey studio.
A `Sky` on any entity gives it a gradient from the ground up through the horizon to straight up.
The sky shows behind everything, lights the scene from all around and shows in reflections.
When drawing by hand, `view.Surroundings.Sky(settings)` sets it for one frame.

```csharp
world.Spawn(new Sky(new SkySettings
{
    Zenith = new Vector3(0.18f, 0.36f, 0.85f),   // straight up
    Horizon = new Vector3(1f, 0.62f, 0.32f),
    Ground = new Vector3(0.22f, 0.2f, 0.13f),    // below the horizon
    Brightness = 0.9f,                           // 0 counts as 1
    HazeStart = 25f,                             // metres
    HazeEnd = 110f,
}));
```

Haze fades things into the sky behind them, from nothing at `HazeStart` to all sky at `HazeEnd`, so the far edge of a world melts away instead of stopping.
Leave both at zero for no haze.
`HazeColor` sets what things fade into; zero fades them into the sky behind them.
`HazeFromFocus` measures the haze from the point the camera looks at instead of from the camera.
Use it with a far-off camera, such as an isometric one, so the middle stays clear and the edges of the view fade.
`Graphics.Atmosphere.Haze` turns haze off.

With no sky set, `view.Surroundings.Background(Color.Hex("#191719").Linear)` sets the plain background colour for one frame.
Set it with a sky too, and the colour shows behind the scene while the sky still lights it.
A sky of one colour then works as an even ambient light behind a dark backdrop.
Distant things fade into the colour, not the sky, and the sun's disc, moon, stars and clouds aren't drawn behind.

![The Courtyard sky as a gradient, then as a clear sky, then the clear sky round the sun's disc](media/clear-sky.webp)

Set `Turbidity` to swap the gradient for a physical sky: sunlight scattered by the air of an Earth-like planet.
It is a deeper blue straight up and paler at the horizon, glows round the sun, turns orange and pink as the sun sets, and shows the sun as a disc:

```csharp
world.Spawn(new Sun(Direction: new Vector3(-0.75f, 0.5f, 0.42f), Color: new Vector3(7.2f, 6.7f, 5.8f)));
world.Spawn(new Sky(new SkySettings
{
    Ground = new Vector3(0.2f, 0.17f, 0.14f),
    Brightness = 1f,
    Turbidity = 2.5f,   // 1.7 is a very clear day, 10 a hazy one
}));
```

Turbidity is how hazy the air is, from 1.7 to 10; 2 to 3 is a clear day.
A hazier sky is whiter and its sunsets redder.
Zero, the default, keeps the gradient.
The physical sky follows the sun that casts shadows (or the first sun).
Its disc is as wide as `SunSize` in [`Shadows`](#shadows).
`Zenith` and `Horizon` aren't used; `Ground` still colours what is below the horizon, and `Brightness` still scales the whole sky.

The sun's light comes through the air too.
Set its colour as it looks with the sun 60° up.
Lower, it turns warmer and dimmer, orange near the horizon, and gives no light once it has set.
After sunset the sky fades to a faint deep blue, never to black.
Far surfaces fade bluer and paler with distance, as on a clear day, unless the sky has its own haze.
`Graphics.Atmosphere.AerialPerspective` turns that fade off.

The sky can change every frame, for a sunset or a turning day, at no extra wait.
[Water](#water), when set, takes over the sky.
The [Archer example](../examples/Archer) has its sun 14 degrees up for golden hour, and the [Courtyard example](../examples/Courtyard) a clear one.

![Forest just after sunrise: on the left with an older sky model, on the right with the physical sky, whose warm glow fills the mist round the low sun](media/physical-sky-forest.webp)

![Courtyard with the sun just above the horizon: on the left an older sky turns white round it; on the right the physical sky glows orange and the sunlight is warm](media/physical-sky-sunset.webp)

![Hamlet's sky brightness over a sunset, plotted: an older sky jumps every half second, while the physical sky follows the sun every frame in a smooth curve](media/sky-fast-updates.webp)

![Archer at the end of its film: on the left with the gradient sky, on the right with the physical sky](media/physical-sky-archer.webp)

### Night

Once the sun is down, a physical sky shows stars.
They fade in as the sun sinks from 2° to 12° below the horizon.
`StarRotation` turns them about the straight-up point, in radians, so a day cycle can turn them once a day.
`HideStars` leaves them out, and `Graphics.Atmosphere.Stars` turns them off.
[Clouds](#clouds) hide the stars behind them.

`Moon` puts the moon in the sky, as a direction towards it.
It is lit by the sun, so it is full opposite the sun and a crescent beside it.
It is drawn twice the real moon's size so it reads on screen.
The sky draws the moon but gives no light for it, so add a dim, bluish `Sun` aimed the same way for moonlight and shadows:

```csharp
// In Update, as the day turns. daylight, moonlight and sky are entities made in Load.
var moon = -sun;   // opposite the sun, so always full
bool night = sun.Y <= 0f;
world.Get<Sun>(daylight) = new Sun(sun, new Vector3(5.2f, 4.9f, 4.4f), CastsShadows: !night);
world.Get<Sun>(moonlight) = new Sun(moon, night ? new Vector3(0.16f, 0.21f, 0.36f) : Vector3.Zero, CastsShadows: night);
world.Get<Sky>(sky) = new Sky(new SkySettings
{
    Turbidity = 2.5f,
    Moon = moon,
    StarRotation = MathF.Tau * timeOfDay,   // 0 to 1 over a day
});
```

The moon and stars show only in the background, not in reflections, and not under a gradient sky.
The night sky is near black, so open the exposure up a few stops at night, as the [Hamlet example](../examples/Hamlet) does.

![Hamlet at twilight: on the left a flat blue gradient sky, on the right the physical sky glowing pink above the sunset](media/hamlet-twilight.webp)

![The moon and stars over Hamlet](media/night-sky.webp)

### Clouds

A physical sky has clouds: heaped cumulus, bright on the sunny side and grey underneath, with thin streaks of cirrus high above.
They drift with the wind, cast moving shadows over the ground, and change with the time of day.
A sky with a turbidity and no `Clouds` gets `CloudSettings.Fair`.
Set `Clouds` to choose the weather:

```csharp
world.Spawn(new Sky(new SkySettings
{
    Turbidity = 2.5f,
    Clouds = CloudSettings.Cloudy with { Wind = new Vector2(20f, 5f) },
}));
```

| Weather | What it looks like |
|---|---|
| `CloudSettings.Clear` | No clouds |
| `CloudSettings.Fair` | Scattered cumulus over about a third of the sky and a little cirrus. The default |
| `CloudSettings.Cloudy` | Broken cloud over more than half the sky, so the sun comes and goes |
| `CloudSettings.Overcast` | A low, thick deck that hides the sun and turns the light grey and soft |

Each is a `CloudSettings` you can change with `with`:

| Setting | What it does |
|---|---|
| `Coverage` | How much of the sky the cumulus covers, from 0 to 1. Past about 0.85 they merge into a deck |
| `Density` | How thick they are inside, from 0 to 4. 1 (or 0) is fair-weather cumulus; more is darker underneath, less is wispy |
| `Altitude` | Their base above y 0, in metres, up to 8000. 0 means 1500 |
| `Thickness` | How deep the layer is, in metres, from 200 to 4000. 0 means 1600 |
| `Wind` | How fast and which way they drift, in metres a second along x and z |
| `Cirrus` | The high streaks, from 0 for none to 1 for a sky full of them |

A gradient sky or a [photographed one](#a-photographed-sky) has no clouds.
Cloud shadows drift over the ground, the water and the [volumetric fog](#volumetric-fog), and an overcast sky turns the light under it grey.
A cloud over the sun dims its [lens flare](#lens-flare).
With Rendition alone, set `Clouds` on the frame's `Weather`; `FrameView.Time` moves them with the wind.

![Hamlet at noon, without and with clouds, labelled](media/clouds-noon.webp)

![Hamlet at sunset, without and with clouds, labelled](media/clouds-sunset.webp)

At night the moon lights the clouds, when a light is aimed at it as [above](#night):

![Hamlet's night sky, without and with clouds, labelled](media/clouds-night.webp)

At `High` and `Ultra` the clouds are drawn as volumes, lit from inside, with bright edges and dark bellies.
`Low` and `Medium` turn `Graphics.Atmosphere.VolumetricClouds` off and draw the same clouds as a flat layer painted on the sky, which is much cheaper.
`Graphics.Atmosphere.Clouds` turns them off, and `Graphics.Atmosphere.CloudShadows` turns off their shadows.
A fast camera turn can soften their edges for a moment.

![Hamlet at noon with the flat layer at Medium and the volumetric clouds at High, labelled](media/clouds-tiers.webp)

### A photographed sky

A photographed sky, or HDRI, puts a real place round the scene.
Put an equirectangular Radiance `.hdr` in the content folder, load it once with `content.Sky`, and set it as the sky's `Image`.
It shows behind the scene and lights it like any other sky.

```csharp
SkyImage meadow = content.Sky("skies/meadow.hdr");   // in Load

world.Spawn(new Sun(meadow.SunDirectionAt(0.6f), new Vector3(4f)));
world.Spawn(new Sky(new SkySettings { Image = meadow, Rotation = 0.6f, Exposure = -0.5f }));
```

`Rotation` turns the picture about the straight-up point, in radians, counterclockwise seen from above.
`Exposure` brightens or darkens it in stops, from -20 to 20, on top of `Brightness`.

The cooker finds the sun in the picture and keeps it as a small bright disc.
Like the physical sky, the picture gives no light for its sun, so aim a `Sun` at `SunDirection`, or at `SunDirectionAt(rotation)` once the picture is turned, so the shadows match.
`HasSun` is false for an overcast picture.

With an `Image` set, `Turbidity`, the moon and the stars aren't used.
A 2k picture is plenty.
Changing to another picture waits for the GPU, so load and set skies up front; changing `Rotation` or `Exposure` is cheap.

The cook compresses the picture to BC6H, which takes an eighth of the memory and disk that half floats do: about half a megabyte a sky instead of four.
Smooth skies come out the same to the eye.
If a picture with sharp, bright detail shows blocks, keep it as half floats with `"compressTextures": false` in its sidecar, `skies/meadow.hdr.cook.json`, or in a rule's `"sky"` settings.

The lineup in the [Courtyard example](../examples/Courtyard#the-lineup) stands under Poly Haven's Meadow 2:

![The rusty metal in the lineup: on the left under the gradient sky, on the right under the Meadow 2 HDRI, where the metal shows the blue sky above and the green meadow below](media/hdri-sky-lineup.webp)

### Fog

Fog is air you can see.
It thickens towards the ground, so the far side of a yard sits back in it while the near ground stays crisp.
Set it on the sky:

```csharp
world.Spawn(new Sky(new SkySettings
{
    Turbidity = 2.5f,
    Fog = new FogSettings(Density: 0.004f, Height: 0f, Falloff: 0.15f, SunScatter: 0.6f),
}));
```

![The Courtyard with Graphics.Atmosphere.Fog off, and with fog of density 0.004 and falloff 0.15](media/fog.webp)

| `FogSettings` | What it does |
| --- | --- |
| `Density` | How much light the air takes per metre at `Height`. 0.004 hides about a third of what is 100 m away. 0, the default, is clear air |
| `Height` | The height where the fog has its `Density`. Below it the fog thickens, above it thins |
| `Falloff` | How fast it thins with height. 0 is fog of one density at every height |
| `SunScatter` | How much the fog glows looking towards the sun. 0 gives no glow |
| `Scattering` | How much the fog blurs what's seen through it, from 0, the default, to 1. See [scattering](#scattering) |

Fog takes its colour from the sky behind what it hides.
Lit surfaces, glass and particles all sit in the same fog.
Haze and fog work side by side: haze hides the edge of a world, and fog gives depth inside it.
Probes capture clear air, so changing the fog is cheap.
`Graphics.Atmosphere.Fog` turns it off.

#### Scattering

Light in real fog bounces many times on its way to the eye, so far things go soft and lamps glow wide into the air.
Plain fog only dims and tints what's far away, and leaves its edges sharp.
Set `Scattering` to blur it as well:

```csharp
Fog = new FogSettings(Density: 0.03f) { Scattering = 0.7f },
```

![The Alley in thick fog of density 0.03, with Scattering 0 and with Scattering 1: on the right the far windows and signs soften and glow](media/fog-scattering.webp)

Each pixel blurs by how much fog lies in front of it, so what stands close stays sharp and doesn't smear into the fog behind it.
The blur moves light about without adding any, so an even wall keeps its brightness.
It works with plain fog, [volumetric fog](#volumetric-fog) and [fog volumes](#fog-volumes), in split screens and in the [pictures cameras draw](cameras.md).
The thicker the fog, the more it shows: in thin fog it's hardly there.

It costs a few passes over the picture, 0.17 ms in the Forest at 1920 by 1080 on a fast desktop GPU, and nothing while `Scattering` is 0.
`Graphics.Atmosphere.FogScattering` turns it off, as the `Low` preset does.

It has some limits:

- Only what's on screen scatters, so a lamp just outside the picture gives no glow.
- Haze, the air of a physical sky, clouds and water don't blur what's behind them.
- Glass and particles blur by the fog in front of the solid surface behind them, so a pane close to the camera goes soft against a far background.
- A very bright light's glow is held back, so it doesn't flicker as it moves.

#### Volumetric fog

Near the camera, the fog is lit by the light that really reaches it.
Sunlight falls through it in shafts beside the shadows of walls and leaves, and point and spot lights glow in it with soft halos.
It is on by default and needs only a fog with some density, or a [fog volume](#fog-volumes).
Two more settings tune it:

```csharp
Fog = new FogSettings(Density: 0.004f, Height: 0f, Falloff: 0.15f, SunScatter: 0.6f)
{
    VolumetricDistance = 48f,
    Anisotropy = 0.6f,
},
```

![Plain fog on the left, volumetric on the right: above, the Courtyard's tree against the sun, with the fog raised to 0.02; below, the Crypt's torches in its own faint fog of 0.008](media/volumetric-fog.webp)

`VolumetricDistance` is how far from the camera, in metres, the fog is lit this way, 48 by default.
Past it the plain fog carries on.
`Anisotropy`, from -0.9 to 0.9 and 0.6 by default, is which way the air scatters light: higher makes the air glow most when looking towards a light, as real haze does.

`PointLight` and `SpotLight` take a `Volumetric` strength: 1 (the default) is realistic, 0 leaves the light out of the fog, and more makes its halo stronger.
The Crypt's torches set `Volumetric = 2f`, so their halos read without thick air.
A light's halo is cut by its own shadow, so a lantern's beam shows as a cone.
With soft shadows and fog cells up to eight pixels wide, point and spot lights use four shadow samples per cell to soften the edges of shafts.
Larger cells use one sample.
Where [light probes](#bounced-light) cover the fog, mist in a closed room stays dark instead of glowing with the sky.

![The Forest at sunrise without and with the volumetric fog: on the right, the trees across the clearing cut the low sun into shafts through the mist](media/forest-shafts.webp)

The Forest example's V key switches the volumetric fog, so you can see the shafts come and go.

A light that moves or switches on takes a few frames to settle in the fog.
Under water, the fog grid holds the water's [shafts of light](#water) instead.
`Graphics.Atmosphere.VolumetricFog` turns it off and leaves the plain fog.

#### Fog volumes

A `FogVolume` entity fills a shape with fog of its own: mist pooled in a cellar, steam over a pool, or the haze a lamp's beam lights up.
The sun and lights shine through it and cast shadows in it.
The shape is one of four unit shapes, moved, turned and sized by the entity's `Transform`:

| `FogShape` | Before the transform |
| --- | --- |
| `Box` | From −0.5 to 0.5 on each axis |
| `Ellipsoid` | A sphere of radius 0.5 |
| `Cylinder` | Along Y, radius 0.5, from y −0.5 to 0.5 |
| `Cone` | Its tip at y 0.5 and a base of radius 0.5 at y −0.5 |

```csharp
// Mist a metre deep over a cellar floor ten metres by eight.
var mist = new FogVolumeSettings(0.4f) { Noise = 0.5f, Wind = new Vector3(0.2f, 0f, 0f) };
world.Spawn(
    new Transform(new Vector3(0f, 0.5f, 0f), Quaternion.Identity, new Vector3(10f, 1f, 8f)),
    new FogVolume(FogShape.Box, mist));
```

| `FogVolumeSettings` | Default | What it does |
| --- | --- | --- |
| `Density` | | How much light the fog stops per metre. 0.05 is a thin haze; at 0.5 you can barely see across a room |
| `Color` | white | The colour the fog scatters light in, each channel from 0 to 1 |
| `EdgeFade` | 0.25 | How far in from the surface the fog thickens to full, from 0 (a hard edge) to 1 (thickest only at the centre) |
| `Noise` | 0 | How much noise breaks the fog into patches, from 0 to 1 |
| `NoiseSize` | 2 | How big the patches are, in metres |
| `Wind` | 0 | How fast the patches drift, in metres per second |

Overlapping fog adds up.
When drawing by hand, `view.Effects.FogVolume(key, shape, transform, settings)` places one for a frame, with a key that names the volume.
A `FogVolume` entity's key is its entity id, so use a negative key for one drawn by hand.

Fog volumes need no scene fog, but they live in the volumetric fog, so:

- They show only out to `FogSettings.VolumetricDistance`.
- Their edges are only as sharp as the fog grid's cells, so give mist some depth.
- They don't show in light probes.
- A frame holds at most 64.

`Graphics.Atmosphere.FogVolumes` turns them off on their own, and `Graphics.Atmosphere.VolumetricFog` turns them off with the rest of the volumetric fog.

![The Crypt without and with its floor mist: on the right, a box-shaped fog volume lies over the floor, lit by the torches](media/crypt-mist.webp)

The Crypt example lays a cold mist over its floor with one box volume, and its V key switches the mist off.

### The grid's cost

The volumetric fog is worked out in a grid of cells: one for every 8 by 8 pixels and 64 deep by default.
`Graphics.Atmosphere.VolumetricFogCellSize` and `VolumetricFogSlices` change it.
Halving the cell size gives four times the cells; doubling the slices gives twice as many.
At 1600 by 900:

| Cell size | Slices | Memory | Used by |
|---|---|---|---|
| 16 | 32 | 4.4 MB | A slow GPU that still wants shafts |
| 8 | 64 | 35 MB | The default and `High` |
| 8 | 128 | 69 MB | `Ultra` |
| 4 | 64 | 138 MB | Close-ups where thin shafts matter |

A shorter `FogSettings.VolumetricDistance` is the other lever: it puts the same slices into less depth, sharpening the fog near the camera for free.

## Water

An `Underwater` entity puts the camera underwater, with light absorbed by depth, moving caustics (the rippling light patterns) on sunlit surfaces, and shafts of light:

```csharp
world.Spawn(new Underwater(new UnderwaterSettings
{
    Absorption = new Vector3(0.045f, 0.024f, 0.018f),   // per metre; red should be largest
    ShallowColor = new Vector3(0.11f, 0.42f, 0.55f),
    DeepColor = new Vector3(0.01f, 0.09f, 0.17f),
    SurfaceHeight = 30f,
    CausticStrength = 2.2f,
    CausticScale = 0.11f,
    ShaftStrength = 0.11f,
    ShaftDistance = 55f,
}));
```

When several entities have one, the newest wins.
When drawing by hand, `view.Surroundings.Water(settings)` puts one frame underwater.
An `Absorption` of zero means no water.

Red is absorbed first, so colours fade towards blue and green with distance.
A higher red absorption turns orange coral brown a few metres off; the [Reef example](../examples/Reef) keeps it at 0.045 so its coral stays warm across the view.

The shafts are the sun's light coming down through the water, brightest looking towards the sun.
They reach out to `ShaftDistance`, and the sun's shadow cuts them, so a ledge overhead leaves dark water under it.
They are drawn in the [volumetric fog's](#volumetric-fog) grid, so they need `Graphics.Atmosphere.VolumetricFog`.
With it off, as in the `Low` and `Medium` presets, the water keeps its colour and caustics but has no shafts.
`Graphics.Atmosphere.Underwater` turns the water off.

![The Reef's shafts of light, drawn two ways that look the same: marched per pixel on the left, and in the volumetric fog's grid on the right](media/reef-shafts.webp)

## Puddles

A `Puddles` entity lets water stand in the low places of the ground, with no mesh for the water.
It takes the water's height in metres and, optionally, how far above it the ground is damp, 8 cm unless given:

```csharp
world.Spawn(new Puddles(-0.045f));              // water at 4.5 cm below 0, damp for 8 cm above it
world.Spawn(new Puddles(0.2f, Band: 0.03f));    // higher water and a narrower damp band
```

When several entities have one, the newest wins.
Set `new Puddles(0f) { Rain = 0.8f }` to bend reflections in expanding rings.
Rain controls the strength from zero (the default) to one.
The shader generates impacts across standing water independently of particles and shelter.
When drawing by hand, pass the strength as a third argument or omit it for calm weather.
`view.Surroundings.Puddles(level, band)` sets the level for one frame.

![The Courtyard puddle: on the left a flat grey sheet, on the right dark silty water at the level that mirrors the flagstones, the grass and the wall behind it](media/puddles-before-after.webp)

Only materials that ask for it get wet: a model rule with `"puddles": true`, or a `Surface` with `Features = SurfaceFeatures.Puddles`.
The material's height map sinks each pixel, so the mortar between flagstones and the hollows in mud fill before the tops.
A pixel below the level becomes water that mirrors the sky and what stands round it, with small ripples that drift.
Shallow water shows the ground under it; deeper water turns dark brown, like silty water.
Above the level, the ground is damp: darker and smoother at the waterline, fading to dry at the top of the band.
A band of 0 leaves only the water.

The damp band is measured up from the water.
Where the ground sits only a few centimetres above the water, a wide band darkens all of it, so give a band a little less than the ground's height above the water.

[`Graphics.Surfaces.Puddles`](#graphics-settings) turns puddles off.
The Courtyard has water 4.5 cm below the yard and a band of 3.5 cm.

## Wind

A `Wind` entity sets a breeze that bends grass and leaves.
It takes the direction, the strength and, optionally, how gusty it is, from 0 (steady) to 1 (gusty), 0.5 unless given:

```csharp
world.Spawn(new Wind(new Vector3(0.6f, 0f, -0.3f), 0.35f));      // a fresh breeze, gusty by half
world.Spawn(new Wind(Vector3.UnitX, 0.1f, Gustiness: 0f));      // a light, steady air from the west
```

The strength is how far, in metres, it leans the tip of a blade of grass 1 m tall.
Only the horizontal part of the direction counts, so it needs some x or z.
When several entities have one, the newest wins, and with none the air is calm.
When drawing by hand, `view.Surroundings.Wind(direction, strength, gustiness)` sets it for one frame.

![The Courtyard's grass in a calm, standing straight, and in a breeze of 0.35 on the same tick, leaning to the right](media/wind-before-after.webp)

Only materials that ask for it move: a model rule with `"wind": true`, or a `Surface` with `Wind = 1`.
A rule can give a share of the lean instead, such as `"wind": { "sway": 0.08 }`, for something stiffer than grass, such as ivy or a tree's crown.
The foot of each part stays put and the tip bends most, and leaves flutter a little on top.
Shadows sway too.

Each part that sways must be a separate part in the model, standing on its own foot, since the lowest point of the part stays still.
A copy can be moved, scaled or turned about the vertical, but one tipped over sways from the wrong height.

Wind works underwater too.
The [Reef](../examples/Reef) rocks its seagrass with the swell by changing its wind each tick:

```csharp
float surge = MathF.Sin(seconds * MathF.Tau / 7f);
world.Get<Wind>(wind) = new Wind(surgeDirection * MathF.Sign(surge), 0.45f * MathF.Abs(surge), Gustiness: 0.3f);
```

[`Graphics.Surfaces.Wind`](#graphics-settings) turns it off.
The Courtyard blows a breeze of 0.35 across its grass, with a share of 0.08 for the ivy and 0.4 for the tree's crown.
The [Archer](../examples/Archer)'s clearing has a breeze of 0.25, taken whole by its grass and flowers, by half by its ferns and nettles and by 0.06 by its firs.

## Grass

A `Grass` component next to a `Model` grows a field of grass blades over the model's top surface.
It suits ground such as terrain chunks, where modelling every blade would be far too many triangles.
The blades are made on the GPU each frame, so they cost no memory and no CPU time:

```csharp
world.Spawn(Transform.Identity, new Model(ground), new Grass());          // the default meadow, all over
world.Spawn(Transform.Identity, new Model(ground), new Grass(new GrassSettings
{
    BaseColor = new Vector3(0.08f, 0.1f, 0.03f),
    TipColor = new Vector3(0.45f, 0.4f, 0.12f),                           // dry, late-summer tips
    Height = 0.7f,
    Bend = 0.5f,
}));
```

| `GrassSettings` | What it does |
| --- | --- |
| `BaseColor`, `TipColor` | The colour at the root and at the tip |
| `Height`, `HeightVariation` | How tall the blades are, in metres, and how much that varies |
| `Width` | The width at the root |
| `Density` | How thick the blades stand, from 0 to 1, where 1 is about 64 blades a square metre near the camera |
| `Bend` | How far the tips droop |
| `Translucency` | How much sunlight shines through a blade from behind |
| `Sway` | How far the [wind](#wind) sways them |
| `ClumpSize` | How wide a clump is |

Blades grow in clumps that lean the same way, so a field reads as tufts rather than an even carpet.
Thin grass grows as separate tufts with bare earth between, and with the sun low ahead the grass glows.
A look out of range, such as a height over 2 metres, is refused with a message that names it.

A `GrassMap` says where the grass grows.
It is a texture laid flat over the model from above, from `Min` to `Max` in x and z in the model's own space.
Its `Channel` says how thick the grass stands, from 0 (bare) to 1 (full density), and nothing grows outside the map.
The [Terrain example](../examples/Terrain) passes each chunk's splat map, whose red channel says how grassy the ground is:

```csharp
float texel = ChunkSize / (SplatSize - 1f);
var origin = new Vector2(chunkX, chunkZ) * ChunkSize;
var grass = new Grass { Density = new GrassMap(splat, origin - new Vector2(texel / 2f), origin + new Vector2(ChunkSize + texel / 2f)) };
world.Spawn(Transform.Identity, new Model(chunkMesh), grass);
```

The blades stand on a grid fixed to the world, so they never crawl as the camera moves.
Every blade grows near the camera, and fewer and wider ones further out, to 160 metres, fading away rather than popping.
They sway in the wind and cast shadows near the camera.

![Terrain's bare hillside from the default camera: on the left single blades sprinkled like confetti, on the right tufts with bare earth between](media/grass-tufts.webp)

![Terrain's valley from low over the road: on the left flat bright blades, on the right darker roots, varied clumps and finer grass carried further up the hill](media/grass-field.webp)

`Graphics.Surfaces.Grass` turns it off, leaving the ground bare.
`Graphics.Drawing.GrassDetail`, from 0.25 to 2, scales how far the grass reaches.
When drawing by hand, `ModelOptions.Grass` does the same as the component, and with Rendition alone `FrameExtras.Grass` takes a `GrassDraw` for each ground draw.

Grass can't yet:

- Be pushed aside by things standing in it, unless the density map leaves a gap there.
- Grow under overhangs or on walls: the blades follow the ground as seen from straight above.
- Show in reflections, light probes or bakes, which see the bare ground.
- Cast shadows far from the camera.
- Skip blades hidden behind hills: they are still grown and drawn.
- Have more than eight looks in a frame. Past a set number of blades at each level of detail, blades go missing.

## Decals

A `Decal` entity lays a material onto whatever is already drawn inside a box: damp rising up a wall, a stain on a floor, rust running down from a bolt.
The box is the cube from −0.5 to 0.5 that the entity's `Transform` places, turns and sizes.
The material is projected along the box's −Y, so its +Y should point out of the surface.
The material's U runs along the box's X and its V against its Z.
A material graph is the usual material, loaded with `content.Surface`:

```csharp
Surface damp = content.Surface("materials/grime.material.cs");

// A metre wide, half a metre high, on a wall that faces +Z. Its +Y looks out of the wall,
// and its +Z points down, so V is 0 at the bottom edge.
var box = new Transform(
    new Vector3(2f, 0.6f, -3.98f),
    Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f),
    new Vector3(1f, 0.2f, 0.5f));

world.Spawn(box, new Decal(damp));
```

When drawing by hand, `view.Effects.Decal(key, box.Matrix, damp)` lays it for one frame, with a key of your own.

The material's opacity fades the decal.
Where it shows, the decal blends its colour over the surface, takes over its roughness, and lays its bumps over the surface's own, so a brick wall's mortar still shows through the damp.
It fades where the surface turns away from the box's +Y, so a box over a corner stains the wall and not the floor, and near both ends of the box's depth.

`DecalBlend` sets how much of each part goes on, each from 0 to 1:

| Field | Default | What it does |
| --- | --- | --- |
| `Color` | 1 | How much of the decal's colour covers the surface's |
| `Normal` | 1 | How much of its bumps are laid on. 0 keeps the surface's bumps alone |
| `Roughness` | 1 | How far the surface's roughness moves to the decal's. A wet stain is smoother, a dusty one rougher |
| `AngleFade` | 0.5 | How far the surface can turn away from the box's +Y before the decal fades. At 0.5 it fades from about 41° and is gone at 60°; at 0 it lasts until the surface is side-on |

```csharp
// Darkens the bricks but keeps them their own roughness.
world.Spawn(box, new Decal(soot, new DecalBlend { Roughness = 0f }));
```

A surface's `Color` tints the decal, so `damp with { Color = new Vector3(0.6f) }` lays the same stain darker.
Make such surfaces once in `Load` rather than every frame.

Animated characters never take decals, so a character walking through a stain doesn't wear it.
Any surface can opt out with `Features = SurfaceFeatures.NoDecals`, such as a crate set down in a stain; a cooked model's material takes `"noDecals": true` in its rule.

![Two crates in one tall stain decal: the left one takes decals, so the stain covers its lid too; the right one has NoDecals, so its lid keeps its wood colour while the floor round it is stained](media/decal-opt-out.webp)

[`Graphics.Surfaces.Decals`](#graphics-settings) turns them all off.
The Courtyard lays its damp, the dirty water under its sill, the rust under its anchor plates and the gravel kicked off its path as decals, and D turns them off and on.

![The foot of the Courtyard's brick wall under the window. On the left the damp is a faint flat patch. On the right it is a decal that darkens the bricks and the mortar above the plinth and fades upward in streaks, while the bricks' edges still show through](media/decals.webp)

The frame throws with a message if it has more than 256 decals, a key used twice, a box squashed flat, a `DecalBlend` value outside 0 to 1, or a surface with a [surface shader](#surface-shaders).
A `Decal` entity's key is its entity id, so use a negative key for one drawn by hand.

Decals can't yet:

- Combine bumps and roughness where two overlap: the later one's replace the earlier one's, though both colours show.
- Change how metallic a surface is or make it glow.
- Use a material's detail textures, height map or world variation.
- Show in reflection probes or tint bounced light.

## Fading with distance

Grass, flowers and small stones can fade out with distance, so a field thins out instead of ending in a line.
Give a `Surface` a `FadeDistance`, from where the fade starts to where nothing is left, in metres from the camera:

```csharp
var grass = new Surface { Color = new Vector3(0.4f, 0.6f, 0.2f), Foliage = new Foliage(), FadeDistance = new DistanceFade(50f, 60f) };
```

A draw can have a fade of its own, which wins over its surfaces' fades:

```csharp
world.Add(entity, new Model(tuft, Fade: new DistanceFade(50f, 60f)));
view.Model(key, tuft, transform, new ModelOptions { Fade = new DistanceFade(50f, 60f) });  // the same drawn by hand
```

A fade that starts and ends at the same distance is a hard cut.
Each part of a model fades by the distance to its middle, and past the end it isn't drawn at all, which saves its time.
Its shadow fades with it.
A cooked model's materials have no fade of their own yet, so give its draw one.

A draw can also fade by hand, wherever it is, such as something fading out as it's removed or fading in as it appears.
Its `Opacity` says how much of it shows, from 0, gone, to 1, whole:

```csharp
world.Get<Model>(entity) = world.Get<Model>(entity) with { Opacity = 0.4f };
view.Model(key, model, transform, new ModelOptions { Opacity = 0.4f });  // the same drawn by hand
```

It drops pixels in the same pattern as a fade with distance, and a model with both shows the two multiplied.
Its shadow fades with it, glass scales its own opacity instead, and at 0 the model isn't drawn at all.
Null, the default, shows it whole.
An opacity outside 0 to 1 is refused with a message saying why.

Models also switch to [simpler versions](#graphics-settings) with distance, and that switch fades rather than pops.

Glass can fade where it meets what's behind it.
`SoftEdge` is how far behind the glass, in metres, the scene must be for the glass to show fully, so water fades softly where it meets the shore.
It suits water and fog cards; leave it at 0, the default, for a window:

```csharp
var water = new Surface { Color = new Vector3(0.35f, 0.55f, 0.6f), Roughness = 0.05f, Opacity = 0.3f, Ior = 1.33f, SoftEdge = 0.2f };
```

![The Glass example's pool where a stone runs into it: on the left with no soft edge, a hard line where the stone leaves the water; on the right with a soft edge of 0.2 m, the water fading out towards the stone](media/soft-edge-before-after.webp)

[`Graphics.Drawing.Fades`](#graphics-settings) turns all of these off, and an opacity then becomes a hard cut at 0.5.

## Occlusion culling

A camera in a corridor faces the rooms behind the walls too, and culling by the camera's view alone draws them all.
Occlusion culling leaves out the models that are wholly hidden behind what the camera saw a moment ago, so a dungeon, a town or an interior draws about what is on screen.
It is on by default and needs nothing from the game: no occluder meshes to mark and nothing to bake.

Every frame the renderer keeps a small copy of the depth the camera drew, 128 by 72 cells with the farthest depth in each.
It comes back from the GPU two or three frames later, is moved to where the camera is now, and a model that lies behind it in every cell it covers is skipped.
The test goes by the ball round each part of a model first and then by the box round it, which fits a wall, a floor or a beam far closer.
Wherever the moved copy leaves doubt, such as the part of the screen a turn just brought into view, nothing is hidden, so a fast turn shows no models popping in.

[`Graphics.Drawing.OcclusionCulling`](#graphics-settings) turns it off, and `Drawing.Culling` off turns it off too.
The [profile](profiling.md) counts what it left out as "hidden behind other things".

It saves the most where many detailed models sit behind walls.
A scene of a few hundred simple models gains little, since drawing them was cheap already.

### Seeing what is hidden

`--debug-view hidden` draws an orange outline round every model occlusion culling left out, through the walls that hide it.
The outline is the box the model was tested by, or a box round its ball when it has none, so it also shows how loosely a model is fitted.
From code, set [`Graphics.DebugView`](#the-debug-view-from-a-game) to `DebugView.Hidden`, which a game can put on a key.
It shows nothing while occlusion culling is off.
A screenshot or a recording taken with the view does leave the hidden models out, so the picture shows what the outlines say.

![The Gallery from above with orange outlines on its roof round the benches, plinths and lamps that the roof and walls hide](media/occlusion-hidden-view.webp)

Not yet:

- Only the window's camera is occlusion-culled. Shadow maps, mirrors, picture cameras, a split screen's second camera and the overhead capture draw what their own view holds.
- A camera with no perspective hides nothing, and costs nothing for it: its depth isn't copied.
- A screenshot, a recording and `Renderer.Capture` hide nothing, so they never depend on the frames before them.
  They do hide things while [`--debug-view hidden`](#seeing-what-is-hidden) is on.
- Something that stops hiding without the camera moving, such as a door swinging open, can leave what is behind it undrawn for the two or three frames the depth takes to come back. A [cut](transitions.md) starts over at once.
- The test is by the box round each part of a model, so a model is never partly drawn, and a long model that turns a corner is drawn while any of its box shows. A model with a skeleton, and one that swims or sways in the wind, is tested by its ball alone, which is looser.
- A gap thinner than a pixel, such as a doorway seen edge-on, can show a sliver of something that was left out, for a frame.
- Placed copies, grass and particles aren't tested.
- A model drawn `AlwaysDrawn` is never left out.
- The test runs on the CPU, one model at a time. It moves to the GPU with GPU-driven drawing.

## Visibility ranges

A crowded scene pays for every pebble, however little of the screen it covers.
A visibility range says how far away one model is still worth drawing, so small things stop costing anything once nobody would miss them:

```csharp
var range = new VisibilityRange { SmallestPixels = 6f, Shadows = new DistanceFade(22f, 30f) };
world.Add(entity, new Model(pebble, Range: range));
view.Model(key, pebble, transform, new ModelOptions { Range = range });  // the same drawn by hand
```

| Part | What it does |
| --- | --- |
| `SmallestPixels` | The fewest pixels across the model must cover to be drawn, in place of the frame's [`Drawing.SmallestPixels`](#graphics-settings). It dithers away over the last quarter above that size, so it doesn't pop, and its shadow goes with it |
| `Shadows` | Fades the model's shadow out between two distances from the camera, while the model itself stays. A small prop's shadow is lost in the grass long before the prop is |
| `GivesWay`, `StandsIn`, `SwapFrom` | Swap the parts of a far-off place for one [merged model](#merged-models) |
| `LevelIn`, `LevelOut` | Set by Super on each of a model's [own simpler levels](#your-own-simpler-models), to cross-fade one into the next. Leave them out of your own ranges |

Every part may be left out, and a model without a range is drawn as before.
A size in pixels follows the picture, so the same prop is drawn from further away in a larger window or through a longer lens, and you don't work out a distance for each size of prop.
Use a [`Fade`](#fading-with-distance) when you want a fixed distance instead; a model can have both.
A model with [`AlwaysDrawn`](cameras.md#what-each-camera-draws) is never left out for its size.
A range that can't be used, such as a negative size, is refused with a message saying why.

A model that's left out costs nothing in any view: not in the camera's, the shadow maps' or a mirror's.
[`--profile`](profiling.md) counts them in its `Left out` line.

[`Graphics.Drawing.VisibilityRanges`](#graphics-settings) turns `SmallestPixels` and `Shadows` off, to see what they save.

The `Vista` example scatters 50,000 small props over a field, each with the range above.
At 1280×720 on an RTX 4060 Ti, with the ranges and its merged towns on, the camera draws 89,000 triangles in place of 470,000 and the shadow maps 437,000 in place of 2,381,000.
The GPU's frame goes from 11.2 ms to 7.1 ms, and the whole frame from 71 ms to 54 ms.

Not yet:

- Only models have ranges. Sprites, particles and lights don't.
- A range belongs to a draw, so a cooked model can't carry one of its own in its sidecar.
- `Shadows` is measured from the camera whichever light casts the shadow.
- A model left out is still walked by the game's draw step, so 50,000 entities cost CPU time before any of them is dropped.

## Merged models

A far-off town is hundreds of models, each a draw, each too far away to tell apart.
`content.Models.Merged` joins models into one mesh with one material, to draw in place of them from far away:

```csharp
var parts = new List<MergedPart>();
foreach (var house in houses)
{
    parts.Add(new MergedPart(houseModel, house.Transform, house.Tint));
}

ModelRef merged = content.Models.Merged(parts, new MergeOptions { Divisions = 6 });
```

Each part is a cooked model or a mesh made with `content.Mesh`, with where it stands and an optional tint.
The merged mesh keeps each part's colour, and a textured cooked model gives its texture's average colour.
`MergeOptions.Divisions` is how many grid cells span each part's longest side when its triangles are thinned: 12 by default, fewer for a rougher and cheaper shape, and 0 to keep every triangle.
`MergeOptions.Roughness` is the roughness of the whole merged surface, 0.8 by default.
The mesh is built while content loads, off the main thread, like any other model.

Then give the parts and the merged model the same swap, so one fades into the other:

```csharp
var swap = new DistanceFade(230f, 290f);
foreach (var part in parts)
{
    world.Spawn(part.Transform, new Model(part.Model, part.Tint, Range: new VisibilityRange { GivesWay = swap, SwapFrom = middle }));
}

world.Spawn(Transform.Identity, new Model(merged, Range: new VisibilityRange { StandsIn = swap, SwapFrom = middle }));
```

A part with `GivesWay` fades out between the two distances, and the model with `StandsIn` fades in over the same ones.
The two keep opposite pixels of the same dither, so every pixel is drawn by one or the other and the place never thins out or doubles up on the way.
`SwapFrom` is where the swap is measured from: the middle of the place, given to every part and the stand-in alike, so a whole town swaps together however wide it is.
Without it each draw measures from its own middle, which suits a place small enough not to matter.
Past the swap the parts aren't drawn at all, and before it the stand-in isn't.

[`Graphics.Drawing.MergedModels`](#graphics-settings) turns the swap off: the parts are drawn at any distance and the stand-ins never.

The `Vista` example rings its field with ten towns of 392 models each, and each is one merged mesh until the camera flies into it.

![The Vista example: a field of 50,000 small props thinning out with distance, with three merged towns on the horizon](media/vista.webp)

Not yet:

- No texture atlas. The merged mesh keeps colour only, so the parts' textures, roughness, metal and glow are lost.
- Glass and cut-out surfaces are left out of the mesh.
- A mesh made in code gives its surface's colour, not its `ColorTexture`. Use the part's `Tint` for that.
- A skinned model merges in its bind pose.
- The built-in shapes and dynamic meshes can't be merged.
- A merged model can't be drawn [static](views.md#static-draws), so it takes no baked lighting.
- Nothing picks the places to merge for you. The game chooses the parts and the swap distance.
- Merging happens when the game loads, not in the cook, so it's paid on every start.

## Your own simpler models

Super makes [simpler versions](#graphics-settings) of every model by thinning its triangles, and for most props that's all you need.
A character, a tree or a building can look better far away as a model an artist made for that distance: a tree with card leaves, a house with its windows painted on.
`Levels` gives a model those, each with the distances it swaps in over:

```csharp
var levels = new ModelLevel[]
{
    new(content.Model("models/oak-medium.glb"), new DistanceFade(40f, 50f)),
    new(content.Model("models/oak-far.glb"), new DistanceFade(120f, 140f)),
};
world.Add(entity, new Model(oak, Levels: levels));
view.Model(key, oak, transform, new ModelOptions { Levels = levels });  // the same drawn by hand
```

Up close the oak is drawn as itself.
Between 40 and 50 metres it cross-fades into the medium model, and between 120 and 140 into the far one, which it stays as from there on.
The two models keep opposite pixels of the same dither, like a [merged model's swap](#merged-models), so the tree never thins out or doubles up on the way.
Each level is still thinned into simpler versions of its own as it gets further away, and it's culled, lit and casts shadows like any model.
The distance is measured from where the model stands, or from the range's `SwapFrom` when it has one, so a level isn't picked by its size on screen.

Every level after the first must swap in after the one before has finished, and a problem with the levels is refused with a message saying which.
The levels go in order from the nearest, and the model you draw is the nearest of all.
`Color`, `Texture`, `Fade` and the rest of the draw's options apply to every level.
`Meshes` applies only to the model you draw: the simpler levels are drawn whole.

[`Graphics.Drawing.SimplerModels`](#graphics-settings) turns the levels off too, so the model is drawn as itself at any distance.
[`--profile`](profiling.md#reading-it) lists each level as its own model, with how many copies of it were drawn.

Not yet:

- A cooked model can't name its levels in its sidecar, so the game gives them on each draw.
- A model with levels can't also be [static](views.md#static-draws), posed, grow [grass](#grass), or swap with a [merged model](#merged-models).
- The [GPU's placed models](#placed-models) don't take levels.
- The levels swap by distance alone, not by size on screen, so a longer lens doesn't hold the near model for longer.

## Motion vectors

Anti-aliasing blends each pixel with where its surface was last frame.
To do that, every model draw records how far it moved on screen: its own movement, its animation, the sway of grass, as well as the camera's.
So a swinging lantern or a running character keeps its edge instead of leaving a faint trail.
[Motion blur](#motion-blur) streaks things along the same motion.
There's nothing to turn on.

Super finds where a model stood last frame by its [key](views.md#keys).
A model drawn for the first time, or whose key is shared by models in different places, moves with the camera alone, which softens it a little while it moves.
Glass and particles don't record their motion.

![Courtyard grass swaying in a breeze, the same frame of a recording drawn without motion vectors and with them; without, the blades trail a faint copy of where they were](media/motion-vectors-grass.webp)

With Rendition alone, set `DrawItem.Key` to a number that names the thing drawn, the same every frame, on every part of it.
[Motion vectors](design/rendition.md#motion-vectors) has the details.

## Models

Models are cooked from FBX, glTF or OBJ into Rendition's `.rmodel` format by the model cooker in `Super.Cook.Models`.
[`super-cook`](command-line.md#cooking-content) runs it, and so does a build that imports `Super.targets`.
The game reads only the cooked content.

A game names a model by its source's [name](content.md#names), the path from the content root:

```csharp
readonly ModelRef coral = content.Model("reef/coral/coral.glb");
```

A name that wasn't cooked, or isn't a model, throws a `ContentException`.
Naming a model starts loading it.
A model drawn before it's ready is waited for, so nothing pops in; to show a loading screen instead, see [Game states](states.md#loading-screens).
`ModelRef.Cube` and the other [built-in shapes](#built-in-shapes) need no file.

A `<file>.cook.json` sidecar next to the model sets its size and fixes materials by name.
Each rule in `materials` applies to every material whose name contains `match`:

```json
// models/fir.glb.cook.json
{
  "targetLength": 6.0,
  "materials": [
    { "match": "bark", "roughness": 0.9 },
    { "match": "leaves", "alphaCutoff": 0.5, "foliage": true }
  ]
}
```

These settings apply to the whole model:

| Setting | What it does |
| --- | --- |
| `targetLength` | Scales the model so its longest side is this many metres. 0 keeps the source scale |
| `rotateY` | Turns the model about the vertical, in degrees |
| `node` | Keeps only what's under nodes whose name contains it, for files that hold several variants side by side, as Poly Haven's plant sets do. Not for rigged models |
| `keepMeshes` | Keeps each mesh of a static model as its own named part instead of merging meshes that share a material, so you can [show some of them](#showing-some-meshes-of-a-model). Each kept mesh is its own draw call. Off by default; rigged models always keep their meshes |
| `keepOrigin` | Keeps the file's own origin instead of centring the model and standing it on the ground. Use it when the origin means something, such as a character whose file also holds spare weapons spread around |
| `compressTextures` | Block-compresses the textures to a quarter of the memory or less. On by default; set `false` to keep every pixel exactly |
| `filter` | `"linear"`, the default, or `"nearest"`, which keeps the textures' original pixels in one mip, uncompressed, and samples them without smoothing, for pixel art on the desktop. Textures a material graph makes stay linear |
| `materials` | Rules for materials, below |
| `parts` | Named pieces of one file, each cooked as its own model, below |
| `collision` | Cooks the model's shape for physics, as `{ "shape": "mesh" }` or `{ "shape": "hull" }`; see [Model shapes](physics.md#model-shapes) |
| `animations`, `events`, `humanoid` | See [animation](animation.md) |

### Models that change shape

A glTF or FBX file's morph targets are cooked with the model, and `ModelOptions.Morphs` blends them by name.
See [Morph targets](animation.md#morph-targets), which also covers characters whose clips move their faces.
From Rendition alone, `RendererAssets.Morph` gives the bones that carry the weights to a draw.

### Cut-outs and leaves

`alphaCutoff` cuts out pixels whose opacity is below it.
Opacity is the colour texture's alpha times the surface texture's alpha, so leaves with alpha in their colour texture need nothing else, and a glTF file's own `MASK` cutoff is read without a rule.
The import fails if the cutoff would cut out nothing or everything.
With a `graph`, the graph's `Opacity` is what gets cut.

Cut-outs keep their shape in the distance: the cook makes the smaller texture levels keep the same share of solid pixels, so thin threads and grass don't vanish a few metres away.
When two cut-out materials share a texture but want different cutoffs, the first one's wins and the cook warns.

![The cobweb in --leaves from about 6 m: left, plain mips leave one dot of the web and thin the dry grass; right, mips that keep their coverage keep the threads and the grass](media/alpha-coverage-mips.webp)

`foliage` is for a tree's leaves.
It lights the crown as one rounded shape instead of speckled cards, lets sunlight through the back of the leaves, and draws both sides.
Every material the rule matches counts as one crown, so give the trunk its own material.
How much sunlight comes through is 0.6 by default, or set it as `"foliage": { "translucency": 0.85 }` for thin, bright leaves, down to 0.
Leaves that aren't one rounded shape, such as ivy on a wall or grass across a yard, take `"foliage": { "crown": false }`, which keeps the model's own normals.
A `Surface` sets the same with `Foliage = new Foliage(Translucency: 0.5f)`.
A Rendition `Material` takes `MaterialFlags.Foliage` and `Translucency`, and needs `MaterialFlags.TwoSided` to show its back.
To make leaves move, add a [`wind`](#wind) rule.

### Textures

Textures are looked for beside the source file, then in any folder under it, as Poly Haven's downloads keep them in `textures`.
Some plants ship their leaf cut-outs as a separate grey image beside a colour JPEG with no alpha; name it with `alpha`, and its red becomes the colour texture's opacity.
A texture path must match the file's name exactly, case included, even on Windows, so a model that cooks there cooks on every OS:

```json
// props/fern_02/fern_02.gltf.cook.json
{
  "node": "fern_02_a",
  "materials": [
    { "match": "fern_02", "alpha": "fern_02_alpha_1k.png", "alphaCutoff": 0.5, "foliage": true }
  ]
}
```

A texture a rule names that can't be found stops the cook; one the model file links to only warns.
A textured mesh without UVs warns too.

The textures a model uses are read while it cooks, so they don't need to be cooked on their own.
Turn that off with a rule in a [`cook.json`](content.md#rules-and-sidecars):

```json
// assets/cook.json
{
  "rules": [
    { "match": "**/textures/**", "cook": false },
    { "match": "reef/**/*.png", "cook": false }
  ]
}
```

### The lighting UV set

Every cooked model has a second UV set, used for baked lighting, [wear and dirt](#wear-and-dirt) and [occlusion maps](#occlusion-maps).
The cook keeps the file's own `TEXCOORD_1` for a material when every mesh of it has one and it fits a lightmap (inside 0 to 1, no overlaps, some space between islands).
Otherwise it makes one for that material and prints a note saying why, such as:

```text
made a second UV set for lighting: the file has none
made a second UV set for lighting: Triangles 0 and 2 are in different charts with only 1 empty texel between them at texel (230, 51), less than the 2-texel gutter.
made a second UV set for lighting: materials bark and moss have none
material leaf: made a second UV set for lighting: 2 of its 5 meshes have none
```

A note isn't a warning, since nothing needs fixing, so it doesn't fail a build that treats warnings as errors.

### Parts

To use several pieces of one file, list them as `parts`.
Each part is cooked as its own model, named `file#part`, and takes every setting written beside `parts` unless it sets that one itself.
A file with parts cooks only its parts:

```json
// props/dandelion_01/dandelion_01_1k.gltf.cook.json
{
  "materials": [
    { "match": "dandelion_01", "alpha": "dandelion_01_alpha_1k.png", "alphaCutoff": 0.5, "foliage": true }
  ],
  "parts": {
    "a": { "node": "dandelion_01_a" },
    "b": { "node": "dandelion_01_b" }
  }
}
```

```csharp
var flowers = new[] { content.Model("props/dandelion_01/dandelion_01_1k.gltf#a"), content.Model("props/dandelion_01/dandelion_01_1k.gltf#b") };
```

### Material rule settings

Besides `match`, a material rule can set:

| Setting | What it does |
| --- | --- |
| `color`, `emissiveColor` | Colour and glow, as numbers or a [palette name](#palette-colours-in-material-rules) |
| `metallic`, `roughness`, `opacity`, `clearcoat` | Scale the material's own values |
| `baseColor`, `normal`, `surface`, `emissive`, `alpha` | Textures to use instead of the file's |
| `height`, `heightDepth` | A [height map](#height-and-detail-maps) and how deep it sinks |
| `detailColor`, `detailNormal`, `detailScale`, `detailMask` | [Detail textures](#height-and-detail-maps) |
| `occlusion`, `occlusionUv`, `noOcclusionMap` | An [occlusion map](#occlusion-maps) |
| `noNormalMap` | Ignores the file's normal map |
| `alphaCutoff`, `dithered` | Cut out, or fade softly by opacity (below) |
| `twoSided` | Draws both sides |
| `transparent`, `ior` | [Glass](#glass) |
| `subsurface` | [Light through skin and wax](#skin-and-wax) |
| `foliage` | Leaves (above) |
| `worldVariation` | Breaks up repeats with broad light and dark patches laid by world position, a few metres across |
| `puddles` | Lets [puddles](#puddles) stand on it |
| `wind` | `true`, or `{ "sway": 0.08 }` for something stiffer than grass. See [Wind](#wind) |
| `noDecals` | Keeps [decals](#decals) off it |
| `toon`, `outline` | [Toon shading and outlines](#toon-shading-and-outlines) |
| `graph`, `graphSize`, `detailGraph`, `detailGraphSize`, `metreUvs` | A [material graph](#a-material-graph-on-a-model) |
| `bakeMasks`, `maskSize`, `wear`, `dirt` | [Wear and dirt](#wear-and-dirt) |
| `shader`, `shaderParameters`, `shaderTextures` | A [surface shader](#a-surface-shader-on-a-model) |

`src/Super.Cook.Models/ImportSettings.cs` has the full list.

`dithered` fades a material out softly by its opacity instead of cutting it at `alphaCutoff`.
Each frame a different share of its pixels is drawn, and anti-aliasing blends them into a smooth fade; with `AntiAliasing` off the pattern shows as grain.
Keep it for things that fade as a whole, such as a leaf or a cobweb.
For grime or damp on a wall, use a [decal](#decals) instead, which blends into the wall and never flickers against it.

### Showing some meshes of a model

One file can hold many looks: several bodies, heads and weapons for one character, of which each draw shows one of each.
A rigged model keeps every mesh, named by the node that holds it.
A static model keeps them only with `"keepMeshes": true` in its sidecar.
Pick the meshes by name with `content.Models.Meshes` once, and keep the mask:

```csharp
MeshMask mask = content.Models.Meshes(model, "Body_03a", "Head_05b");
world.Add(entity, new Model(model, Meshes: mask));
```

A mask fits only the model it was made for.
See [Mesh names](content.md#mesh-names) for the rules and errors, and [Showing some meshes](views.md#showing-some-meshes) for how a draw uses it.
This is different from `#part` files, which are separate models cut at cook time.

### Material rules for a folder

The `materials` rules can also go in a folder's `cook.json`, in a rule for the models below it, so every model in `props/` shares one `bark` and one `stone` without a sidecar of its own:

```json
// props/cook.json
{
  "rules": [
    {
      "match": "**/*.gltf",
      "model": {
        "materials": [
          { "match": "bark*", "graph": "materials/bark.material.cs", "metreUvs": true },
          { "match": "stone*", "color": "stone", "roughness": 0.9 }
        ]
      }
    }
  ]
}
```

Unlike other settings, `materials` lists add up instead of replacing each other.
The first rule whose `match` fits a material wins, so a sidecar's rule beats a folder's, and a deeper folder's beats a shallower one's.
Within one `cook.json`, a later rule comes before an earlier one.
A `materials` that is a single object rather than a list replaces everything before it.

Paths in a rule are relative to the `cook.json` that wrote it, so the rule above finds `props/materials/bark.material.cs` for every model below `props/`.

### Palette colours in material rules

A colour in a material rule can name a colour of the content's [palette](content.md#palette) instead of giving numbers:

```json
// props/cottage.gltf.cook.json
{
  "materials": [
    { "match": "roof", "color": "thatch" },
    { "match": "lamp", "emissiveColor": "flame", "wear": { "color": "brass", "amount": 0.5 } }
  ]
}
```

`color`, `emissiveColor`, `toon.rim`, `wear.color` and `dirt.color` take names.
A name the palette lacks, or content with no `palette.json`, stops the cook:

```text
props/cottage.gltf: material rule "roof": "color" names "thach": palette.json has no colour called "thach". It has: grass, thatch, brass, flame.
```

Editing `palette.json` cooks again only the models that name one of its colours.

### A material graph on a model

A rule's `graph` gives the materials it matches a [material graph](materials.md), so a model exported from Blender can wear procedural bricks, dirt or wood.
The path is from the model's folder and names a `.material.cs` graph or a `.material.json` variant:

```json
// models/courtyard.glb.cook.json
{
  "materials": [
    { "match": "graph_bricks", "graph": "../materials/bricks.material.cs" },
    { "match": "graph_dirt", "graph": "../materials/dirt.material.cs", "graphSize": 512 }
  ]
}
```

The graph runs while the model cooks, at `graphSize` pixels across, 1024 by default, a power of two from 16 to 4096.
Set `color`, `metallic` or `roughness` in the rule to tint or scale what the graph makes; the model file's own colours are ignored.
A rule can't also set `baseColor`, `normal`, `surface` or `alpha`, since the graph makes those textures.
A graph's `Opacity` cuts out leaves or lace with `alphaCutoff`, scales a glass tint with `"transparent": true`, or fades the material with `"dithered": true`.
A stain such as the Courtyard's `grime.material.cs` looks better as a [decal](#decals).

A graph that sets a `Height` also gives the material [parallax](#height-and-detail-maps), at the graph's `Depth`.
A rule's `heightDepth` overrides it, and `"heightDepth": 0` turns parallax off.

A rule's `detailGraph` lays a second, small graph over the first as its detail textures, for grain that still holds up a step away.
It tiles at its own `Width` (or the rule's `detailScale`), so a 0.25 m grit graph over a 2 m brick graph repeats 8 times across each brick tile.
It runs at `detailGraphSize`, 1024 by default, and can't be combined with `detailColor` or `detailNormal`:

```json
{
  "match": "graph_bricks",
  "graph": "../materials/bricks.material.cs",
  "detailGraph": "../materials/grit.material.cs",
  "worldVariation": true
}
```

![The Courtyard's wall: on the left plain bricks, on the right taller bricks with parallax, grit detail, world variation and sharper texture reads](media/courtyard-textures.webp)

A graph material reads its UVs in metres: a 2 m brick graph repeats once every 2 units of UV.
In Blender, unwrap at real-world scale, one UV unit to a metre.
A quick unwrap such as Smart UV Project doesn't keep that scale, so add `"metreUvs": true` and the cook rescales each UV island back to one unit a metre:

```json
{ "match": "bark", "graph": "../materials/bark.material.cs", "metreUvs": true }
```

The metres are in-game metres.
The cook measures each island once the model is in its final place and size, after the file's unit scale, a rig's rest pose and the settings' `targetLength`.
So a model made in centimetres gets the same UVs as the same model made in metres, and a model that `targetLength` doubles in size gets UVs twice as big.
Islands may overlap afterwards, which a tiling texture doesn't mind.
An island stretched in one direction stays stretched, so unwrap curved shapes with a low angle limit.

Errors in the graph stop the model's cook and name the material, the graph and the line:

```text
material graph_bricks: ../materials/bricks.material.cs line 12: scale must be at least 1, not 0. (Parameter 'scale')
```

Editing the graph, its variant or an image it reads cooks the model again.
The graph also cooks to its own textures; if only models use it, turn that off with a `"cook": false` rule.

### Wear and dirt

Wear and dirt make a model look used.
Wear pales and polishes patches along the outer edges, where hands and knocks rub, such as a barrel's staves.
Dirt darkens the hollows the sky can't reach and the lowest 0.3 m of each mesh, where mud splashes.
Turn them on with `"bakeMasks": true` in a material rule, and the cook bakes the masks that say where each one goes:

```json
{
  "match": "graph_wood",
  "graph": "../materials/wood.material.cs",
  "bakeMasks": true,
  "wear": { "color": [0.86, 0.85, 0.82], "roughness": 0.45, "amount": 0.6 },
  "dirt": { "color": [0.6, 0.55, 0.5], "roughness": 0.95, "amount": 0.65 }
}
```

| Setting | What it does |
| --- | --- |
| `color` | Tints the surface, as sRGB from 0 to 1. 0.735 leaves the colour as it is, more pales it and less darkens it |
| `amount` | How strong the layer is where its mask is full, from 0 to 1 |
| `roughness` | The layer's own roughness, from 0 to 1. Leave it out to keep the surface's |

A layer tints the surface rather than covering it, so the grain shows through.
Its `color` works differently from the rule's own `color`, which plainly multiplies the texture, so 0.5 there halves it.
A rule may give only `wear` or only `dirt`, and it works with or without a graph, so a downloaded model can wear too.

Some things to know:

- The masks go in the material's second UV set, the one lighting uses.
  The cook makes one when the file has none that fits, so a model needs nothing extra.
- Each material gets masks 512 pixels across, so a material spread over many meshes gets fewer pixels for each.
  Set `"maskSize"` in the rule to change that: a power of two from 16 to 4096.
  Each step up takes four times the space on disk and on the GPU, about 0.35 MB at 512 and 1.4 MB at 1024.
  Raise it for a material that covers a whole scene, and lower it for small props.
- The rest of the model within half a metre shades the dirt, so a deck darkens where crates stand on it.
- A transparent material can't wear, so the cook warns and ignores `bakeMasks` on one.
- A wrong rule stops the cook with a message such as `material graph_wood: dirt amount must be from 0 to 1, not 1.5.`

[`Graphics.Surfaces.WearAndDirt`](#graphics-settings) turns them off everywhere.
See [Mask bakes](design/surfaces.md#mask-bakes) for how they're made.

### A surface shader on a model

A rule's `shader` gives the materials it matches a [surface shader](#surface-shaders), named by its file name as with `content.Shader`.
`shaderParameters` are its parameters, up to 8 of up to 4 numbers each, with missing numbers read as 0.
`shaderTextures` are up to 4 cooked textures for its texture slots, by their path from the model's folder:

```json
// models/courtyard.glb.cook.json
{
  "materials": [
    {
      "match": "graph_flagstones",
      "graph": "../materials/flagstones.material.cs",
      "shader": "puddles",
      "shaderParameters": [[0.6], [0.2, 0.3, 0.35, 1]],
      "shaderTextures": ["../textures/ripples.png"]
    }
  ]
}
```

When the model loads, the shader is read from the game's `shaders` folder, and the material gets it as if a `Surface` had named it.
A transparent material needs a shader whose name ends in `.transparent`.

Gotchas:

- Each texture a rule names must be cooked.
  A `"cook": false` rule over it, or an `Only` that leaves it out, breaks the model.
- The shader is named by file name, such as `"puddles"`, never by a path.
- The cook stops with a clear message when a rule asks for too many parameters or textures, names a missing texture, or gives parameters without a shader.

A rigged model keeps its skeleton, bone weights and clips.
`animations` adds clips from other files, such as Mixamo's: `"animations": [{ "file": "walk.fbx", "name": "Walk" }]`.
Clips from another humanoid skeleton are retargeted onto the model; see [Clips from another skeleton](animation.md#clips-from-another-skeleton).
`events` marks moments in them, such as `"events": [{ "clip": "Walk", "time": 0.3, "name": "step" }]`.
See [Animation](animation.md#events).

A colour passed when drawing a model tints it and keeps its textures, so one tree model can be drawn in many autumn shades at no extra cost.

Draw a model as many times as you like.
Copies of one part that look the same are drawn together in one go, so a forest of one tree or a grid of tiles costs a few draws, not thousands.
Copies can stand and sway differently and still share a draw, but a different tint splits them.
Characters with the same mesh part, material and tint can share a draw even at different points in different animations.
Each still needs its own bone matrices in the frame's 16,384-matrix budget.
A skinned model that also uses `SwimMotion` can only batch with copies that use the same bone offset.
See [jumping jacks](profiling.md#jumping-jacks) for a 2,000-person example.

The Archer, Fox and Reef examples share their models through the `assets` folder at the top of the repository.
Most of the models are in git, but the Mixamo characters and a few others aren't, because their licences don't let us share them.
[assets/README.md](../assets/README.md) says where each one comes from and what to save it as.
Without one the examples still build: the cook warns `No source file <name>; skipped.`, and the game reports a missing model when it names it.

## Glass

![Glass panes before coloured posts: a clear one, a frosted one and a green one, with glass balls bending the floor and dust rising between the panes](media/glass.webp)

A surface below full opacity is glass.
Its colour shows by its opacity, and the rest lets through what's behind it.
Roughness frosts it, blurring what's seen through, and `Ior` bends it.
Leave `Ior` at 1 for a thin pane, and use about 1.5 for solid glass such as a marble or a bottle.

```csharp
var window = new Surface { Color = new Vector3(0.75f, 0.85f, 0.95f), Roughness = 0.05f, Opacity = 0.12f };
var frosted = new Surface { Color = new Vector3(0.9f), Roughness = 0.45f, Opacity = 0.2f };
var marble = new Surface { Color = new Vector3(0.95f), Roughness = 0.02f, Opacity = 0.08f, Ior = 1.5f };
```

A cooked model's material is glass with `"transparent": true` and an `opacity` in its [material rule](#models), and it bends with `"ior": 1.5`.

Glass and particles are drawn together, furthest first, so dust in front of a pane covers it and a pane in front of dust covers that.
A particle sprite made `OverGlass` is drawn after all glass instead; see [textured particles](views.md#textured-particles).
Glass casts a lighter shadow, by how much light it lets through.
It reflects [reflection probes](#reflections) where they cover it and the sky elsewhere, but not what's on screen.
The `Glass` example shows each kind, and `--flat` draws glass without bending or frosting.

Limits:

- Glass can bend and frost through at most four overlapping panes a frame.
  Past that, overlapping glass still blends but doesn't bend or frost.
- What's behind is bent once, at the near side, so solid glass looks right but isn't exact.
- Overlapping triangles of one mesh are drawn in mesh order, not sorted.

### A custom transparent surface

For a blended surface of your own, such as water, create `Shaders/water.transparent.frag`, include `transparent_surface.glsl`, and call `writeTransparent(linearColor, opacity, unlit)`.
Name the shader `water.transparent` in the material.
It can read `inUv`, the second UV set `inUv2`, `inPosition`, `inNormal` and `frame`.
`transparent_surface.glsl` declares `inNormal`, `inUv`, `inPosition`, `inUv2` and `inFade` on every backend, so a shader that declares any of them itself fails to compile.
A shader that declared `inUv2` itself before must drop that line.
The Direct3D 12 build of the shader, which a Windows build makes by default, also declares `inTangent`, `inClipNow`, `inClipBefore`, `inLightmapUv`, `inLightmap` and `inChunkPosition`, so a shader that declares one of those fails to compile there.
Don't read those six: they're only there on Direct3D 12.
These helpers are there:

| Helper | What it gives |
| --- | --- |
| `shaderParameter`, `shaderTexture`, `shaderLayer` | The material's inputs, as in any [surface shader](#surface-shaders) |
| `transparentSceneDepth`, `transparentSceneGap` | Where the opaque scene behind is, for soft edges where it meets the shore |
| `transparentSceneColor(uv)` | The picture behind, for your own bending or reflections |
| `transparentReflectionSource(uv)` | 1 where the opaque surface opts in with `SurfaceFeatures.ReflectionSource`, 0 otherwise |
| `transparentPlanarUv(position)`, `transparentPlanarReflection(uv)` | The [planar capture](#planar-reflections) of reflection sources, with alpha 1 where it drew a surface |

The shader writes premultiplied alpha and tests the depth buffer without writing to it.
It shares glass's four-copy budget, and `draw.tint.w` is zero when no fresh copy of the picture is there.
Lit, it takes the sky's light and the sun; choose unlit for colours you've picked yourself.

## Skin and wax

Light goes a little way into skin, wax, jade and marble before it comes back out.
That makes shadow edges on them soft and warm instead of sharp and grey.
A `Subsurface` on the material turns this on:

![Skin, wax and jade, each plain on the left and with subsurface scattering on the right](media/wax.webp)

```csharp
var skin = new Surface
{
    Color = new Vector3(0.85f, 0.6f, 0.48f),
    Subsurface = new Subsurface
    {
        Radius = 0.012f,                     // metres
        Color = new Vector3(1f, 0.4f, 0.25f), // red travels furthest
        Transmission = 0.3f,                 // light from behind through thin parts
    },
};
```

| Field | What it does |
| --- | --- |
| `Radius` | How far light travels under the surface, in metres: about 0.01 for skin, a few centimetres for wax |
| `Color` | How far red, green and blue each go, as fractions of the radius. Leave it out and they all go the same distance |
| `Transmission` | From 0 to 1, how much light from behind shines through thin parts such as ears or a candle's rim |

A model sets it per material in its cook settings:

```json
{ "match": "skin", "subsurface": { "radius": 0.01, "color": [1, 0.4, 0.25], "transmission": 0.3 } }
```

Subsurface can't be combined with `clearcoat` or `foliage`, and the cook stops with an error naming the material.
Under water the light isn't spread.
It costs nothing when no material in the world uses it.
`Graphics.Surfaces.Subsurface` turns it off, see [graphics settings](#graphics-settings).
The [Wax](../examples/Wax) example puts each kind beside a plain twin.

## Ghosts

`view.Model` with a `Ghost` draws a model as a preview, such as a building the player is about to place: green where it fits and red where it doesn't.

```csharp
var fits = new Vector3(0.2f, 1f, 0.3f);
var blocked = new Vector3(1f, 0.15f, 0.1f);
view.Model(PreviewKey, cabin, Matrix4x4.CreateTranslation(cursor), new Ghost(canPlace ? fits : blocked, 0.6f));
```

A ghost drops the model's own colours and textures and is one matte colour that glows a little.
So it reads the same over a dark model or a light one, in sun or in shadow.
The colour is linear, from 0 to 1.
Opacity is 1 by default; below 1 the world shows through, as with glass.
It must be more than 0 and at most 1.
A ghost casts no shadow.
Pass a [mesh mask](#showing-some-meshes-of-a-model) after the `Ghost` to preview only some of a model's meshes.

## Built-in shapes

![Every built-in shape at the back, and shapes made with Shapes at the front](media/shapes.webp)

Every game has eight ready shapes that need no file and no loading.
They're handy for trying out an idea: a capsule as the player, spheres as resources, cylinders as trees.
Each is one unit wide and centred on zero, and comes out light grey unless the model gives a colour.

```csharp
world.Spawn(Transform.At(player.Position + Vector3.UnitY), new Model(ModelRef.Capsule, playerColor));
```

| Shape | Size |
| --- | --- |
| `ModelRef.Cube` | 1 × 1 × 1 |
| `ModelRef.Sphere` | 1 across |
| `ModelRef.Capsule` | 1 wide, 2 tall, standing up |
| `ModelRef.Cylinder` | 1 wide, 1 tall, standing up |
| `ModelRef.Cone` | 1 wide at the base, 1 tall, pointing up |
| `ModelRef.Plane` | 1 × 1, lying flat and facing up. One-sided |
| `ModelRef.Quad` | 1 × 1, standing up and facing along +z. One-sided |
| `ModelRef.Torus` | 1 across, with a tube 0.25 thick, lying flat |

They can't be unloaded, and `content.Models.IsReady` is always true for them.

For other sizes, more or fewer segments, or a surface of their own, `Shapes` builds the same shapes and more as a `GeneratedMesh` to hand to `content.Mesh`:

```csharp
ModelRef pillar = content.Mesh(Shapes.Cylinder(topRadius: 0.3f, bottomRadius: 0.4f, height: 3f));
ModelRef tile = content.Mesh(Shapes.Hex(radius: 1f, height: 0.2f, new Surface { Color = grass }));
ModelRef rock = content.Mesh(Shapes.Flat(Shapes.Sphere(0.5f, segments: 7, rings: 5)));
ModelRef floor = content.Mesh(Shapes.Plane(new Vector2(20f, 20f), surface: tiles, uvPerMetre: 0.5f));
```

| Call | Makes |
| --- | --- |
| `Shapes.Box(size)` | A box of that width, height and depth |
| `Shapes.Sphere(radius, segments, rings)` | A sphere. Segments go round the middle, rings from pole to pole |
| `Shapes.Hemisphere(radius, segments, rings)` | The top half of a sphere, closed underneath, with its base at zero |
| `Shapes.Capsule(radius, height, segments, rings)` | A capsule. The height is end to end, at least twice the radius; rings are per end |
| `Shapes.Cylinder(topRadius, bottomRadius, height, segments)` | A cylinder closed at both ends. A top radius of 0 is a cone |
| `Shapes.Cone(radius, height, segments)` | A cone standing on its base |
| `Shapes.Plane(size, subdivisions)` | A one-sided square on x and z, facing up, split into squares |
| `Shapes.Quad(size)` | A one-sided rectangle on x and y, facing along +z |
| `Shapes.Torus(radius, tube, segments, sides)` | A ring lying flat. The radius is to the middle of the tube, which must be thinner |
| `Shapes.Prism(sides, radius, height)` | A column with that many flat sides. The radius is to a corner |
| `Shapes.Hex(radius, height)` | A six-sided tile with corners along x, for hex maps |
| `Shapes.Flat(mesh)` | Any mesh with hard edges, each triangle lit as one flat face, for a low-poly look |

Every shape is centred on zero, apart from the hemisphere, and has normals, tangents and UVs, so normal maps work on it.
Every call also takes a `Surface`, which defaults to matte grey.

UVs stretch once across each part, such as each face of a box, unless you give `uvPerMetre`.
Then they count metres, so a tiled texture is the same size on every shape.
A surface from a material graph tiles at the graph's width unless you give `uvPerMetre`.
Ribbons, tubes and extrusions follow the same rule.
A `uvPerMetre` or `TileWidth` must be a finite number above zero, or the call throws an `ArgumentOutOfRangeException` naming it.

Every shape also has a second UV set for lighting, like a cooked model's, so it can take a bake.

### Many shapes in one mesh

A building, a plant or a cart is many shapes with one material.
`MeshComposer` gathers them into one mesh, each moved into place first, so the whole thing costs one draw:

```csharp
var cottage = new MeshComposer(uvPerMetre: 0.5f)
    .Wall(new Vector3(-3f, 0f, 2f), new Vector3(3f, 0f, 2f), height: 2.4f, thickness: 0.3f,
        new WallOpening(Start: 1f, Width: 0.9f, Bottom: 0f, Top: 2f),
        new WallOpening(Start: 3.5f, Width: 1.2f, Bottom: 0.9f, Top: 2f))
    .Box(new Vector3(-3.2f, -0.3f, -2.2f), new Vector3(3.2f, 0f, 2.2f))
    .Add(Shapes.Cylinder(0.25f, 0.3f, 1.2f), Matrix4x4.CreateTranslation(2f, 3f, 0f))
    .ToMesh(plaster);

ModelRef model = content.Mesh(cottage);
```

| Call | What it adds |
| --- | --- |
| `Add(mesh, at)` | Any mesh, such as one from `Shapes`, moved, turned and scaled by a matrix, with its normals and tangents turned to match |
| `Box(min, max, at)` | A box from one corner to the other, then moved by the matrix when you give one |
| `Wall(from, to, height, thickness, openings)` | A level wall standing on a line, with a hole for each `WallOpening`, measured along the wall from `from` and up from its foot |
| `Tube(path, radii, segments, roundEnd)` | A round tube through the points, as thick at each as its radius, with rings that don't twist. `roundEnd` closes the far end on a point. Two points in a row at the same place are refused |
| `Grid(columns, rows, vertexAt)` | A grid of vertices you work out yourself, which is what the built-in shapes are made of |

`ToMesh(surface)` gives the mesh, and `IsEmpty` says whether anything was added.
The composer's `uvPerMetre` tiles the boxes, walls and tubes it makes; a mesh you `Add` keeps its own UVs.
A matrix that flattens a mesh, a wall with both ends in one place, and a tube with fewer than two points or a different number of radii each throw an `ArgumentException` that says what was wrong.

- An added mesh keeps the lighting UVs it came with, so two of them can share texels. Call `WithLightmapUvs()` on the result before [baking](#baked-lighting) light onto it.
- A wall is level and straight. For one that follows a slope or a curve, use [`Shapes.Extrude`](#meshes-along-a-spline).
- There's no roof and no smoothing of normals yet; build those from `Add` and `Grid`, as the Hamlet and Reef examples do.

## Meshes made by code

A mesh built in code, such as ground from a height function, is handed over with `content.Mesh`.
Its `Surface` says how it looks: colour, roughness, metalness, optional textures, opacity and `Ior` for [glass](#glass), and optionally a surface shader.

```csharp
var mesh = new GeneratedMesh(vertices, indices, new Surface
{
    Color = new Vector3(0.8f, 0.3f, 0.2f),
    Roughness = 0.6f,
});

ModelRef rock = content.Mesh(mesh);
```

A surface's `Emissive` makes it glow, such as a lamp's shade or a strip light in a ceiling.
It's a linear colour added on top of the light that falls on it, and above 1 it's brighter than white, so it blooms.
It's zero by default, so nothing glows.
A glow lights nothing around it unless the mesh is [baked](#baked-lighting), so put a light beside a glow that should light the room live.

```csharp
var strip = new Surface { Color = new Vector3(1f), Emissive = new Vector3(14f, 13.2f, 12f) };
```

`EmissiveTexture` gives the glow a pattern, such as a sign's letters or a screen.
The texture multiplies `Emissive`, and shows as it is when `Emissive` is left at zero.
A [camera's picture](cameras.md#picture-cameras) goes here to make a screen that shows what the camera sees.

Meshes with the same surface share one material, so you can load as many chunks as you like from one `Surface` without running out of the renderer's 2040 materials.
Surfaces match by value, so a surface built again with the same values shares too.
Changing a surface's array in place gives meshes loaded after that a new material, and leaves the ones already loaded as they were.
A mesh with its own `GeneratedTexture` always gets its own material.

A mesh you build has no second UV set for lighting unless you set each vertex's `Uv2`.
`mesh.WithLightmapUvs()` gives it one.
It returns the mesh itself when its `Uv2` already fits a lightmap, and otherwise a copy unwrapped into islands.
It throws an `InvalidOperationException` when a mesh has so many pieces that its islands don't fit even a 2048 page.
Shapes, ribbons, tubes, extrusions and terrain chunks already have a set.
A mesh that will be [drawn static](views.md#static-draws) is handed over with `content.Mesh(mesh, isStatic: true)`, which calls `WithLightmapUvs` for you.
See [Code meshes drawn static](content.md#code-meshes-drawn-static).

Textures come from a cooked image (PNG, JPEG or TGA), or from pixels you made.
Whether a cooked one is a normal map or linear data is a cook setting, set by a [`cook.json` rule](content.md#rules-and-sidecars) such as `{ "match": "**/*-normal.*", "texture": { "normalMap": true } }`.
So code names only the file:

```csharp
TextureRef bark = content.Texture("textures/bark.png");
TextureRef bump = content.Texture("textures/bark-normal.png");
TextureRef noise = content.Texture(new GeneratedTexture(256, rgbaPixels), TextureKind.Linear);
TextureArrayRef ground = content.TextureArray(sand, grass, rock, snow);
```

A cooked normal map keeps only red and green, so its blue reads as 0.
A [surface shader](#surface-shaders) that reads one must rebuild the third axis with `normalFrom`.
A `GeneratedTexture` keeps all four channels.

The content keeps the data of meshes and textures made in code, beside the copy on the GPU.
For many big ones, such as streamed terrain or an atlas, set `FreeAfterUpload` on the `GeneratedMesh` or `GeneratedTexture`, and the content forgets the data once it's uploaded:

```csharp
ModelRef chunk = content.Mesh(new GeneratedMesh(vertices, indices, ground, Simplify: false) { FreeAfterUpload = true });
TextureRef atlas = content.Texture(new GeneratedTexture(2048, pixels) { FreeAfterUpload = true });
```

They draw as before, with these limits:

- The mesh can't be merged with `content.Models.Merged` once it's uploaded, or be made with `isStatic: true`.
- The texture can't become a layer of a texture array once it's uploaded, and nothing drawn static can use it.
- The memory is only given back if the game lets go of its own arrays too.

A texture that code works out doesn't need a byte array filled by hand.
`GeneratedTexture.From` asks a function for each pixel, and `GeneratedTexture.NormalsFromHeights` makes the normal map of a height function:

```csharp
// A checkered ground: each pixel is asked for once, row by row from the top left.
var checks = GeneratedTexture.From(256, 256, (x, y) =>
    (x / 32 + y / 32) % 2 == 0 ? Color.Rgb(90, 150, 60) : Color.Rgb(70, 125, 60));

// Bumps from a height field that stands 2 cm high on a texture of 1 cm pixels.
var bumps = GeneratedTexture.NormalsFromHeights(256, 256, (x, y) => heights[y * 256 + x], strength: 2f);
TextureRef normal = content.Texture(bumps, TextureKind.Linear, normalMap: true);
```

`From` keeps the colour's four numbers as they are, 0 to 1 as bytes 0 to 255 and anything outside held to that, so whether they're a colour or data is up to the `TextureKind` the texture is made with.
`NormalsFromHeights` takes `strength` as how many pixels across one unit of height rises, and points green up the picture, as cooked normal maps do.
It wraps the heights at the edges so the map tiles without a seam; `tiles: false` repeats the edge pixels instead.
Both ask for every pixel once and in a fixed order, so a function that draws random numbers gives the same texture every run.

The layers of a texture array must match in size, in colour or linear, and in format.
Cooked textures are compressed and a `GeneratedTexture` isn't, so the two can't share an array unless the cooked ones are cooked with `compressTextures` off.
A mismatch fails with an error naming the first layer that differs, such as `Layer 2 is 512x512 Linear Rgba8 with 10 mips, but layer 0 is 512x512 Linear Bc5 with 10 mips.`

Let go of a mesh with `content.Models.Unload` and a texture with `content.Unload`.
`content.Models.IsReady(model)` says whether a mesh is on the GPU yet, so a game can skip one still loading instead of waiting.
A texture is freed after every mesh that names it.
A texture array keeps its own copy of each layer, so the single layers can go as soon as the array is made.
Layers that are only made for the array don't need to be textures at all: `content.TextureArray(layers)` takes a span of `GeneratedTexture` and stacks those.
They count as one texture, not one each, so an array of hundreds of layers stays clear of the [texture limit](design/rendition.md), and there is nothing to unload afterwards.
Give it `TextureKind.Linear` when the layers hold data.
Images of another size or filter than the first stop there, with an error naming the layer, where layers named as textures are only checked when the array is uploaded.

A game can stream meshes and textures in and out for as long as it runs, and the slots of freed items are reused.
A `ModelRef` or `TextureRef` kept after its item was unloaded stays unloaded, even when a new item takes its slot, so using it still throws.

### Meshes rewritten each frame

A mesh that changes often, such as a batch of sprites rebuilt as they move, is a `DynamicMesh` instead.
`content.Mesh` makes a new model each time, with new arrays and new GPU buffers, while a dynamic mesh keeps one model and writes over it.

```csharp
DynamicMesh sprites = content.Models.DynamicMesh(new Surface { ColorTexture = atlas });

// Each frame, into arrays the game keeps:
sprites.Write(vertices.AsSpan(0, quads * 4), indices.AsSpan(0, quads * 6));
view.Model(key, sprites.Model, Matrix4x4.Identity);
```

`Write` copies the triangles, so the game can reuse its arrays, and the window sends them before the next frame draws.
The mesh's own arrays and GPU buffers grow when a write is bigger than any before it, to at least twice their size, so once they're big enough writing allocates nothing.
A mesh made with `channels: true` takes `GeneratedMesh.ChannelsPerVertex` channels per vertex in each write, for a surface shader that includes `channels.glsl`.
It draws nothing until its first write.

A dynamic mesh has no simpler versions or bounding sphere, so it's never culled and always drawn in full.
Rays leave it out, and it can't be [drawn static](views.md#static-draws).
Its surface shares a material with code meshes of the same surface.
Let go of it with `Dispose`, or `content.Models.Unload(mesh.Model)`.

## Height and detail maps

A height map sinks the low parts of a flat surface, such as the mortar between bricks, so they shift with the view as real grooves would instead of looking painted on.
A surface takes it as `Height = new HeightMap(map, depth)`: a linear texture where white is the top and black is `depth` metres down.
Pair it with the matching normal map, which shades the grooves.

A detail map adds grain finer than the surface's own textures, such as grit on stone or the weave of cloth, without a bigger texture.
A surface takes it as a `DetailMap` in `Detail`:

| Field | What it does |
| --- | --- |
| `ColorTexture` | Linear grain that multiplies the colour. Mid grey (128) changes nothing, lighter brightens and darker darkens |
| `NormalTexture` | A normal map laid over the surface's own |
| `Scale` | How many times the detail repeats for each repeat of the surface's textures. 8 by default |
| `Mask` | Lets the surface texture's blue channel say where the detail shows, from none at 0 to full at 1 |

```csharp
TextureRef height = content.Texture("textures/bricks-height.png");
TextureRef grit = content.Texture("textures/grit.png");
TextureRef gritNormal = content.Texture("textures/grit-normal.png");

ModelRef wall = content.Mesh(Shapes.Box(new Vector3(16f, 3f, 0.4f), new Surface
{
    ColorTexture = bricks,
    NormalTexture = bricksNormal,
    Height = new HeightMap(height, 0.025f),
    Detail = new DetailMap { ColorTexture = grit, NormalTexture = gritNormal, Scale = 6f },
}, uvPerMetre: 1f / 0.9f));
```

A cooked model takes the same in a material rule, as `height`, `heightDepth`, `detailColor`, `detailNormal`, `detailScale` and `detailMask`.
With a [`detailGraph`](#a-material-graph-on-a-model), `detailScale` defaults to the main graph's width over the detail graph's.
A graph material gets its height map from its graph.

Tips:

- The depth only shows up close.
  It fades out between 15 and 25 metres, where the normal map alone looks the same and costs less.
- Keep the depth to a few centimetres.
  Deeper looks stretched at low angles, because the surface's edge and its shadows stay flat.
- Transparent surfaces ignore height and detail maps.

The [Bricks example](../examples/Bricks) shows a wall and a street; P turns the height maps off and D the detail.

## Occlusion maps

An occlusion map says how much soft light reaches each point of a surface: white for all of it, black for none, as in the cracks between planks.
It darkens the light from the sky, the light probes and the bake, and dims reflections.
It doesn't touch the sun's or a lamp's direct light, which casts its own shadows.
It works alongside [ambient occlusion](#ambient-occlusion), which finds the creases the camera sees, while the map holds the fine ones painted into the surface.
So `Graphics.Lighting.AmbientOcclusion` off leaves the map on; `Graphics.Surfaces.Materials` off, or `--no-materials`, turns it off.

```csharp
ModelRef wall = content.Mesh(Shapes.Box(new Vector3(16f, 3f, 0.4f), new Surface
{
    ColorTexture = bricks,
    Occlusion = new OcclusionMap(bricksOcclusion),
}, uvPerMetre: 1f / 0.9f));
```

Cook the texture as linear data, with `"texture": { "linear": true }` in a [`cook.json`](content.md#rules-and-sidecars) rule.

The map is read through the first UV set.
Many models bake occlusion onto the second UV set instead (`Vertex.Uv2`, glTF's `TEXCOORD_1`), and `new OcclusionMap(map, OnUv2: true)` reads it there.
That set is also the one lighting uses, so it must stay as it is.
`content.Mesh` with `isStatic`, and `WithLightmapUvs`, throw rather than replace a `Uv2` that the occlusion reads through.

A cooked glTF model takes the occlusion texture its material links.
In a material rule:

- `occlusion` names a texture, such as the `arm` texture of a Poly Haven model, which holds occlusion in red.
- `occlusionUv` picks the UV set, 0 or 1.
- `noOcclusionMap` leaves out the one the file links.

```json
// props/treasure_chest/treasure_chest_1k.gltf.cook.json
{ "materials": [ { "match": "treasure_chest", "occlusion": "treasure_chest_arm_1k.jpg" } ] }
```

Gotchas:

- When the cook has to make a new second UV set for lighting, an occlusion texture painted for the file's own set is left out with a warning, since it would land in the wrong places.
- The cook keeps only the first two UV sets, so occlusion on `TEXCOORD_2` or later is left out too.
- glTF's occlusion `strength` is ignored.
- Transparent surfaces ignore occlusion maps.

The [Bricks example](../examples/Bricks) darkens its joints with occlusion maps made in code; O turns them off.

![The Bricks wall without and with its occlusion maps: on the right the mortar and the bricks' rounded edges are darker where the sky's light can't reach, while the sunlit faces stay as they were](media/occlusion-maps.webp)

## Toon shading and outlines

A surface can be drawn as a cartoon instead of physically based.
The light from the sun and lamps falls into a few flat bands, shine is a hard-edged spot, and an ink line runs round the shape.
Both are per surface, so a cartoon character can stand in a physically based world, or the other way round.

```csharp
var snow = new Surface
{
    Color = new Vector3(0.92f, 0.94f, 1f),
    Toon = new Toon(Steps: 2, Rim: new Vector3(0.25f, 0.3f, 0.4f)),
    Features = SurfaceFeatures.Outline,
};
ModelRef ball = content.Mesh(Shapes.Sphere(0.6f, surface: snow));
```

| Setting | Default | What it does |
| --- | --- | --- |
| `Steps` | 3 | How many bands of light there are above the shade, from 1 (lit or not) to 16 |
| `Ramp` | none | A linear texture read across its middle row, from shade on its left to full light on its right, in place of plain bands |
| `Rim` | none | Linear light added in a band along the outline of the shape |

Shadow edges line up with band edges, and each sun and lamp makes its own bands.
The soft light from the sky, probes and bake isn't banded, so the shade keeps its colour.
A toon surface has no reflections, and a metal one is drawn in its own colour.
It can't also have clearcoat, foliage or subsurface, and glass ignores `Toon`.

An outline is drawn along the shape's silhouette and its sharp creases, never over what's behind it.
It fades with fog like the rest of the scene.
An `Outlines` component on any entity sets how every outline looks:

```csharp
world.Spawn(new Outlines(Color: new Vector3(0.05f, 0.03f, 0.02f), Thickness: 2f, FadeStart: 20f, FadeEnd: 40f));
```

When you draw by hand, `view.Effects.Outlines(color, thickness, fadeStart, fadeEnd)` sets them for one frame.

| Setting | Default | What it does |
| --- | --- | --- |
| `Color` | black | The line colour, as linear light |
| `Thickness` | 1.5 | In the picture's pixels, from 0 for none to 8, whatever the render scale |
| `FadeStart`, `FadeEnd` | 30, 60 | The lines fade out between these distances in metres, so far-off things don't turn into smudges |

A value out of range throws, such as `The outline thickness must be from 0 to 8 pixels, not 9.`
Reflection probes capture no outlines.

A cooked model takes both in a material rule: `"toon": true`, or `"toon": { "steps": 2, "ramp": "ramp.png", "rim": [0.25, 0.3, 0.4] }`, and `"outline": true`.
The ramp is cooked uncompressed, so its bands stay sharp.
A bad value stops the cook, such as `material bark: toon steps 0 must be from 1 to 16.`

The [Toon example](../examples/Toon) is a cartoon garden with shadows, a lantern, fog and a chrome ball that stays physically based.
T draws everything the physically based way, and O turns the outlines off.

![The Toon garden drawn physically based on the left and toon shaded on the right: on the right the snowman, mushroom and ring are lit in flat bands with hard edges and inked outlines, while the chrome ball looks the same on both sides](media/toon-shading.webp)

## Meshes along a spline

`Shapes` can also build meshes that follow a [spline](splines.md), such as a road, a river, a rail or a cable:

```csharp
Vector2[] bank = [new(3.8f, -1.6f), new(3f, 0f), new(-3f, 0f), new(-3.8f, -1.6f)];
ModelRef road = content.Mesh(Shapes.Extrude(path, bank, step: 1f, surface: tarmac));
ModelRef river = content.Mesh(Shapes.Ribbon(path, width: 6f, surface: water));
ModelRef rail = content.Mesh(Shapes.Tube(path, radius: 0.05f, sides: 8));
ModelRef deck = content.Mesh(Shapes.Bend(Shapes.Plane(new Vector2(4f, 20f), subdivisions: 40), path));
```

| Call | Makes |
| --- | --- |
| `Shapes.Extrude(spline, outline, closedOutline, smooth, step)` | Sweeps an outline along the spline |
| `Shapes.Ribbon(spline, width, step)` | A flat strip facing up, centred on the spline |
| `Shapes.Tube(spline, radius, sides, step)` | A round pipe with smooth sides |
| `Shapes.Bend(mesh, spline)` | Bends a generated mesh so its +z runs along the spline |

The outline is in metres, seen looking along the spline from its start: x to the right and y up.
Each edge faces to the right of the way it runs, so an anticlockwise outline faces outwards, and a flat road listed from right to left faces up.
`closedOutline` joins the last point back to the first, and `smooth` softens the edges across it, as for a pipe.
The ends are left open.
A ring of vertices goes every `step` metres.
UVs are in metres: u runs across the outline and v along the spline.

`Bend` keeps each vertex's x and y across the spline, so the mesh keeps its length.
Past the end of an open spline the mesh carries on straight.
Only vertices move, so give the mesh plenty of them along z, such as a `Shapes.Plane` with many subdivisions.
After a tight bend, call `WithLightmapUvs` on the result for a fresh lighting UV set.

Gotchas:

- An outline folds over itself where the spline turns tighter than the outline is wide.
  Keep half the width narrower than the tightest turn.
- Only generated meshes can be bent, not loaded models.

## Terrain

`Super.Terrain.Heightfield` builds chunk meshes from a height function on a shared grid, so neighbouring chunks meet exactly:

```csharp
var field = new Heightfield((x, z) => MathF.Sin(x * 0.05f) * MathF.Cos(z * 0.05f) * 30f, spacing: 1f);

var ground = content.Mesh(field.Chunk(chunk.X, chunk.Z, quads: 32, new Surface
{
    Shader = new SurfaceShader(content.Shader("terrain"))
    {
        Parameters = [new Vector4(snowHeight, snowFade, rockSteepness, rockFade)],
        Textures = [splat],
        Arrays = [groundColors, groundNormals],
    },
}, uvPerMetre: 0.125f));
```

`field.Height(x, z)` and `field.Normal(x, z)` answer gameplay questions about the same ground.
`Collider.Heightfield(field, chunkX, chunkZ, quads)` makes the chunk solid, triangle for triangle; see [Height fields](physics.md#height-fields).
The [Terrain example](../examples/Terrain) loads chunks around the camera, unloads the ones left behind, and grows [grass](#grass) where its splat map says the ground is grassy.

## Surface shaders

A surface shader is your own fragment shader that decides what a surface is made of: colour, metalness, roughness, normal and glow.
Rendition's lighting, shadows, reflections and post processing then treat it like any other surface.

```glsl
// Shaders/pulse.frag
#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"

void main() {
    Surface surface = materialSurface();
    surface.emissive += materials[draw.material].shaderParameters[0].rgb * sin(frame.time);
    writeSurface(surface);
}
```

Put shaders in a `Shaders` folder in your game project, and the build compiles them with `glslc` from the Vulkan SDK.
A game that uses the Super package needs nothing more.
A browser publish also turns them into WGSL with naga; see [Your own shaders](web.md#your-own-shaders).
A game in this repository imports the targets file:

```xml
<Import Project="..\..\src\Shaders.targets" />
```

Then name the shader by its file name, and give the surface a `SurfaceShader` with what it reads:

```csharp
var surface = new Surface
{
    Shader = new SurfaceShader(content.Shader("pulse")) { Parameters = [new Vector4(1f, 0.4f, 0.1f, 0f)] },
};
```

A shader saved while the game runs shows in the next frame on Vulkan; see [Shaders](hot-reload.md#shaders).
On Direct3D 12 it doesn't, since the game runs DXIL that only the build makes: the game logs one line saying so, and a rebuild or `--gpu vulkan` shows the change.

### What a shader can read

`materialSurface()` gives the surface the material's own textures and values describe, so a shader only changes what it cares about.
A shader can also read `inUv`, the second UV set `inUv2`, `inPosition`, `inNormal`, `inTangent` and `frame`.
`surfaceOcclusion` holds the material's [occlusion map](#occlusion-maps), from 0 to 1, and a shader can set its own before `writeSurface`.

| From the `SurfaceShader` | In the shader |
| --- | --- |
| `Parameters`, up to 8 `Vector4` | `materials[draw.material].shaderParameters[i]` |
| `Textures`, up to 4 | `shaderTexture(slot, uv)` |
| `Arrays`, up to 4 | `shaderLayer(slot, uv, layer)`, where a fractional layer blends two |

Unset texture slots read white.

| Helper | What it does |
| --- | --- |
| `materialUv()` | `inUv` moved by the material's height map |
| `materialSurface(uv)` | Reads the material at any UV |
| `parallaxUv(slot, uv, depth)` | The height-map depth trick, with a shader texture as the height map |
| `blendNormals(base, detail)` | Lays one tangent-space normal over another |
| `normalFrom(texel)` | Turns a cooked normal map texel into a normal |
| `lightSurfaceAt(position)` | Lights the pixel as if it were at another place in the world |
| `lightSurfaceBy(light)` | Adds light the shader works out itself, which fades in daylight |
| `takeDaylight(share, shadows)` | Gives the pixel a share of the suns' and the sky's light, and of the suns' shadows |
| `takeSunlight(share)` | Gives the pixel a share of the suns' light alone |
| `surfaceSeenFromAbove()` | Whether the pixel is drawn for the frame's capture from above |

`lightSurfaceAt(position)`, called before `writeSurface`, moves where the suns and the point and spot lights reach the pixel and where their shadows are looked up.
Keep the place near the pixel: how far off it is is kept to about a thousandth of its length, so a place metres away is only right to a few millimetres.
Pixels given the same place get the same light and the same shadow, so snapping the place to a grid lights a surface in blocks:

```glsl
vec3 block = (floor(inPosition * 16.0) + 0.5) / 16.0;   // sixteen blocks a metre
lightSurfaceAt(vec3(block.x, inPosition.y, block.z));   // a floor: keep the place on it
```

Keep the place on the surface, or it shadows itself.
The sky's light, reflections, ambient occlusion and fog stay the pixel's own, and a lightmapped surface is lit where it is.

`lightSurfaceBy(light)`, called before `writeSurface`, lights the pixel with light of the shader's own, such as from a light map the game computes: a white light of 1 shows the surface in its base colour.
The frame's light limit leaves it alone unless the limit counts own light (`Limit(most, ownLight: true)`), and where the view fades its point and spot lights in daylight (`FadeInDaylight`), it fades with them.
A lightmapped surface doesn't fade it, and the limit doesn't count it there.

`takeDaylight(share, shadows)`, called before `writeSurface`, says how much of the daylight the pixel takes, each from 0 to 1.
`share` scales the suns' light and the soft light on it.
`shadows` scales the shade the suns' shadow maps and contact shadows lay on it, so at 0 nothing drawn shadows it from the suns.
Clouds' shadows are part of the sunlight and still fall.
Ground under an awning that should be evenly dim, and not black where the awning's shadow falls, takes a share of the light and none of the shadows:

```glsl
takeDaylight(0.4, 0.0);   // under an awning: dim all over
```

The point and spot lights, light from `lightSurfaceBy`, glow, reflections, ambient occlusion and the screen's bounce light stay whole.
Where the view fades its point and spot lights in daylight (`FadeInDaylight`), the fade counts the daylight the pixel is left with, so lights show under the awning at noon.
The frame's capture from above takes the same share of the suns.
Each is kept in 256 steps.

What it doesn't reach:

- The soft light is the sky's only where the scene has no light probes. Where it has them, live or baked, the soft light is what they hold, the bounce of point and spot lights and a bake's Baked lights included, and `share` dims all of it.
- A lightmapped surface takes all of both. One whose lightmap fades in steps from its share to all of the daylight on the first frame the lightmap counts.
- Planar reflections and the captures of reflection probes and light probes show the surface in all of the daylight, with the suns' shadows.
- A decal keeps the share of the surface under it, and a transparent shader has no `takeDaylight`.
- The share is the surface's own. Grass the engine draws on it, and particles and fog over it, take all of the daylight.

`takeSunlight(share)`, called before `writeSurface`, scales the suns' light on the pixel alone, from 0 for none to 1 for all of it, and leaves the soft light whole.
It is for shade that nothing in the shadow maps casts, such as a cloud drifting over the ground that the shader reads from a picture:

```glsl
float cloud = shaderFrameTexture(1, inPosition.xz / 40.0).a;
takeSunlight(1.0 - 0.45 * cloud);   // under the cloud: less sun, the same sky
```

It counts on top of `takeDaylight`'s share: half of each leaves a quarter of the suns and half of the soft light.
The daylight fade and the capture from above count the suns that are left, and what `takeDaylight` doesn't reach, this doesn't either.

A cooked normal map holds only red and green, so its blue is 0.
Always use `normalFrom(texel)` rather than `texel.xyz * 2.0 - 1.0`, which gives normals pointing into the surface and leaves it dark.
The Archer clearing does this:

```glsl
bump += normalFrom(shaderLayer(1, inUv, float(i))) * weights[i];
```

![The Archer clearing with its normal maps read as plain xyz, and with normalFrom](media/archer-bc5-normals.webp)

`examples/Terrain/Shaders/terrain.frag` blends four ground layers by height, slope and a splat texture.
More detail is in [Custom shaders](design/surfaces.md#custom-shaders).

### Moving vertices

A surface shader can move its vertices, for cloth, plants, jelly or anything else the [wind](#wind) doesn't cover.
Put a file named after the shader beside it, `Shaders/pulse.surface.vert` for `Shaders/pulse.frag`, include `surface_vertex.glsl` and define `vertexOffset`, which returns how far to move a vertex in world metres:

```glsl
// Shaders/pulse.surface.vert
#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface_vertex.glsl"

vec3 vertexOffset(SurfaceVertex vertex) {
    float wave = sin(vertex.time * 4.0 + vertex.local.x * 6.0);
    return vec3(0.0, 0.0, wave * shaderParameter(0).x);
}
```

The game's code doesn't change: `content.Shader("pulse")` finds both, as does a [shader on a model](#a-surface-shader-on-a-model).
Shadows move with the surface, and motion vectors follow it.
The [Archer](../examples/Archer)'s pond is a flat square cut into small ones, which `pond.surface.vert` lifts into a slow swell.
`pond.frag` works the same swell out again for the normal, adds fine wind ripples that are too small for the mesh, and colours the water by how deep it is.

The engine can't tell when a vertex part stops moving, so a point or spot light draws the shadows of such surfaces again every frame, where it keeps the shadows of surfaces that stand still.
For a vertex part that moves only now and then, such as jelly that wobbles when it is poked, say when it rests:

```csharp
if (!wobbling)
{
    view.Effects.ShaderInputs.Still(content.Shader("pulse"));
}
```

Call it each frame the vertices are where they were last frame, and leave it out while they move.
The shadows are drawn once more on the first frame it is called and then kept; from the first frame it is left out, they follow the surface again.
While a shader is held still, a change to what its vertex part reads, such as a parameter, doesn't reach those shadows.

| In `SurfaceVertex` | |
| --- | --- |
| `position` | Where the vertex is in the world, after its skin, its copy's placing and the wind |
| `local` | Where the mesh holds it, for weighting such as pinning an edge |
| `normal` | In the world |
| `uv`, `uv2` | Both UV sets |
| `time` | Use this rather than `frame.time`: the engine also asks where the vertex was last frame |

`vertexOffset` can call `shaderParameter`, `shaderTexture`, `shaderLayer`, `shaderFrameValue`, `shaderFrameTexture` and [`shaderFrameData`](#a-buffer-for-the-frame).
Textures are read at their finest level.

A vertex part can also change the two UV sets its fragment part reads, to hand over what it worked out for the vertex.
Define `SURFACE_VERTEX_UVS` before the include, and `vertexUvs`, which is given the vertex as `vertexOffset` is, before the move:

```glsl
#define SURFACE_VERTEX_UVS
#include "surface_vertex.glsl"

void vertexUvs(SurfaceVertex vertex, inout vec2 uv, inout vec2 uv2) {
    uv2 = vec2(vertex.position.y, 0.0);   // the fragment part reads it as inUv2
}
```

A lightmapped surface still finds its baked light by the mesh's own second UV.

What it can't do yet:

- A transparent surface moves, with a `name.transparent.surface.vert` beside its `name.transparent.frag`, but its shadow stays where the mesh is.
- A shader with a vertex part can't have a [shadow part](#in-the-shadow-maps), so its own `discard` leaves no hole in its shadow.
- Normals stay as the mesh has them, so lighting doesn't follow a bend.
- Culling still uses the mesh's bounds, so a vertex moved far outside them can vanish with its mesh at the edge of the view, along with its shadow.
- Ray tracing, baked light, light and reflection probes and planar reflections see the mesh unmoved.
- A mesh's [channels](#channels) can't be read.
- Frame values have no copy from last frame, so movement they drive leaves no motion vectors.
- The browser draws the mesh unmoved.

### Channels

A generated mesh can carry extra numbers for its surface shader, such as which texture layers a face blends.
Give it `Channels`: four `Vector4`s per vertex, with channel k of vertex i at `[i * 4 + k]`.

```csharp
var mesh = new GeneratedMesh(vertices, indices, new Surface { Shader = new SurfaceShader(content.Shader("ground")) })
{
    Channels = channels,
};
```

A shader that includes `channels.glsl`, opaque or transparent, reads them as `inChannel0` to `inChannel3`, blended across each triangle like a UV:

```glsl
#include "surface.glsl"
#include "channels.glsl"

void main() {
    Surface surface = materialSurface();
    surface.baseColor = shaderLayer(0, inUv, inChannel0.x).rgb;
    writeSurface(surface);
}
```

Every mesh drawn with such a shader needs channels, or uploading it throws; other shaders ignore them.
`Shapes.Flat`, `Shapes.Bend` and `WithLightmapUvs` keep them, and they count towards a static mesh's bake id.
Cooked models have no channels.

### In the planar reflection

The [planar reflection](#planar-reflections) draws every material with the same plain shader, which reads only the material's own textures and colours.
A surface whose shader works out its look itself, such as a sprite that reads an atlas, needs its own code there.
List the shader as a `SurfaceMirror` in the game's project:

```xml
<ItemGroup>
  <SurfaceMirror Include="Shaders\sprite.frag" />
</ItemGroup>
```

The build compiles it a second time with `SURFACE_MIRROR` defined, and the mirror draws the shader's surfaces with that build.
There `writeSurface` lights the surface as the mirror lights the rest, with the draw's tint, its glow, `lightSurfaceBy` and `lightSurfaceAt`, and writes the lit colour.
Leave out with `#ifdef SURFACE_MIRROR` what only the camera's own picture needs, such as a `gl_FragDepth` worked out with `frame.viewProjection`: the mirror's camera is another.

```glsl
#ifndef SURFACE_MIRROR
    gl_FragDepth = depthAlongTheCamera();
#endif
```

What it can't do yet:

- `takeDaylight`'s share dims only the soft light there, and its shadows and `takeSunlight` are left out.
- A shader with a [vertex part](#moving-vertices) can't have one.
- Transparent shaders can't have one.
- The browser draws the shader's surfaces with the plain shader.

### In the shadow maps

The shadow maps draw a surface as its mesh, with the holes its material's own colour texture cuts.
A shader that discards pixels by its own rule, such as a pattern it works out or a parameter that dissolves it, casts the whole mesh's shadow.
To give the shadow the same holes, list the shader as a `SurfaceShadow` in the game's project:

```xml
<ItemGroup>
  <SurfaceShadow Include="Shaders\dissolve.frag" />
</ItemGroup>
```

The build compiles it once more with `SURFACE_SHADOW` defined, and every sun, point and spot light draws the shader's casters with that build.
There only `discard` counts: `writeSurface` writes nothing, and the shadow falls wherever the shader reaches the end of `main`.
The shader gets the same inputs as in the camera's picture, [channels](#channels) included, so the code needs no change.
Leave out with `#ifndef SURFACE_SHADOW` what the holes don't depend on, to keep the shadow maps cheap, and anything that reads the camera, such as `frame.viewProjection`: a light looks from somewhere else.

```glsl
void main() {
    if (shaderTexture(0, inUv).r < shaderParameter(0).x) {
        discard;   // dissolved here, in the picture and in the shadow
    }

    Surface surface = materialSurface();
#ifndef SURFACE_SHADOW
    surface.emissive += glowAlongTheEdge();
#endif
    writeSurface(surface);
}
```

`materialSurface` discards the material's own cut-out pixels there as it does in the picture; a shader that fills in its `Surface` by hand cuts them itself, as a pixel it doesn't discard casts a shadow.
The engine can't tell when the holes change, so a point or spot light draws these shadows again every frame, as it does for a [vertex part](#moving-vertices).
While they stay as they are, `view.Effects.ShaderInputs.Still(shader)` keeps them, the same way.

What it can't do yet:

- A shader with a [vertex part](#moving-vertices) can't have one, and loading it throws.
- Transparent shaders can't have one, and loading it throws.
- A [material graph](materials.md) can't have one.
- Light and reflection probes still see the whole mesh's shadow when they [ray trace](#ray-tracing) it, and so does baked light.
- The browser draws the whole mesh's shadow.

### Values shared by the frame

Every surface shader can read values and textures set for the whole frame.
Set them in `Draw` with `view.Effects.ShaderInputs.Value(slot, value)` or `.Texture(slot, texture)`.
Shaders read them with `shaderFrameValue(slot)`, slots 0 to 7, and `shaderFrameTexture(slot, uv)`, slots 0 to 7.
They reset every frame; unset values read as zero and unset textures as white.
In the browser the values work, but the texture slots read white.

#### A buffer for the frame

Surface shaders can also read a [storage buffer](#storage-buffers), so a surface is drawn from what a compute shader worked out without the CPU reading it back.
Give it in `Draw` with `view.Effects.ShaderInputs.SurfaceData(buffer)`.
A shader reads it as `shaderFrameData(index)`, the buffer's bytes as `vec4`s, in its fragment part and in its [vertex part](#moving-vertices):

```glsl
vec3 vertexOffset(SurfaceVertex vertex) {
    int copy = int(vertex.uv2.x);               // which of the buffer's items this vertex belongs to
    return shaderFrameData(copy).xyz - vertex.position;
}
```

The shaders see the buffer as it is after the frame's dispatches.
A buffer the game only writes from the CPU works too.

Limits:

- One buffer a frame, of at most 1 MiB (65,536 `vec4`s); a larger one throws.
- An index past the end reads zero.
- A frame that gives no buffer reads what the last one that did left, and zeros before the first.
- There is no copy from last frame, so movement it drives leaves no motion vectors.
- Headless runs and browsers read zeros.

For pixels that change during play, create a `ShaderFrameTexture`.
Its `Write` method takes the whole image or a rectangle of tightly packed RGBA8 pixels.
Bind it with `view.Effects.ShaderInputs.WritableTexture(slot, texture)`, and only the rows you touched are uploaded.
Writable textures clamp at their edges and have one mip level.

### Compute shaders

On the desktop, on Vulkan or Direct3D 12, a game can run compute work before the scene draws, such as spreading light across a grid.
Create a `ShaderFrameTexture(width, height, computeWritable: true)` and bind it with `WritableTexture`.
Then call `view.Effects.ShaderInputs.Dispatch("ripple.comp", slot, groups, parameters)` in `Draw`.
The shader lives in the game's `Shaders` folder and includes `game_compute.glsl`.
It gets a linear RGBA8 `image2D outputImage` and a `vec4 computeParameters.value`.
Use `imageSize` to skip extra invocations when the image size isn't a multiple of the workgroup size.

Up to 128 dispatches run in order, each finishing before the next and before surfaces read the image.
They show as Game compute in `--profile`.

#### Storage buffers

For state that stays on the GPU from frame to frame, such as a crowd of agents, create a `ShaderBuffer(size)`.
Its size is in bytes, a whole number of 4-byte words, and it starts as zeros.
`Write(offset, bytes)` or `Write<T>(offset, items)` sends data from the game thread; it lands before the dispatches of the next frame that binds the buffer.
Until then the buffer keeps a copy of what was written, so writing every frame costs no more memory than the buffer's size, even where nothing draws.
Bind it each frame with `view.Effects.ShaderInputs.Buffer(name, buffer)`, up to 32 a frame.
The name is the instance name the shader gives the block, such as `items` below, or the block's name when it has none.

```glsl
#include "game_compute_parameters.glsl"
layout(local_size_x = 64) in;

layout(std430, set = 0, binding = 1) buffer Items { uint value[]; } items;

void main() {
    uint i = gl_GlobalInvocationID.x;
    items.value[i] += uint(computeParameters.value.x);
}
```

A shader that only uses buffers includes `game_compute_parameters.glsl`, and is dispatched without a texture slot: `Dispatch("step.comp", groups, parameters)`.
One that also writes an image includes `game_compute.glsl` as before, and its buffers start at binding 1.
Each dispatch binds every buffer its shader declares; the frame must bind them all, or the frame throws.
Atomic operations work on `uint` and `int` buffer members.
One dispatch can't bind a buffer under two names when one is `readonly` and the other is written: on Direct3D 12 that throws an `ArgumentException`.
Declare both without `readonly`, or use two buffers.
Vulkan allows the pair, so a shader that does it works there only.

To read results on the CPU, create the buffer with `readable: true` and call `view.Effects.ShaderInputs.ReadBack(buffer)` in `Draw`.
The buffer is copied after the frame's dispatches.
A few frames later, `buffer.TryRead(bytes)` or `TryRead<T>(items)` fills the span and returns true, once per copy; `ReadFrame` is the frame whose dispatches it holds, as the renderer counts frames, so two reads show how far apart they were.
While a copy is still on its way, frames don't copy that buffer again, so asking every frame gives the newest results the GPU can keep up with.
`Dispose` lets go of the GPU memory.

Saving a compute shader while the game runs with live shaders makes its kernel again, with the buffers it now declares, on Vulkan.

#### Textures by name

A compute shader can read and write more textures than its `outputImage`, by the names it gives them.
Bind each in `Draw` with `view.Effects.ShaderInputs.Texture(name, texture)`, up to 16 a frame.
A shader that declares an `image2D` writes the texture, which must be `computeWritable`; one that declares a `sampler2D` reads it, blended between texels and repeating.

```glsl
layout(rgba16f, set = 0, binding = 1) uniform image2D light;   // written
layout(set = 0, binding = 2) uniform sampler2D walls;          // read
```

`new ShaderFrameTexture(width, height, computeWritable: true, format: TextureFormat.Rgba16f)` holds values past 1.
A float texture starts as zeros, only compute writes it, and `Write` throws.
`shaderFrameTexel(slot, texel)` reads one texel exactly as it was written, where `shaderFrameTexture` blends neighbours.
Use it for texels that hold packed values, such as light packed into RGBA8 for half the memory of RGBA16F.
In the browser both read white.
`edges: TextureEdges.Repeat` makes a texture repeat where a surface shader samples it.
`Dispose` lets go of a texture's GPU memory.

#### A picture from above

`view.Surroundings.CaptureFromAbove(new OverheadCapture(min, max, top, bottom, width, height))` takes a lit picture of the scene straight down, for compute shaders that spread light over the ground.
It draws the opaque surfaces marked `SurfaceFeatures.OverheadSource` inside the rectangle from `min` to `max`, x and z in metres, between the heights `top` and `bottom`.
They are drawn through their own surface shaders and lit by the suns and by every point and spot light, with shadows, the light limit and the daylight fade, but not by the sky.
Call it in each frame that needs a picture; a picture costs a pass over those surfaces.

A compute shader reads it the frame after, as the `sampler2D` it names `overheadCapture`, without binding it:

```glsl
layout(set = 0, binding = 1) uniform sampler2D overheadCapture;
```

Each pixel's colour is the light its surface sends up, and its alpha how high the surface stands over `bottom`, in metres, 0 where nothing was drawn.
x runs along the picture's width and z down its height, from `min` at the first pixel.
Only the first `width` by `height` pixels are the picture: the texture is as large as the largest picture asked for so far, so read it with `texelFetch`, or scale UVs by `textureSize`.
In a frame that asks for a larger picture than any before, the shader still reads the last picture, in the texture it was drawn into.

In a surface shader, `surfaceSeenFromAbove()` is true while the pixel is drawn for the picture, so it can leave out what the picture shouldn't hold.

Limits:

- One picture a frame, up to 4096 pixels a side.
- Opaque surfaces only: no grass, decals, particles or placed models.
- A point or spot light the camera can't see may have no shadow in the picture.
- Headless runs and browsers take no picture.

#### Placed models

You can place rigid copies from C# without a compute shader.
Allocate a buffer once in `Load` and keep it until the scene unloads:

```csharp
Placing[] copies = [new(Matrix4x4.Identity), new(Matrix4x4.CreateTranslation(3, 0, 0))];
trees = new ShaderBuffer(copies.Length * Placing.Size);
trees.Write<Placing>(0, copies);
```

In `Draw`, call `view.Effects.ShaderInputs.Placed(tree, trees, 2, Vector3.Zero, 6f)` each frame.
The buffer keeps its contents, so moving just the second tree takes `trees.Write<Placing>(Placing.Size, [new(matrix)])`.
The offset for a write is in bytes, while `first` for a draw counts copies.
Keep the bounding ball large enough for the new positions and dispose of the buffer when done.
Use [the many-object benchmarks](profiling.md#many-object-benchmarks) to compare with `View.Cached` on your hardware.

A compute shader can also decide where copies of a model stand, such as a shoal or a crowd simulated on the GPU, and the renderer draws them there without the CPU reading anything back.
Write one `Placing` from `placings.glsl` per copy, a model matrix and a swim, into a `ShaderBuffer` of 80 bytes a copy:

```glsl
#include "game_compute_parameters.glsl"
#include "placings.glsl"
layout(local_size_x = 64) in;

layout(std430, set = 0, binding = 1) buffer Shoal { Placing copies[]; } shoal;

void main() {
    uint i = gl_GlobalInvocationID.x;
    float t = computeParameters.value.x + float(i);
    shoal.copies[i].model = mat4(1.0);
    shoal.copies[i].model[3] = vec4(cos(t) * 4.0, 1.0, sin(t) * 4.0, 1.0);
    shoal.copies[i].swim = vec4(0.1, 0.6, t * 6.0, 0.0);
}
```

Then, in `Draw`, bind and dispatch it as above, and draw the copies:

```csharp
inputs.Buffer("shoal", shoal);
inputs.Dispatch("shoal.comp", new ComputeGroups(4), new Vector4(time, 0f, 0f, 0f));
inputs.Placed(content.Model("fish"), shoal, 256, center: new Vector3(0f, 1f, 0f), radius: 6f);
```

The copies are drawn after the frame's dispatches, so they stand where this frame put them.
They are lit, swim as `SwimMotion` makes a model swim, cast the sun's shadow and get motion vectors from where they stood last frame.
The ball given by `center` and `radius` must hold every copy: the draw is skipped when the camera can't see it.
Within it, the GPU leaves out each copy the camera or a shadow cascade can't see, and draws far copies with simpler versions of the model, as it does models drawn from the CPU.
A copy swaps to a simpler version at once, without the CPU's cross-fade.
On a GPU without Vulkan's `drawIndirectFirstInstance`, every copy is drawn whole.
`color` tints every copy.
`first` draws the copies from that placing on, so several calls can each draw a range of one buffer, such as one colour each.
`fade` fades each copy out with its distance from the camera, as a model's `Fade` does, and its shadow with it; it defaults to the material's `Fade`.
Copies past the fade's end cost nothing to draw, which makes it the cheapest way to thin a large crowd far away.

Limits:

- Opaque materials only.
- Placed copies aren't in reflections, light probes, mirrors, bakes, ray tracing or local lights' shadows.
- A rigged model is drawn in its rest pose.
- Up to 256 placed parts a frame, a model's parts each counting one.
  [Simulated particles drawn as models](views.md#models) take what placed models leave of them.
- Headless runs and browsers draw nothing.

The [ReefGpu example](../examples/ReefGpu) schools Reef's 6,240 fish this way.
Three compute shaders run each tick: one empties a grid, one sorts the fish into its cells, and one steers each fish by its neighbours and writes its `Placing`.
The CPU writes the fish once and then only each school's target.
Run it with `dotnet run -c Release --project examples/ReefGpu`.

Limits:

- No storage arrays.
- Headless runs and browsers skip dispatches and read-backs, so game logic must work without the result.
- A buffer belongs to the first renderer that uses it.
- How many buffers one shader may declare is the GPU's limit on storage buffers per stage: desktop GPUs allow dozens, some mobile ones 4 to 8.

Run `dotnet run -c Release --project examples/ComputeGrid` to edit a 32×32 grid.
Left click toggles a wall and right click places the light.
Each frame the compute shader updates the light map, then the surface shader samples it.

![Light from a source on the left passes through one opening in the grid wall](media/compute-grid.webp)

## Using Rendition alone

Rendition knows nothing of Super, so you can use it directly with your own loop and window.
Its [README](../src/Rendition/README.md) covers the API and the sample, and [Rendition design](design/rendition.md) explains how a frame is built.

Give it the window to draw into with `RendererOptions.Surface`.
`RendererSurface.Window(handle)` takes a GLFW window made with no OpenGL context (`ClientApi.NoApi`).
Start GLFW on the renderer's Vulkan loader first, by handing GLFW's `glfwInitVulkanLoader` to `VulkanLibrary.ShareWithGlfw`, as the sample does.
`RendererSurface.Headless` draws without a window, for tests and machines without a display; it needs a driver with `VK_EXT_headless_surface`.
`RendererOptions.Backend` picks the [GPU backend](#choosing-the-gpu-backend), `GpuBackend.Auto` by default.
Direct3D 12 draws only into a window, so a headless renderer asked for it stops with `Direct3D 12 draws into a window, and this renderer has none.`

```csharp
using var renderer = new Renderer(new RendererOptions
{
    Width = width,
    Height = height,
    Surface = RendererSurface.Window((nint)glfwWindow),
});
```

### Capturing a frame

`Renderer.Capture(view, draws, out width, out height)` draws a frame and returns its picture as opaque RGBA bytes at the window's size.
It waits for the GPU to finish, which suits tests and tools.

A game that captures while it plays, such as a photo mode, calls `RequestCapture()` instead.
It returns a `FrameCapture` at once, which fills in a couple of frames later, so check `IsReady` each frame.
Until then, `Pixels` throws.

```csharp
var photo = renderer.RequestCapture();
// ...each frame:
if (photo.IsReady)
{
    Save(photo.Pixels, photo.Width, photo.Height);
}
```

Asking again before the next frame gives the same capture.
While the window is minimised, the capture waits for the next frame that's drawn.
Disposing the renderer drops captures that aren't ready.

## Moving lights

A light that moves can't be baked, since the bake would hold it where it stood.
So Rendition watches every Mixed or Baked light, and keeps one that moves out of the bake and lights it live.
A torch that sways, a lamp on a cart or a sun that turns with the clock all count.
The light goes back into the bake once it has held still for a full second of game time.

Each light is logged once, the first time it moves, with a line such as "The point light 7 is moving, so it is kept out of the bake and lit live."

Gotchas:

- Lights are told apart by their `Key`, so give each light its own.
  Two lights that share a key look like one light that jumps every frame, so both are kept out, and the log says which key they share.
- Lights are only watched on frames that name a [baked area](#baked-lighting).
- A bake only knows a light moves once it has seen it move.
  `--bake` plays two seconds before it bakes, which catches a light that moves at least once a second, such as the Gallery's swinging lantern.
  A light that holds still then and moves later is baked in, and the bake goes stale when it starts moving.
  See [Baking lighting](command-line.md#baking-lighting).
