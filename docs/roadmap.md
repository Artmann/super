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
- Levels as JSON are planned; see [Content](content.md#planned).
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

- [Audio](audio.md) is stereo, with no surround.
- There's no echo, reverb or walls that muffle sound.
- [Ducking](audio.md#ducking) follows whether a channel is playing, not how loud it is.
- [Ambience zones](audio.md#ambience-zones) are boxes and spheres, with no shapes drawn on the ground or sets of grid cells.
- A zone's scattered sounds are panned like any ambience's, not placed inside the zone.
- A zone can't choose a reverb or how walls muffle sound.

## The world

- A [system that returns its changes](ecs.md#systems-that-return-their-changes) can still reach the world through a service that holds it, such as `Scenes`, or through a static.
  `Strict` finds one that decides from such state, but not one that writes to it.
- `Always` rules and `Effects` cover only change systems run by `Systems`, not an `ISystem` or code that writes to the world itself.
- `Strict` compares components by their text, so a component that isn't a record and has no `ToString` is compared by its type name only, unless it was changed with `Edit`.
- `changes.Get` doesn't see a component the same changes give with `Add`.
- `ReadOnlyWorld` queries and `Changes.Spawn` go up to four components.
- Change systems run one after another, though their declared effects would let ones that don't overlap run side by side.
- Changes aren't saved, so there's no log of what each system did in a tick and no replay from one.
- [Pairs](ecs.md#entities-that-relate-to-each-other) can't stop at the first few matches for an entity, so a crowd where each has a hundred neighbours is slow even with keys.
  Reef's fish keep their own grid for that.
- A pair holds only the components its relation looks at. Read others with `world.Get`.

## Physics

- [Physics](physics.md) has no mesh or convex colliders, only balls, boxes, capsules and height fields.
- There are no vehicles.
- Ragdolls can't keep their balance.

## Interfaces

- Touch is read on Windows, but hasn't been tried on a real touch screen.

## Testing

- Recording game events in a run log and checking them in tests is planned; see [Testing](testing.md#planned).

An editor is not planned.
Super is a library, and your code and JSON files are the source of truth.
