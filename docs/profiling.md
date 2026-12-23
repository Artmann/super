# Profiling

A profile tells you why a game is slow: whether the CPU or the GPU is the limit, which render passes cost the most, and which functions take the time.

`--profile` plays to `--ticks`, then measures `--frames` frames (60 by default) and writes a short text report.
The game needs no setup, and game and engine code appear in the same call stacks.
Use a Release build, because Debug timings mean very little.
The profile draws exactly `--size` pixels, which its first line shows.
On a Mac's Retina screen a player's window has twice the pixels each way, so measure what they get with twice the size, such as `--size 3200x1800` for a 1600×900 window.

```
dotnet run -c Release --project examples/Reef -- --seed 7 --ticks 360 --profile reef.txt
```

```
Reef: seed 7, from tick 360, 1280x720, 60 frames

Frame: 13.1 ms on average (76 fps), fastest 1.1, slowest 27.9
  CPU busy       3.68 ms
    Update       2.47 ms  (30 ticks in all)
    Draw         0.19 ms  (the game's Draw, and the interface)
    Render       1.02 ms  (recording and sending the frame to the GPU)
  Waiting        9.47 ms  (for the GPU and the display)
  CPU time       3.61 ms  (the game's thread on the CPU, without sleeps inside the GPU driver)
  Allocated       792 bytes per frame

Limited by the GPU: CPU busy 3.6 ms, GPU busy 7.0 ms per frame, enough for about 143 fps.

GPU: 6.98 ms per frame
  Shadows               2.62 ms   37%
  G-buffer              2.57 ms   37%
  ...

Scene: 6,465 models, 12,432,284 triangles at full detail
Drawn after culling and detail: 5,663,912 triangles for the camera, 4,201,244 for shadows
   80%   6,000 x      1,656  reef/tilapia/tilapia.glb
   12%     240 x      5,989  reef/tuna/tuna.fbx
  ...

   Self   Total  Function
 73.8%   79.7%  Rendition.Renderer.Render
 17.8%   18.1%  Reef.Boids.Update
  ...
```

After that come the most common call stacks.
The report is plain text, so a coding agent can read it and act on it directly.

## Reading it

- **Model draws** counts direct and indirect model draw commands recorded in the last frame across all views.
  An indirect command can end up drawing zero instances.
  The CPU model inventory and triangle totals exclude GPU placements, so use the draw count and GPU pass times when comparing paths.

- Trust the busy times.
  The frame time is CPU busy plus waiting, and waiting for the GPU and the display can keep it near the screen's refresh rate however light the game is.
- CPU time is how long the game's thread really ran on the CPU, as the system counts it.
  It's less than CPU busy when the GPU driver sleeps inside a call, as MoltenVK on a Mac does while it waits for the display to hand back an image, and the verdict line goes by it then.
- The verdict line says what to fix.
  "Limited by the GPU" means draw less or draw it more cheaply, and "limited by the CPU" means look at `Update`, `Draw` and the function table.
- Waiting counts as time in the function table.
  That's why `Renderer.Render` leads it above, so look past it to the functions doing work.
- Time spent in native code, such as the GPU driver, lands on the C# function that called it.
- A profile run differs a little from a normal one.
  It runs in a hidden window with the GPU backend's validation off, and it asks the GPU for timings.

After the GPU's passes comes its memory: what the game uses, what the system lets it use, and how much the GPU has.
Other programs' GPU memory shrinks the game's share.
When it falls under three quarters of the GPU's memory, the report says so, because some of the game's memory may then be in system memory and every pass that reads it is slower than it should be.
Close the other programs before comparing times.

