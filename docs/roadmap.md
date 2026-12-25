# What's not here yet

Super is young.
This page lists what it can't do yet, so you can plan around it.

## Platforms and packages

- Super runs on Windows and on Macs with Apple silicon.
  Linux isn't supported yet.
- A Mac runs the renderer through MoltenVK, which has no ray tracing, so it can't trace light probes or [bake lighting](rendering.md#baked-lighting).
- Super is one NuGet package, so every game also depends on xUnit and the C# compiler, which only the test helpers and material graphs use.
- There's no `--headless` or `--json` option for a command-line run with no GPU that prints a result.
  Tests already run headless.

## Rendering

- [GPU culling](rendering.md#placed-models) needs explicit placement buffers on Vulkan.
  Ordinary cached models still use CPU selection, and animated crowds still evaluate each pose on the CPU.
  See the [many-object benchmarks](profiling.md#many-object-benchmarks).

- [Motion blur](rendering.md#motion-blur) can't be turned off for one model, and glass and particles take the streaks of what's behind them.
- [Depth of field](rendering.md#focus) always comes from the lens, with no manual near and far ranges, and its blur stops growing at 16 pixels, so a strong [tilt-shift](rendering.md#tilt-shift) looks milder at 4K.
- [Reflection probes](rendering.md#reflections) see only the soft light on surfaces, not their shine, so a polished floor looks matte in a mirror.
  A surface shader's glow doesn't show in them either.
- [Light probes](rendering.md#bounced-light) add one bounce per update, so light bounced between walls takes a few seconds to build up, and longer on a GPU that can't trace rays.
- [Height maps](rendering.md#height-and-detail-maps) sink mortar and grooves, but the grooves cast no shadow of their own.
- [AgX](rendering.md#tone-mapping) has Blender's base and Punchy looks, but not the others, such as Golden.
- There's no output for HDR screens.
- [Render scale](rendering.md#graphics-settings) changes how wide bloom and the soft light under skin look: narrower above 1, wider below.
- [Upscaling](rendering.md#upscaling) is AMD FSR or the engine's TAA.
  There's no NVIDIA DLSS or Intel XeSS, and no frame generation.
  FSR works only on Windows and only at a render scale of 1 or less.
- There's no dynamic resolution: the [render scale](rendering.md#graphics-settings) stays where the game sets it, even when frames run long.
- [Particles](views.md#particles) cast no shadow. They can [bounce](views.md#bouncing) off a level floor, but not off the scene, and they can't react to what they hit.
- [Simulated particles](views.md#simulated-particles) step hundreds of thousands of particles on the GPU, with curl noise, attractors, vortices and particles started where others hit or die, collide with the scene's depth and draw as ribbons or models; the models show a frame late and only on Vulkan.
- A model sidecar's [surface shader](rendering.md#a-surface-shader-on-a-model) texture is only checked to exist when the cook runs, so a source that doesn't cook to a texture fails when the model loads.

## Material graphs

- [Material graphs](materials.md) run only at cook time, so a saved graph shows in a running game only after a restart.
- There's no `Triplanar` node, and model sidecars have no `repeat` key for graphs.
- A graph can't read the baked [wear and dirt masks](rendering.md#wear-and-dirt).
- Graph files can't share helpers.
- There's no node editor.

## Content

- Saving a JSON file reloads its catalogs while the game runs, but a model, texture or sound that's already loaded keeps what it has until a restart.
  See [Change it while the game runs](content.md#change-it-while-the-game-runs).
- A saved [scene file](ecs.md#scenes-in-files) shows the next time its scene is built, not in the open one, and some components can't be in one yet.
- Mods can't replace content yet.
  Several content roots can be cooked together, but a name that two of them make is a cook error.
- Models and other content for a [game state](ecs.md#entities-that-belong-to-a-state) stay loaded until you call `content.Models.Unload` or `content.Unload`.

## Cameras and clicking

- Clicks are tested against balls, boxes, capsules and the ground, not a model's triangles.
- A camera can't roll.
- Asymmetric views are a shift, so head tracking and tiled displays can't be done.
- Underwater views look wrong under an orthographic camera.

## Cutscenes and transitions

- There are no [transitions](transitions.md) that move both pictures, such as a push or a slide.

## Audio

- [Audio](audio.md#speakers) never sends anything to the subwoofer of its own; an amplifier that takes the bass out of the other speakers fills it.
- [Headphones](audio.md#headphones-and-other-choices) use one measured dummy head for everybody, and the nearest of its 710 directions, so how well a sound is placed varies from person to person.
- Flat sounds, music and ambiences stay on the two front speakers.
- A browser never plays more than two channels.
- [Reverbs](audio.md#reverb) are shared by whole channels and zones, so a sound in another room echoes as if it were in the camera's.
- There's no echo effect that repeats a sound at a set beat.
- The [compressor](audio.md#keeping-the-mix-from-clipping) and limiter work on the whole mix, not on one channel.
- Turning a channel down doesn't turn down the echoes already ringing.
- [Walls](audio.md#walls-that-muffle-sound) muffle sound but don't lead it round: a sound behind a wall is heard from where it is, not from the nearest doorway.
- [Ducking](audio.md#ducking) follows whether a channel is playing, not how loud it is.
- [Ambience and reverb zones](audio.md#ambience-zones) are boxes and spheres, with no shapes drawn on the ground or sets of grid cells.
- A zone's scattered sounds are panned like any ambience's, not placed inside the zone.

## Physics

- [Physics](physics.md) has no cylinders and no colliders made of several shapes, and a model's own triangles can't move.
- Joints have no motors or springs.
- There are no vehicles.
- Ragdolls can't keep their balance.

## Interfaces

- Touch is read on Windows, but hasn't been tried on a real touch screen.

## Testing

- Recording game events in a run log and checking them in tests is planned; see [Testing](testing.md#planned).

An editor is not planned.
Super is a library, and your code and JSON files are the source of truth.