The triangles for shadows are those the sun and the point and spot lights drew that frame.
A light's shadow that stood still is kept from an earlier frame and isn't counted, so a still scene with many shadowed lamps can show far fewer triangles here than you'd expect.
The next line says how many of the lights' shadow tiles that frame drew and how many it kept.
A tile is drawn again when something in it moved, and every frame while an animated character, a plant in the wind or a surface whose [shader moves its vertices](rendering.md#moving-vertices) is in it.

A scene with [visibility ranges](rendering.md#visibility-ranges), fades, [merged models](rendering.md#merged-models) or models hidden behind others gets a line for what was dropped:

```
Left out: 3,920 too far away, 46,210 too small, 212 hidden behind other things, and 2,966 more cast no shadow
```

Too far away is past a fade's end or on the hidden side of a swap with a merged model.
A model with [its own simpler levels](rendering.md#your-own-simpler-models) counts once, as the level it is nearest to, and in the model list each level is its own line, so you see how many copies each level drew.
Too small is under the model's own smallest size or the frame's.
Hidden behind other things is what [occlusion culling](rendering.md#occlusion-culling) left out of the camera's view in the last frame.
The last number is models still drawn whose shadow is past their shadow range.
The line is left out when all four are 0.

## Comparing before and after

Use the same `--seed`, `--ticks` and `--size` for both runs, so they measure the same moment of the same game:

```
dotnet run -c Release --project MyColony -- --seed 42 --ticks 6000 --size 1920x1080 --profile before.txt
# make the change
dotnet run -c Release --project MyColony -- --seed 42 --ticks 6000 --size 1920x1080 --profile after.txt
```

A `.nettrace` file lands next to the report.
Open it in [PerfView](https://github.com/microsoft/perfview) to dig further.

For live figures while playing, press F3 for the engine's [stats panel](interfaces.md#showing-how-the-game-runs): frame rate, CPU and GPU time with the slowest passes, draw calls, triangles and GPU memory.
Vsync is off unless the game or `--vsync` turns it on, so the figure is the frame rate the machine can reach.

## Many-object benchmarks

`tools/ManyObjects` compares the same deterministic prop transforms submitted through `View.Cached` or kept in a [placement buffer](rendering.md#placed-models).
Run on Vulkan with indirect first-instance support.
From the repository root in PowerShell, this runs each case separately and keeps the reports, CSV files and traces:

```powershell
dotnet build tools/ManyObjects -c Release
foreach ($scene in 'city', 'colony', 'forest') {
    foreach ($mode in 'cached', 'gpu') {
        $env:SUPER_SCENE = $scene
        $env:SUPER_PATH = $mode
        dotnet run --no-build -c Release --project tools/ManyObjects -- --seed 28 --ticks 120 --size 1280x720 --frames 60 --profile "captures/$scene-$mode.txt" --check
        if ($LASTEXITCODE) { throw "$scene $mode failed" }
    }
}
```

The tool defaults to `city` and `gpu`.
Its `--check` fails if any measured frame allocates managed memory on the game thread, including renderer work.
Leave it off to collect a baseline while investigating an allocation.
The city has 50,000 boxes across 200 models, and the forest has 200,000 tree and grass cones across ten models.
The colony adds 2,000 individually posed three-joint walkers to 10,000 props across 20 models.
Only the props change submission paths.
The camera is fixed and the sun casts three cascades.
These small meshes stress submission and culling, and the simple rigs exercise draw batching more than skinning.

Before animated batching, a Windows Vulkan run on an i7-11700K and RTX 4060 Ti, at 1280×720 with 120 warm-up frames and 60 measured frames, gave the following results.
Times are milliseconds per frame, CPU is game-thread time, and the three pass columns are part of the GPU total.
Draws are the last frame's recorded model calls and bytes are the average managed allocations per frame on the game thread.

| Scene | Props | CPU | GPU | Game compute | Shadows | G-buffer | Draws | Bytes |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| City | Cached | 60.42 | 29.11 | 0.05 | 8.96 | 5.45 | 856 | 0 |
| City | GPU | 2.08 | 60.13 | 19.07 | 11.02 | 6.26 | 800 | 16 |
| Colony | Cached | 25.78 | 30.24 | 0.01 | 4.88 | 4.19 | 9,832 | 0 |
| Colony | GPU | 6.25 | 34.69 | 4.95 | 5.06 | 3.74 | 9,828 | 0 |
| Forest | Cached | 194.01 | 37.72 | 0.01 | 17.46 | 10.97 | 40 | 0 |
| Forest | GPU | 2.41 | 87.01 | 41.78 | 22.88 | 11.50 | 40 | 0 |

Other work ran on the machine during some measurements, including a solution build during the city GPU run.
A repeat of that case with `--check` recorded zero bytes in all 60 frames, 2.87 ms CPU and 75.93 ms GPU.
All six cases passed a separate `--check` run, with zero allocated bytes across 360 measured frames.
Use these numbers to locate costs and repeat on an idle target machine before choosing a path.
GPU placement reduced CPU work in every scene but added compute work and does not participate in every view.
In this baseline the walkers accounted for most draw calls.
Before reusing draw-order storage and removing per-frame allocations from white balance, probe setup and placement planning, the cached and GPU colony runs allocated 33,944 and 33,664 bytes per frame respectively.

### Jumping jacks

Set `SUPER_SCENE` to `jacks` for 2,000 people exercising on individual mats in 40 rows.
Each has seven joints and a separate pose, with different starting times and speeds.
The renderer batches matching mesh parts automatically, so `SUPER_PATH` has no effect on this scene.

```powershell
$env:SUPER_SCENE = 'jacks'
dotnet run -c Release --project tools/ManyObjects -- --seed 28 --ticks 120 --frames 60 --profile captures/jacks.txt --check
```

On the same machine at 1280×720, comparing the same exercise with the old and new renderers gave these results.
The control used the renderer from `dde77b29` with the new scene.

| Renderer | Last frame's model calls | CPU ms | GPU ms | Shadows ms | G-buffer ms | Bytes/frame |
|---|---:|---:|---:|---:|---:|---:|
| Before batching | 33,413 | 14.06 | 44.78 | 8.14 | 7.89 | 0 |
| Batched | 51 | 13.54 | 44.03 | 6.31 | 7.29 | 0 |

The draw count includes the floor, mats and sun shadows.
Each person still needs a pose and the same vertices shaded.
Display waits dominated both runs, so the timings do not establish a frame-rate improvement.

## What an effect costs

To see what an effect costs, turn it off in [`Graphics`](rendering.md#graphics-settings) and profile again: its pass drops to nothing in the GPU list.
Most passes in the GPU list have a switch:

| Pass in the GPU list | What it is | To make it cheaper |
| --- | --- | --- |
| Sky | Rebuilding the sky's lighting, only on frames where the sky, its sun or its colours changed | Keep the sky still |
| Light probes | Updating the [bounced light](rendering.md#bounced-light)'s probes | Lower `Graphics.Lighting.ProbeQuality`, or turn `Graphics.Lighting.LightProbes` off |
| Reflection probes | Photographing [reflection probes](rendering.md#reflections), one a frame at most | Turn `Graphics.Lighting.Reflections` off |
| Picture cameras | Drawing every [camera's picture](cameras.md#picture-cameras), all of them as one pass | Make the pictures smaller, or give a camera nobody is watching a `Hidden` |
| Planar reflection | Drawing the scene from under the [mirror plane](rendering.md#planar-reflections), only when there is one | Turn `Graphics.Lighting.PlanarReflections` off |
| Clouds | The [clouds](rendering.md#clouds) and their shadow | Turn `Graphics.Atmosphere.VolumetricClouds` off for the cheaper flat layer, or `Clouds` off to drop them |
| Grass scatter, Grass shadows, Grass blades | Growing the frame's [grass](rendering.md#grass) blades, drawing their shadows and drawing them | Lower `Graphics.Drawing.GrassDetail`, or turn `Graphics.Surfaces.Grass` off |

Point and spot lights, subsurface scattering and particles have switches too: `Graphics.Lighting.LocalLights`, `Graphics.Surfaces.Subsurface` and `Graphics.Surfaces.Particles`.

[Simulated particles](views.md#simulated-particles) are stepped, sorted and drawn in the "Glass and particles" pass.
The `Dust` example's fountain of 100,000 takes that pass from 0.12 ms to 0.86 ms at 1920×1080 on an RTX 4060 Ti, and most of that is stepping and sorting, which doesn't shrink with the window.
The `Forge` example's 100,000 raindrops and their splashes take it from 0.17 ms to 1.1 ms at 1280×720.
Fewer particles, a shorter lifetime or a lower `Rate` cost less, since the sort and the steps grow with the pool's `count`.

## Hitches

An average hides a single slow frame, so the report also lists the slowest frames:

```
Stopped until the GPU was idle 0 times in 120 frames. Reflection probe captures: 7.
Slowest frames:
  frame  105     30.8 ms  GPU   23.5 ms  0 idle waits  0 reflection captures
  frame   81     27.9 ms  GPU   22.2 ms  0 idle waits  0 reflection captures
```

An idle wait is the renderer stopping until the GPU has finished everything, as it must to replace something a frame in flight still reads, such as baking a new sky or growing the reflection probes' storage.
A frame with one is a hitch the player feels.
The GPU times arrive a frame or two late, as the GPU finishes after the CPU.

Every measured frame also goes to a `.csv` file next to the report, one line each, with the frame's time and its parts, GPU time, idle waits, reflection probe captures and game-thread allocations in `allocated_bytes`.
A [script](command-line.md#scripted-input) can press a key during the measured frames, so a profile can catch what a change costs as it happens:

```
dotnet run -c Release --project examples/Gallery -- --seed 1 --script dim --ticks 1065 --frames 120 --profile dim.txt
```
