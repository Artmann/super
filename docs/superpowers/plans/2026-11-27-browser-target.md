# Browser Target Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A game made with Super builds into a folder of static files that runs in a desktop browser and looks as close to the desktop game as the browser allows, so an early version can be shared as a link.

**Architecture:** Rendition stops calling Vulkan directly. It draws through a small GPU layer of our own, shaped like WebGPU, with Vulkan as the first backend and WebGPU as the second. Ray tracing, light baking and FSR stay on Vulkan behind a marked escape hatch. In the browser the game is .NET compiled ahead of time to WebAssembly; the WebGPU backend writes resource calls and one command list a frame to a JavaScript shim. Shaders stay GLSL and are compiled twice, to SPIR-V for Vulkan and through SPIR-V to WGSL for the web. Window, input, audio, physics and content each get a browser version behind the seam they already have or a new small one.

**Tech Stack:** C# / .NET 10, `browser-wasm` with `RunAOTCompilation` (the `wasm-tools` workload), JSImport/JSExport, WebGPU, glslc, spirv-opt, naga, Emscripten 3.1.56 for native libraries, Web Audio, xunit, Roe.

**Spec:** There is no separate design document. The decisions are in "Design" below, and they come from the conversation of 2026-11-27 and the spike in `spikes/web-cube` (its findings are in "What the spike measured"). This plan covers the whole effort as stages. Stages 0 and 1a are written to task level here. Every later stage gets its own task-level plan in `docs/superpowers/plans/`, written when the stage before it has merged, because each one depends on what the earlier ones find.

## Global Constraints

- The desktop game must not change. After every pull request in stages 1 and 2, `--screenshot` shots of Shapes, Hamlet, Courtyard and Reef with the same `--seed`, `--ticks` and `--size` match the shots from `main` before the stage began, and `--validate` reports no new messages.
- Desktop speed must not drop. The CPU frame time of Reef and Hamlet, measured the way `docs/profiling.md` describes, rises by no more than 0.2 ms across the whole of stage 1.
- A running frame allocates nothing, on both backends.
- One stage or sub-stage is one pull request into `main`. Work happens one task at a time in the main checkout: no worktrees, no parallel agents. One review at the end of each pull request, not one per task.
- Braces on every control statement.
- Docs in `docs/` change in the same commit as the code. Engine internals go in `design.md`; what a game maker does goes in a new `docs/web.md` and in `command-line.md`.
- `dotnet roe` is clean before each commit. Vulkan descriptor setup that remains goes through `Descriptors`.
- Conventional commits. No Claude author, no `Co-Authored-By` line, no "Generated with Claude Code" line.
- Every new test is proven able to fail. Rebuild before trusting a result; never pass `--no-build`.
- Fast tests: `dotnet test Super.slnx -c Release --filter "Speed!=Slow&Needs!=GPU"`. Rendering work also runs `dotnet test tests/Rendition.Gpu.Tests -c Release`.
- Every effect the browser can't run has a switch that is off there, and the game still starts. A missing feature never throws at startup.
- The NuGet package stays one package named Super.
- Edit files with the Edit tool, not scripts.

## Review Focus

- A shader edited on desktop that still compiles to SPIR-V but no longer converts to WGSL, or passes a WebGPU limit: the build fails with the shader's name and the limit. Pinned in stage 2.
- A browser with no WebGPU, or a GPU without BC textures: the page says so in a sentence and does not show a blank canvas. Pinned in stage 4.
- A tab sent to the background and brought back after a minute: the game takes one clamped step, sound does not burst, and nothing replays a minute of ticks. Pinned in stage 3.
- The window resized or moved to a display with another pixel ratio while a frame is in flight: targets are remade once and no destroyed texture is used. Pinned in stages 1e and 4.
- A sound asked for before the player has clicked: it is held or dropped by rule, and audio starts cleanly on the first click. Pinned in stage 5.

## What the spike measured

5,000 cubes, one draw each, in a Chromium browser on a desktop GPU.

| | Interpreter | Compiled ahead of time |
|---|---|---|
| 5,000 matrices | about 300 ms | 0.9 ms |
| An empty call into JS | about 500 ns | 46 ns |
| 10,008 commands as separate calls | about 8 ms | 2.8 ms |
| The same as one command list | 1.6 ms | 0.9 ms |

The ahead-of-time build's `_framework` folder was 18 MB, 2.8 MB with brotli. The shader route `glslc` → `spirv-opt --split-combined-image-sampler --resolve-binding-conflicts` → `naga` gave working WGSL, and 54 of the engine's compiled shaders converted as they were. Stage 0 recounted: there are 82, and with the fixes in "Stage 0 findings" every one outside ray tracing, multiview and the material set converts and compiles in Chrome.

## Design

### The GPU layer

The layer lives in `src/Rendition/Gpu/` in namespace `Rendition.Gpu`, and is internal. `Renderer`'s public surface already has no Vulkan types except `RendererOptions.InstanceExtensions` and `CreateSurface`, which stage 1e replaces.

GPU objects are small id structs (`BufferId`, `ImageId`, `ViewId`, `SamplerId`, `ShaderId`, `PipelineId`, `BindGroupId`), not classes, so the browser backend can pass them to JavaScript as numbers.

Drawing is recorded, not called. A `CommandList` writes ints into a reused array, and the device plays it: the Vulkan backend into a `VkCommandBuffer`, the web backend by handing the array to JavaScript in one call. Both backends use the list, so the desktop tests exercise the code the browser runs. If the desktop frame time budget above is broken by this, the Vulkan backend may record straight into the command buffer behind the same `CommandList` methods.

Bindings are named. A pass says `Bind.Image("sceneColor", view)`, and each backend looks the name up in the shader's reflection data. This is what absorbs the binding numbers that move when a combined image sampler is split in two for WGSL.

Per-draw data moves out of push constants into a draw-data storage buffer that the vertex shader indexes by the draw's first instance, on both backends. Small constants for fullscreen and compute passes go through `CommandList.SetConstants(bytes)`: push constants on Vulkan, a ring of uniform data with a dynamic offset on the web. WebGPU's immediates are only in Chrome so far and hold 64 bytes, and 11 shaders need more, so the web sends every constant block through the ring.

Image layouts and barriers are the Vulkan backend's job. Passes declare what they render to and what they bind; the backend works out the transitions. WebGPU has no such thing, so passes can't keep doing it by hand.

What the layer does not offer is asked through `GpuAbilities`: `RayQueries`, `Multiview`, `TextureArraysByIndex` (the one global material set), `ConservativeRaster`, `BcTextures`, `TimerQueries`. Vulkan-only work (ray tracing, baking, FSR) gets the Vulkan device by `device as VulkanGpu` in files listed in one allow-list, and a test fails when any other file imports `Silk.NET.Vulkan`.

### What changes for the browser

| Desktop today | Browser |
|---|---|
| One global material set indexed by material | A bind group per material. Texture arrays by index are behind a flag in Chrome and absent elsewhere |
| Any GPU Vulkan accepts | A GPU with `float32-filterable`, `rg11b10ufloat-renderable`, `texture-compression-bc`, `texture-formats-tier1` and `texture-formats-tier2`; the page names what is missing |
| Push constants | Draw-data buffer and `SetConstants` |
| Ray-traced probes, reflections and baking | Off. `CanTrace` is false, a path the Mac already uses. Light baked on desktop ships with the game and is read as usual |
| Multiview cube capture | One face at a time |
| `CmdBlitImage` for mips (3 users) | A downsample draw, on both backends |
| FSR upscaling | TAA, as on the Mac |
| GLFW window and input | A canvas and DOM events |
| The game owns its loop | The browser calls one frame at a time |
| OpenAL behind `IAudioSink`, mixed on a thread | Web Audio behind `IAudioSink`, mixed on the main thread a little ahead |
| Jolt as a native library | Jolt built with Emscripten and linked in |
| Cooked files read from disk | The same files downloaded into the in-memory file system before the game starts |
| Threads | None in version one |

### Decisions and why

The browser is the only WebGPU target. There is no desktop WebGPU backend through wgpu or Dawn. It would be a third thing to keep working, it offers features browsers lack, and it would not test the JavaScript shim, which is what ships. Browser shots are taken by driving headless Chrome.

Version one has no threads. .NET's browser threads need cross-origin isolation headers that simple hosts don't send, and sharing by link on any host is the point. Content loading already takes its `Start` function as a parameter (`ContentLoader.Start`), so the browser gives it one that runs the work in slices.

Version one is for desktop browsers. Phones lack BC textures and have tighter limits; they are stage 9.

Super stays one assembly. Desktop and browser code sit side by side and are picked with `OperatingSystem.IsBrowser()`, which the trimmer treats as a constant, so the desktop libraries fall away in a browser build. Stage 0 built Super for `browser-wasm` as it is, with three trimmer warnings and no rejected package.

The browser build is trimmed, so Super must say what it reaches by reflection. The game type passed to `HostServices.Build<TGame>` gets `[DynamicallyAccessedMembers(PublicConstructors)]`, because without it the trimmer drops the game's constructor. The JSON in `DevSettings` and `ContentReader` moves to source-generated contexts.

Content is downloaded whole before the game starts, with a progress bar. The engine's file reading stays as it is. Loading only what a state needs comes later.

## Stages

Each stage is at least one pull request. Stage 2 can be done before or between the parts of stage 1; everything else is in order.

| Stage | What it delivers | How we know it's done |
|---|---|---|
| 0 | Answers to the open questions, in `spikes/` | A findings section added to this file, and the design above corrected where an answer changes it |
| 1a | Layer core with Vulkan behind it; the fullscreen pass and tonemap use it | Shots match, GPU tests pass |
| 1b | All post-processing passes on the layer | Same |
| 1c | All compute passes on the layer | Same |
| 1d | Geometry passes, draw-data buffer, material binding | Same, and the frame time budget holds |
| 1e | Targets, uploads, mips, present, capture, timers; `RendererOptions` without Vulkan types | Same |
| 1f | Probe, reflection and sky capture with multiview optional | Same, also with multiview forced off |
| 1g | The fence around Vulkan-only code | The import test passes |
| 2 | Web shader build: every non-ray-tracing shader to WGSL with reflection data and a limits check | The build fails on a shader that doesn't convert; CI runs it |
| 3 | Browser host: Super compiles for `browser-wasm`, canvas window, input, frame-at-a-time loop, content download, `-p:SuperTarget=web` | A game with no renderer runs its ticks in a browser and logs input |
| 4 | WebGPU backend and JS shim | Shapes, then Hamlet, then Courtyard with baked light, drawn in Chrome and compared with desktop shots |
| 5 | Web Audio sink | Forest plays its sounds; no glitches at 60 frames a second |
| 6 | Jolt in the browser | Cannonball runs |
| 7 | Saves, fullscreen, pointer lock, gamepad, touch | Each works in Skylark or Crafting |
| 8 | Size, load time, loading screen, hosting guide, CI | An example is published to a static host from CI and loads from a cold cache in a time we write down and accept |
| 9 | Later, unplanned: phones, threads, loading content by state, push constants when browsers get them | |

### Stage 1: the layer, pass by pass

The old and new ways live side by side until 1g. The layer's Vulkan backend wraps the existing `VulkanContext`, so a pass moved to the layer and a pass not yet moved record into the same frame. Each sub-stage moves a group of passes, deletes what they no longer use from `src/Rendition/Vulkan/`, and updates `design.md`.

The order goes from the simplest users to the hardest. Post-processing passes are all `FullscreenPass` with a few sets. Compute passes add storage images and buffers. Geometry passes add vertex input, the draw-data buffer and materials, and are where the frame time budget is at risk. Capture passes add multiview and cube targets.

In 1d, material binding becomes one small abstraction with two shapes: the global indexed set where `TextureArraysByIndex` is true, and a bind group per material where it isn't. Draws are already grouped by material since the engine performance pass, so the second shape adds one bind per group, not per draw. Surface shaders from material graphs (`RendererAssets.CreateSurfaceShader(byte[] spirv)`) are part of this: the cooker must also write their WGSL in stage 2.

### Stage 2: shaders for two targets

`src/Shaders.targets` gains a second pass that compiles each shader with `-DSUPER_WEB`, splits samplers, converts to WGSL and writes a reflection file (names, groups, bindings, sizes) beside it. The Vulkan build writes the same reflection file from its SPIR-V, so named bindings work on both.

The web variant is compiled with `--target-env=vulkan1.1`, which keeps `discard` a kill instead of demote. The shaders that fail are fixed by cause, as stage 0 found them:

- In the shared GLSL, harmless on Vulkan: `writeonly` storage buffers become plain `buffer`; `isnan` and `isinf` become helpers that test bits; `findLSB` takes an `int` in `reflection_probes.glsl`; the signed `%` in `cloud_noise.comp` is written out.
- `decal.vert` and `decal.frag` pass the `mat4` as four `vec4`s.
- `probe_fold.comp` is built without `-O` for the web, which avoids a naga bug.
- The build adds `diagnostic(off, derivative_uniformity);` to the top of every WGSL fragment shader. Seven shaders sample in branches that Vulkan allows and WGSL's analysis can't prove uniform.
- `paint_filter.comp` and `probe_blend.comp` call a barrier where WGSL sees non-uniform flow, because naga copies the workgroup built-ins into private variables. Stage 2 rewrites those reads to use the entry point's parameters, moves the barriers, or tries Tint for these two.
- The material set (`gbuffer`, `transparent`, `shadow`, `finish`, `overlay`, `grass_ground`, `probe_capture.frag`, and `lighting`, `mirror`, `reflection_capture` for the probe textures) gets a `SUPER_WEB` variant with one material's textures per group, matching stage 1d.
- Constants become a uniform block under `SUPER_WEB`, which also removes the array that `lens_flare_visibility` may not put in immediates.
- Ray queries (5) and multiview (`probe_capture.vert`) are not built for the web.

A check runs over the reflection files and fails the build when a shader passes a WebGPU default limit: 4 bind groups, 16 sampled textures and 16 samplers a stage, 8 storage buffers a stage, 8 colour targets. `lighting.frag` binds 24 textures and 24 samplers once split, so it declares its textures and a few shared samplers separately in GLSL, which Vulkan also accepts. Every other non-baking shader was over only on push-constant bytes.

### Stage 3: the browser host

A seam for the platform goes into `src/Super/Rendering/`: the eight files that use GLFW (`OsWindow`, `GameWindow`, `GlfwInput`, `GamepadPoll`, `WindowCursor`, `WindowInputFeed`, `WindowPlay`, `WindowTouch`) sit behind it, and a browser version feeds the same input types from DOM events. `GameLoop` gets a method that runs exactly one frame, which the desktop loop calls in its `while` and the browser calls from `requestAnimationFrame`, with the time step clamped after a pause.

The JavaScript side lives in `src/Super/Web/` and is copied by `Super.targets` when `SuperTarget` is `web`: `index.html`, the loader with its progress bar, and later the GPU and audio shims. `SuperTarget` already exists and is passed to the cooker as `--target`. A web publish turns on ahead-of-time compilation, writes a manifest of the cooked files, and the loader downloads them into the in-memory file system before calling `Main`.

Things that can't exist in a browser are switched off there with a clear message when asked for: hot reload, the cook process, the CPU profiler, `--record`, and launching other processes.

### Stage 4: the WebGPU backend

`WebGpu : GpuDevice` in `src/Rendition/Gpu/Web/` and `gpu.js` beside the loader. Resource creation is one call each, with descriptions passed as packed ints, not JSON. A frame is one `runCommands` call. Pipelines are created with the async calls during loading so the first frame doesn't stall. Reading pixels back is asynchronous in WebGPU, so the layer's readback is a request that completes on a later frame, on both backends (stage 1e shapes it that way).

Shots come from a page mode that runs a fixed number of ticks with a seed and hands back the canvas as a PNG, driven by headless Chrome from a test marked `[Trait("Needs", "Browser")]`. They are compared with desktop shots taken with ray tracing off, by eye and by an error threshold we set once we see how close they are.

### Stages 5 to 8

Audio already mixes in software and hands samples to an `IAudioSink` (`src/Super/Audio/DeviceOutput.cs`). The browser gets a sink that posts blocks to an `AudioWorklet`, and `DeviceOutput`'s thread becomes a pump called once a frame that keeps about 100 ms mixed ahead. Audio starts on the first click or key, which the loader's "click to play" screen provides.

Physics needs `joltc` built with Emscripten 3.1.56 as a static library and linked with `NativeFileReference`, running its jobs on the one thread. Stage 0 made this work and runs at desktop speed. Stage 6 pins the joltc revision to the JoltPhysicsSharp version, builds it in CI, names the library `joltc.a`, and keeps the fix for the doubled `JPH_ContactListener_SetProcs` prototype until it is fixed upstream.

Saves go through `UserData`, which gets a browser store that survives a reload. Stage 8 measures the download and the time to first frame, trims what the linker can drop, adds the hosting guide (itch.io and any static host), and a CI job that builds one example for the web and runs the browser shot test.

---

## Stage 0: checks before the design is fixed

All of this is throwaway code under `spikes/`, on branch `spike/web-cube`, with no tests and no review. Each task ends by writing what it found into a "Stage 0 findings" section at the end of this file.

### Task 0.1: Triangle winding and the y flip

**Files:**
- Modify: `spikes/web-cube/Game.cs`, `spikes/web-cube/wwwroot/main.js`

- [ ] **Step 1:** Draw one cube with `cullMode: "back"` and `frontFace: "ccw"`, using Rendition's projection (M22 negated) and the cube winding Rendition's `Cube.cs` uses.
- [ ] **Step 2:** Run `dotnet run -c Release` and open `http://127.0.0.1:5310/?cubes=1&cull=back`. Expected: outer faces visible. If the inside shows, try `frontFace: "cw"`.
- [ ] **Step 3:** Write down which front face the web backend must set for Rendition's meshes, and whether naga's y flip can be turned off instead.

### Task 0.2: Texture arrays by index in browsers

- [ ] **Step 1:** Search the WebGPU spec, Chrome status and the gpuweb repository for binding arrays (`binding_array`, "bindless") and their shipping state in Chrome, Firefox and Safari.
- [ ] **Step 2:** If any browser ships them, add a `binding_array<texture_2d<f32>>` test to the spike and run it. Expected: either it draws or the feature is absent.
- [ ] **Step 3:** Write down the answer. Absent in any of the three means the browser uses a bind group per material, as the design assumes.

### Task 0.3: The thirty failing shaders, and naga against Tint

**Files:**
- Create: `spikes/web-cube/convert-engine.sh`

- [ ] **Step 1:** Write the script: for every shader in `src/Rendition/Shaders`, compile with `-DSUPER_WEB`, split samplers, convert with naga, and append failures to `obj/engine/errors.txt`.
- [ ] **Step 2:** Try each fix for the `discard` shaders: `--target-env=vulkan1.1`, and `--target-env=vulkan1.3` followed by a spirv-opt pass. Expected: one of them converts all ten.
- [ ] **Step 3:** Convert the same SPIR-V with Tint (`tint --format wgsl`). Record how many of the 84 each tool converts.
- [ ] **Step 4:** Write down which converter stage 2 uses, the `discard` fix, and the shaders still failing with their error.

### Task 0.4: Shaders against WebGPU's limits

**Files:**
- Create: `spikes/web-cube/limits.sh`

- [ ] **Step 1:** Write the script: run `spirv-cross --reflect` over each split SPIR-V file and print, per shader, the highest set number, and the counts of sampled textures, samplers, storage buffers, storage images and colour outputs.
- [ ] **Step 2:** Run it. Expected: a table; rows over 4 groups, 16 textures, 16 samplers, 8 storage buffers or 8 colour targets are the ones to redesign.
- [ ] **Step 3:** List the render target formats in `src/Rendition/FrameTargets.cs` and the other target files, and mark each as renderable, filterable and blendable in WebGPU, with the feature it needs (`float32-filterable`, `rg11b10ufloat-renderable`, `texture-compression-bc`).
- [ ] **Step 4:** Write down every shader and format that needs a change, and whether shared samplers in GLSL are needed.

### Task 0.5: Super without a renderer in the browser

**Files:**
- Create: `spikes/web-headless/WebHeadless.csproj`, `spikes/web-headless/Program.cs`, `spikes/web-headless/wwwroot/index.html`, `spikes/web-headless/wwwroot/main.js`

- [ ] **Step 1:** Make a `Microsoft.NET.Sdk.WebAssembly` project that references `src/Super/Super.csproj`, with `RunAOTCompilation` on.
- [ ] **Step 2:** In `Program.cs`, build a game the way the tests in `Super.Testing` do (no window, no renderer), spawn a few entities, run 600 ticks and print the tick time.
- [ ] **Step 3:** Publish with `dotnet publish -c Release`. Expected: it builds. Record every package or API the build or the trimmer rejects (the GLFW, OpenAL, Vulkan and diagnostics packages are the suspects).
- [ ] **Step 4:** Open it. Expected: 600 ticks logged. Record what throws at run time: `Task.Run`, `Parallel.For`, `Thread`, reflection in `ContentSchema`, dependency injection.
- [ ] **Step 5:** Put a small cooked content folder in the in-memory file system from `main.js` and load one JSON item and one texture through `Content`. Expected: they load with the engine's file code unchanged.
- [ ] **Step 6:** Write down the size of `_framework` raw and with brotli, the tick time against desktop, and each thing that had to change.

### Task 0.6: Jolt in the browser

**Files:**
- Create: `spikes/web-jolt/`

- [ ] **Step 1:** Find which `joltc` revision JoltPhysicsSharp 2.26.0 binds, and whether the project publishes a WebAssembly build.
- [ ] **Step 2:** Build `joltc` as a static library with the Emscripten version .NET's workload uses (3.1.56), single-threaded.
- [ ] **Step 3:** Reference it from a browser project with `NativeFileReference` beside the `JoltPhysicsSharp` package, drop a box onto a plane for 120 steps and print its height. Expected: it comes to rest on the plane.
- [ ] **Step 4:** Write down whether it works, the size it adds, and the step time against desktop. If it can't be linked, write down why and stop: stage 6 then needs its own decision.

### Task 0.7: Correct the plan

- [ ] **Step 1:** Read the findings together and edit "Design" and "Stages" above where an answer changes them.
- [ ] **Step 2:** Show the user the findings and the changes before stage 1a starts.

---

## Stage 1a: the layer core, with the fullscreen pass on it

Branch `feat/gpu-layer-core` from `main`.

### Task 1: Ids, descriptions and the command list

**Files:**
- Create: `src/Rendition/Gpu/Ids.cs`, `src/Rendition/Gpu/Descriptions.cs`, `src/Rendition/Gpu/CommandList.cs`, `src/Rendition/Gpu/GpuFormat.cs`
- Test: `tests/Super.Tests/Gpu/CommandListTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct BufferId(int Value)`, and the same for `ImageId`, `ViewId`, `SamplerId`, `ShaderId`, `PipelineId`, `BindGroupId`. `Value` 0 means none.
  - `enum GpuFormat` with exactly the formats `src/Rendition` uses today, named as WebGPU names them (`Rgba8Unorm`, `Rgba16Float`, `Depth32Float`, `Bc7RgbaUnorm`, …).
  - `enum Command { BeginRenderPass = 1, EndPass, SetPipeline, SetBindGroup, SetVertexBuffer, SetIndexBuffer, SetViewport, SetScissor, SetConstants, Draw, DrawIndexed, BeginComputePass, Dispatch, PushLabel, PopLabel }`
  - `sealed class CommandList` with one method per command (`void SetPipeline(PipelineId pipeline)`, `void DrawIndexed(int indexCount, int instanceCount, int firstIndex, int baseVertex, int firstInstance)`, `void SetConstants(ReadOnlySpan<byte> bytes)`, `void BeginRenderPass(ReadOnlySpan<ColorTarget> colors, in DepthTarget? depth)`, …), `ReadOnlySpan<int> Words`, and `void Reset()`.
  - `readonly record struct ColorTarget(ViewId View, LoadOp Load, Vector4 Clear)` and `readonly record struct DepthTarget(ViewId View, LoadOp Load, float Clear, bool ReadOnly)`.

- [ ] **Step 1: Write the failing tests**
  - `Records_each_command_as_its_number_followed_by_its_arguments`: `SetPipeline(new(7))` then `DrawIndexed(36, 1, 0, 0, 5)` gives words `[3, 7, 11, 36, 1, 0, 0, 5]`.
  - `SetConstants_stores_bytes_padded_to_whole_words`: 6 bytes give `[9, 6, w0, w1]` with the last two bytes of `w1` zero.
  - `Reset_empties_the_list_and_keeps_its_array`: after `Reset`, `Words.Length` is 0 and recording the same commands again allocates nothing (`GC.GetAllocatedBytesForCurrentThread` unchanged).
  - `EndPass_without_a_begin_throws`: `InvalidOperationException` with message `"EndPass was called with no pass begun."`.
- [ ] **Step 2: Run them.** `dotnet test tests/Super.Tests -c Release --filter "FullyQualifiedName~CommandListTests"`. Expected: fail to compile.
- [ ] **Step 3: Implement the files above.** The word array doubles when full.
- [ ] **Step 4: Run them.** Expected: pass. Break the padding and watch the second test fail, then revert.
- [ ] **Step 5: Commit.** `feat: add GPU layer ids and command list`

### Task 2: Shader reflection data

**Files:**
- Modify: `src/Shaders.targets`
- Create: `src/Rendition/Gpu/ShaderLayout.cs`
- Test: `tests/Super.Tests/Gpu/ShaderLayoutTests.cs`

**Interfaces:**
- Produces:
  - A `<name>.layout.json` beside each compiled `<name>.spv`, written at build time by `spirv-cross --reflect` and reduced to `{ "bindings": [{ "name", "group", "binding", "kind", "count" }], "constantsSize": n, "targets": n }`.
  - `sealed class ShaderLayout` with `static ShaderLayout Parse(ReadOnlySpan<byte> json)`, `bool TryFind(string name, out ShaderBinding binding)`, `int ConstantsSize`.
  - `readonly record struct ShaderBinding(int Group, int Binding, BindingKind Kind, int Count)` and `enum BindingKind { UniformBuffer, StorageBuffer, SampledImage, StorageImage, Sampler, ImageWithSampler, Structure }`.

- [ ] **Step 1: Write the failing tests**
  - `Finds_a_binding_by_the_name_the_shader_gives_it`: parsing a hand-written file with `sceneColor` at group 1 binding 2 returns `(1, 2, ImageWithSampler, 1)`.
  - `An_unknown_name_is_not_found`: `TryFind("nope", …)` is false.
  - `The_built_tonemap_shader_has_a_layout_file`: the file for `tonemap.frag` exists in the build output and contains every sampler name declared in `src/Rendition/Shaders/tonemap.frag`.
- [ ] **Step 2: Run them.** Expected: fail.
- [ ] **Step 3: Add the reflection step to `Shaders.targets` and write `ShaderLayout`.** The step is incremental with the same inputs and outputs rule as the SPIR-V step, and loads through `ShaderSources` like the SPIR-V does.
- [ ] **Step 4: Run them.** Expected: pass.
- [ ] **Step 5: Commit.** `feat: write binding layouts for compiled shaders`

### Task 3: The device and its Vulkan backend

**Files:**
- Create: `src/Rendition/Gpu/GpuDevice.cs`, `src/Rendition/Gpu/GpuAbilities.cs`, `src/Rendition/Gpu/Bind.cs`, `src/Rendition/Gpu/Vulkan/VulkanGpu.cs`, `src/Rendition/Gpu/Vulkan/VulkanPlayer.cs`, `src/Rendition/Gpu/Vulkan/VulkanBindGroups.cs`, `src/Rendition/Gpu/Vulkan/IdTable.cs`
- Test: `tests/Super.Tests/Gpu/IdTableTests.cs`, `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- Consumes: Task 1's ids and `CommandList`, Task 2's `ShaderLayout`, the existing `VulkanContext`, `PipelineFactory` and `Descriptors`.
- Produces:
  - `abstract class GpuDevice : IDisposable` with `GpuAbilities Abilities`, `BufferId CreateBuffer(in BufferDescription description)`, `void Write(BufferId buffer, int offset, ReadOnlySpan<byte> data)`, `SamplerId CreateSampler(in SamplerDescription description)`, `ShaderId CreateShader(string name)`, `PipelineId CreateRenderPipeline(in RenderPipelineDescription description)`, `BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds)`, `void Destroy(…)` for each id, `CommandList BeginCommands()`, `void Run(CommandList commands)`.
  - `readonly struct Bind` with `static Bind Image(string name, ViewId view, SamplerId sampler)`, `static Bind Image(string name, ViewId view)`, `static Bind Buffer(string name, BufferId buffer)`.
  - `sealed class VulkanGpu : GpuDevice` with `VulkanGpu(VulkanContext context)`, `ViewId Adopt(ImageView view)` and `void Play(CommandList commands, CommandBuffer into)`, so passes that have moved and passes that haven't share a frame until stage 1e.
  - `sealed class IdTable<T>` with `int Add(T item)`, `T this[int id]`, `void Remove(int id)`; ids are reused after removal and 0 is never given out.
  - `readonly record struct GpuAbilities(bool RayQueries, bool Multiview, bool TextureArraysByIndex, bool ConservativeRaster, bool BcTextures, bool TimerQueries)`.

- [ ] **Step 1: Write the failing tests**
  - `IdTableTests.Never_hands_out_zero`, `Reuses_an_id_after_it_is_removed`, `Reading_a_removed_id_throws` with message `"Id 3 is not in use."`.
  - `GpuLayerGpuTests.A_fullscreen_draw_through_the_layer_fills_the_target`: create a 4×4 `Rgba8Unorm` target, a pipeline from `fullscreen.vert` and a test fragment shader that writes its constants as colour, record begin pass, set pipeline, `SetConstants` with `(0.25, 0.5, 0.75, 1)`, draw 3, end pass, play it, read the target back. Every pixel is `(64, 128, 191, 255)` within 1.
  - `GpuLayerGpuTests.A_bind_by_a_name_the_shader_lacks_throws` with message `"Shader 'tonemap.frag' has no binding named 'nope'."`.
  - `GpuLayerGpuTests.Validation_reports_nothing_for_a_layer_frame`: the fixture's validation error count is unchanged after the first test's frame.
- [ ] **Step 2: Run them.** Expected: fail.
- [ ] **Step 3: Implement.** `VulkanPlayer` walks `Words` and issues the Vulkan calls; `BeginRenderPass` moves each target to its attachment layout and each image in the bound groups to shader-read, from the layout the backend last left it in. `CreateRenderPipeline` goes through `PipelineFactory`, and set layouts are built from the `ShaderLayout`s through `Descriptors`.
- [ ] **Step 4: Run them, and the whole GPU suite.** Expected: pass.
- [ ] **Step 5: Commit.** `feat: add the GPU layer device with a Vulkan backend`

### Task 4: Move `FullscreenPass` and tonemap onto the layer

**Files:**
- Modify: `src/Rendition/Passes/FullscreenPass.cs`, the tonemap stage's file in `src/Rendition` (find it with a search for `"tonemap.frag"`), `docs/design.md`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- Consumes: Task 3's `GpuDevice`, `Bind`, `VulkanGpu.Adopt` and `VulkanGpu.Play`.
- Produces: a second `FullscreenPass` constructor, `FullscreenPass(GpuDevice device, string fragmentShader, ReadOnlySpan<GpuFormat> targetFormats, bool blend = false)`, and `void Record(CommandList commands, ReadOnlySpan<ColorTarget> targets, ReadOnlySpan<BindGroupId> groups, ReadOnlySpan<byte> constants)`. The Vulkan constructor and `Record` stay until stage 1b has moved their last caller.

- [ ] **Step 1: Take the before shots.** Shapes, Hamlet, Courtyard and Reef with `--screenshot --validate --seed 1 --ticks 120 --size 1280x720` on `main`, kept outside the repository.
- [ ] **Step 2: Write the failing test.** `Tonemap_through_the_layer_matches_the_picture_from_before`: the fixture's standard scene captured with the layer path equals the capture with the old path, byte for byte.
- [ ] **Step 3: Move tonemap.** Its set becomes a bind group made with `Bind.Image` by name; its record call writes to the frame's `CommandList`, played into the frame's command buffer where the old call was.
- [ ] **Step 4: Run the test, the GPU suite and the four shots.** Expected: tests pass, shots are identical to step 1, validation messages unchanged.
- [ ] **Step 5: Measure.** Reef and Hamlet CPU frame time before and after, as `docs/profiling.md` describes. Expected: within noise. Write the numbers in the pull request.
- [ ] **Step 6: Update `docs/design.md`** with a "GPU layer" section: what it is, why commands are recorded, named bindings, and that passes move over stage by stage. Run `dotnet roe`.
- [ ] **Step 7: Commit.** `refactor: draw the tonemap pass through the GPU layer`

### Task 5: Pull request

- [ ] **Step 1:** Run everything CI runs with `--filter "Needs!=GPU"`, then the GPU suite.
- [ ] **Step 2:** Open the pull request: what the layer is and why, how it was tested, the frame time numbers, and that only tonemap uses it so far. Nothing on screen changes, so no pictures.
- [ ] **Step 3:** One review of the whole branch, fixes, then write the task-level plan for stage 1b.

## Stage 1b: every fullscreen pass on the layer

Branch `feat/gpu-layer-fullscreen` from `main` once stage 1a's pull request is merged, or stacked on `feat/gpu-layer-core` until then.

Stage 1b moves every caller of `FullscreenPass`'s Vulkan constructor, which is more than post-processing: lighting, reflections, subsurface scattering, the occlusion passes, TAA and the two FSR helper passes are fullscreen passes too, and moving them all lets the old constructor and `Record` go at the end. The lens flare's quads have vertex input, so `LensFlareDraw` waits for stage 1d. Paint's filter is a compute pass and waits for 1c; only its composite moves here. FSR itself is AMD's code and stays outside the layer.

Each pass moves the way tonemap did: its own sets become bind groups made by name, made again where its sets were written (always while the GPU is idle), and the sets of passes that haven't moved are adopted.

### Task 1: An adopted target, then the rest of post-processing

**Files:**
- Create: `src/Rendition/Gpu/Vulkan/AdoptedTarget.cs`
- Modify: `src/Rendition/Passes/TonemapPass.cs`, `src/Rendition/Passes/BloomPass.cs`, `src/Rendition/Passes/DepthOfFieldPass.cs`, `src/Rendition/Passes/PaintPass.cs`, `src/Rendition/PostStage.cs`, `src/Rendition/Gpu/GpuFormat.cs` if a format is missing
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- Produces: `sealed class AdoptedTarget(VulkanGpu gpu) : IDisposable` with `ViewId For(RenderTarget target, Extent2D extent)`, which adopts again only when the view, the image or the size changed, comparing fields (Silk's `Extent2D.Equals` boxes). Tonemap's `_ldr` cache moves into it. Every pass below that draws to a target it doesn't own uses one per target.

- [ ] **Step 1: Write the failing tests.**
  - `An_adopted_target_gives_the_same_id_until_the_image_changes`: two `For` calls with the same target give the same id; a new `RenderTarget` of the same size gives a different one, and the old id is released (`Release` was called, so drawing to it throws).
  - `A_blended_pass_adds_onto_what_the_target_held`: a target uploaded with a pattern, a `FullscreenPass` with `blend: true` drawing a constant colour with `LoadOp.Load`, read back as the pattern plus the colour within 1.
- [ ] **Step 2: Run them.** Expected: fail to compile.
- [ ] **Step 3: Write `AdoptedTarget` and move tonemap onto it.** Then move bloom (down and up chains, one group per mip, made in `WriteSets`), depth of field (CoC, blur with two targets, the blended combine) and paint's composite. Where a pass is drawn more than once a frame with different groups, one `CommandList` records all its draws and is played once.
- [ ] **Step 4: Run the GPU suite and the shots** (Shapes, Hamlet, Courtyard, Reef; seed 1, 120 ticks, 1280x720, `--validate`). Expected: tests pass, Shapes and Courtyard byte-identical to `main`, Hamlet and Reef within the PSNR of two runs of `main`, no validation messages. Also a shot of an example with depth of field and one with paint on, since the default shots may not show them.
- [ ] **Step 5: Measure** Reef and Hamlet CPU frame time and allocation per frame as stage 1a did. Expected: within noise, no new bytes per frame.
- [ ] **Step 6: Commit.** `refactor: draw bloom, depth of field and paint through the GPU layer`

### Task 2: Resolve, FSR's helpers and finish

**Files:**
- Modify: `src/Rendition/ResolveStage.cs`, `src/Rendition/Passes/FsrPass.cs`, `src/Rendition/FinishStage.cs`, `src/Rendition/Gpu/GpuFormat.cs`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- Consumes: Task 1's `AdoptedTarget`.
- Produces: `GpuFormat` gains the swapchain formats the window can pick (`Bgra8UnormSrgb`, `Bgra8Unorm`, `Rgba8UnormSrgb`), mapped to and from Vulkan in one place.

- [ ] **Step 1: Write the failing test.** `Every_swapchain_format_the_window_can_pick_maps_to_a_gpu_format`: each format `Swapchain` can choose maps to a `GpuFormat` and back to itself.
- [ ] **Step 2: Run it.** Expected: fail.
- [ ] **Step 3: Move TAA, FSR's motion and exposure passes, and finish.** Finish draws into the swapchain image, which is adopted each frame through an `AdoptedTarget` per swapchain image; its third group is the window's resources set, adopted.
- [ ] **Step 4: Run the GPU suite, the shots with `--graphics` set to use TAA and to use FSR, and measure.** Expected as in Task 1.
- [ ] **Step 5: Commit.** `refactor: draw TAA, FSR's helpers and finish through the GPU layer`

### Task 3: Lighting and occlusion

**Files:**
- Modify: `src/Rendition/LightingStage.cs`, `src/Rendition/OcclusionStage.cs`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

- [ ] **Step 1: Write the failing test.** `A_pass_with_two_targets_writes_both`: a `FullscreenPass` through the layer with two `Rgba16Float` targets and a test shader writing a different constant to each; both read back as their constant. (Lighting, AO and its blur write two targets.)
- [ ] **Step 2: Run it.** Expected: fail if two targets don't play, else pass and note it.
- [ ] **Step 3: Move reflections, lighting, the two subsurface blurs, AO, its blur and its temporal pass.** Their push constants go through `SetConstants`. The lighting pass's probe and shadow sets are adopted.
- [ ] **Step 4: Run the GPU suite, the shots, a shot with AO's `ScreenBounce` on and one of an example with subsurface scattering, and measure.** Expected as in Task 1. Lighting is where the per-frame cost is most at risk; write the timings in the ledger.
- [ ] **Step 5: Commit.** `refactor: draw lighting and occlusion through the GPU layer`

### Task 4: Delete the old fullscreen path

**Files:**
- Modify: `src/Rendition/Passes/FullscreenPass.cs`, `docs/design.md`, and whatever `dotnet roe` reports as dead after it

- [ ] **Step 1:** Delete the Vulkan constructor and `Record(CommandBuffer, …)`, and the descriptor kit layouts nothing uses any more. Run `dotnet roe`; delete what it reports dead.
- [ ] **Step 2:** Update `design.md`'s GPU layer section: which passes are on the layer, `AdoptedTarget`, and what waits for 1c and 1d.
- [ ] **Step 3:** Run CI's tests and the GPU suite. Expected: pass, with only the known `LiveProbeTests` allocation failure that `main` also has.
- [ ] **Step 4: Commit.** `refactor: remove the old fullscreen pass path`

### Task 5: Pull request

- [ ] **Step 1:** Open the pull request: what moved, the frame time and allocation numbers, the shot comparison, what still draws the old way. Nothing on screen changes, so no pictures.
- [ ] **Step 2:** One review of the whole branch, fixes, then write the task-level plan for stage 1c.

## Stage 1c: every compute pass the browser runs, on the layer

Branch `feat/gpu-layer-compute`, stacked on `feat/gpu-layer-fullscreen` until that merges.

Stage 1c moves the compute passes that also run in the browser: the exposure meter, paint's filter, the grade LUT, the lens flare's visibility, the light clusters, the atmosphere, the sky's light, the clouds, the volumetric fog, the probe volume's blend, fold, invalidate and sample passes, and the reflection and environment filters. Some passes stay where they are:

- The ray-traced passes stay on Vulkan, because the browser has no ray queries: `probe_trace`, `trace_debug`, every `bake_*` pass, and `ProbeTestHooks`. Stage 1g fences them in.
- Grass's scatter feeds its indirect draws, so it moves with them in 1d.
- Image clears and copies (`CellVolume`, `HeldPicture`) are uploads and move in 1e.

WebGPU makes every dispatch see what the dispatch before it wrote. The Vulkan player does the same with one global memory barrier after each dispatch. That barrier makes compute writes visible to every later compute, vertex, fragment, indirect and transfer read. Passes stop placing their own barriers between dispatches. A barrier per dispatch may cost more than the hand-placed ones, and Task 4 measures it.

### Task 1: Compute in the layer

**Files:**
- Create: `src/Rendition/Passes/ComputePass.cs`
- Modify: `src/Rendition/Gpu/Bind.cs`, `src/Rendition/Gpu/Descriptions.cs`, `src/Rendition/Gpu/CommandList.cs`, `src/Rendition/Gpu/CommandWords.cs`, `src/Rendition/Gpu/GpuDevice.cs`, `src/Rendition/Gpu/Vulkan/VulkanGpu.cs`, `src/Rendition/Gpu/Vulkan/VulkanPlayer.cs`, `src/Rendition/Gpu/Vulkan/VulkanBindGroups.cs`, `docs/design.md`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- Produces:
  - `readonly ref struct ComputePipelineDescription { required ShaderId Shader }`, `GpuDevice.CreateComputePipeline(in ComputePipelineDescription)`, and on `VulkanGpu` an overload with `ReadOnlySpan<DescriptorSetLayout> borrowed`, as for render pipelines.
  - `BufferId VulkanGpu.Adopt(Silk.NET.Vulkan.Buffer buffer, long size)` and `Release(BufferId)`.
  - `ViewId VulkanGpu.AdoptStorage(ImageView view, Image image, Extent2D extent)`, for an image that rests in `General`. Sampled binds of such a view write `General` into the descriptor, and render passes refuse it.
  - `Bind.Buffer(string name, BufferId buffer)` for uniform and storage buffers, and `Bind.StorageImage(string name, ViewId view)`.
  - `CommandList.ClearBuffer(BufferId buffer, int offset, int size)`, valid only outside a pass, as in WebGPU.
  - `sealed class ComputePass(GpuDevice device, string shader, ReadOnlySpan<DescriptorSetLayout> borrowed = default)` with `PipelineId Pipeline` and `Record(CommandList commands, ReadOnlySpan<BindGroupId> groups, ReadOnlySpan<byte> constants, int x, int y, int z)`. It records one dispatch in its own compute pass. `RecordMore` adds a dispatch to the open pass for passes that dispatch a loop.

- [ ] **Step 1: Write the failing tests.**
  - `A_compute_pass_writes_a_storage_image`: an `Rgba8Unorm` image adopted with `AdoptStorage`, a test shader that writes `(x/255, y/255, 0, 1)`, read back exactly.
  - `A_dispatch_sees_what_the_dispatch_before_it_wrote`: dispatch one writes `i` into a 4096-int storage buffer, and dispatch two, in the same compute pass, writes `buffer[i] * 2` into a second buffer. Read back as `2i` for every `i`. Prove the test can fail: remove the player's barrier and watch it fail, on validation messages at least.
  - `A_cleared_buffer_reads_zero_where_it_was_cleared`: fill a buffer with 0xFF and clear bytes 256 to 511. Those read back as zero and the rest as 0xFF.
  - `A_storage_image_can_be_sampled_by_the_next_pass`: a compute pass writes a colour, then a `FullscreenPass` samples the same view into a target, which reads back as that colour with 0 validation messages.
  - `A_render_pass_refuses_a_storage_view`: `Assert.Throws<InvalidOperationException>` with a message naming `AdoptStorage`.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write the layer's compute.** Write the pipeline, the buffer and storage-view tables, both bind kinds in `VulkanBindGroups`, and `Dispatch`, `BeginComputePass`, `ClearBuffer` and the per-dispatch barrier in the player. Then write `ComputePass`.
- [ ] **Step 4: Run the tests and the CI tests.** Expected: pass, with no validation messages.
- [ ] **Step 5: Commit.** `feat: run compute passes through the GPU layer`

### Task 2: Exposure, paint, grade, flare visibility and clusters

**Files:**
- Modify: `src/Rendition/Vulkan/ExposureMeter.cs`, `src/Rendition/Passes/PaintFilter.cs`, `src/Rendition/Vulkan/GradeLut.cs`, `src/Rendition/Passes/LensFlareVisibility.cs`, `src/Rendition/LocalLightShadows.cs`, and the images they write, which now rest in `General` through `AdoptStorage`

**Interfaces:**
- Consumes: Task 1's `ComputePass`, `Bind.Buffer`, `Bind.StorageImage`, `ClearBuffer`.

- [ ] **Step 1: Move each pass.** Each pass's own set becomes a bind group made by name, made again where its sets were written. The frame set is adopted. Each pass's `CmdFillBuffer` becomes `ClearBuffer`, and its hand-placed barriers between its own dispatches go. A barrier toward a reader outside the layer stays until that reader moves.
- [ ] **Step 2: Run the GPU suite and the shots** with seed 1, 120 ticks, 1280x720, `--validate`: Shapes, Courtyard, Hamlet, Reef and Wax, with TAA and with FSR. Add a shot with paint on and one with a grade LUT. Expected: Shapes, Wax and Courtyard (TAA) are byte-identical to the branch's base, and the others are within the base's own PSNR from run to run, with 0 validation messages. Exposure adapts over ticks, so a mismatch in exposure shows as a whole-picture brightness shift.
- [ ] **Step 3: Commit.** `refactor: run exposure, paint, grading, flare visibility and clusters through the GPU layer`

### Task 3: Sky, clouds and fog

**Files:**
- Modify: `src/Rendition/Vulkan/SkyAtmosphere.cs`, `src/Rendition/Passes/SkySh.cs`, `src/Rendition/Vulkan/CloudNoise.cs`, `src/Rendition/Vulkan/CloudPasses.cs`, `src/Rendition/Vulkan/CloudSets.cs`, `src/Rendition/Vulkan/VolumetricFogVolume.cs`, `src/Rendition/Vulkan/FogInjectSets.cs`

- [ ] **Step 1: Move the three atmosphere passes, the sky's light, the four cloud passes, and fog's inject and integrate passes** the way Task 2 moved its passes. The 3D fog and noise volumes are adopted with `AdoptStorage`, and the layer doesn't care what dimension a view has.
- [ ] **Step 2: Run the GPU suite and the shots,** adding the skies example with clouds and an example with fog volumes (see the fog volumes memory: probe-lit fog). Expected: as in Task 2.
- [ ] **Step 3: Commit.** `refactor: run the sky, clouds and fog through the GPU layer`

### Task 4: Probes and reflections, then measure

**Files:**
- Modify: `src/Rendition/Vulkan/ProbeVolumePasses.cs`, `src/Rendition/Vulkan/ProbeVolumeAtlases.cs`, `src/Rendition/Vulkan/ReflectionFilter.cs`, `src/Rendition/Vulkan/CubeShader.cs`, `src/Rendition/Vulkan/EnvironmentCube.cs`, `src/Rendition/Vulkan/ReflectionProbes.cs`

- [ ] **Step 1: Move the probe volume's blend, fold, invalidate and sample passes, and the environment, reflection probe, reflection sky and filter passes.** `ProbeTracePass` keeps writing the same atlases on Vulkan. Its hand-placed barriers stay, and the atlases it writes rest in `General` as before.
- [ ] **Step 2: Run the GPU suite and the shots,** adding Crypt (live probes) and an example with reflection probes. Expected: as in Task 2.
- [ ] **Step 3: Measure the GPU and CPU frame time** of Reef, Hamlet and Crypt at seed 7, 420 ticks, 300 frames, with `--profile`, against the branch's base, and allocation per frame as earlier stages did. Expected: GPU passes within 0.05 ms, CPU frame time within noise, and no new bytes per frame. If the per-dispatch barrier costs more, the player skips it between two dispatches whose groups write nothing the second reads, so passes still don't place barriers. Write the timings in the ledger.
- [ ] **Step 4: Commit.** `refactor: run the probe volume and reflection filters through the GPU layer`

### Task 5: Delete the old compute path and open the pull request

**Files:**
- Modify: `src/Rendition/Vulkan/PipelineFactory.cs`, `src/Rendition/Vulkan/VulkanExtensions.cs`, `docs/design.md`, and whatever `dotnet roe` reports as dead

- [ ] **Step 1:** Delete what only the moved passes used, such as `BeginHistoryCompute` and the compute layouts. `PipelineFactory.CreateCompute` stays only if the ray-traced passes still call it. Run `dotnet roe` and delete what it reports dead.
- [ ] **Step 2:** In `design.md`, describe compute on the layer: storage views resting in `General`, the barrier per dispatch, and which compute passes stay on Vulkan and why.
- [ ] **Step 3:** Run CI's tests and the GPU suite. Expected: they pass, apart from the known `LiveProbeTests` allocation failure that `main` also has. Commit with `refactor: remove the old compute pass path`.
- [ ] **Step 4:** Open the pull request. Write what moved, what stays and why, the timings and the shot comparison, with no pictures. Then run one review of the whole branch, fix what it finds, and write the task-level plan for stage 1d.

## Stage 1d: geometry passes on the layer

Stage 1d is three pull requests, because each is a separate risk:

- 1d1 teaches the layer to draw meshes and moves the small instanced passes.
- 1d2 moves the scene's draws, where the frame time budget is at risk.
- 1d3 moves grass, with its scatter and indirect draws.

Branches are `feat/gpu-layer-draws`, `feat/gpu-layer-scene` and `feat/gpu-layer-grass`. Each is stacked on the one before, and the first is on `feat/gpu-layer-compute`.

Some passes stay where they are:

- The multiview cube captures (probe capture, reflection capture) move in 1f, which makes multiview optional.
- `TexelDraw` bakes with conservative raster on Vulkan only, and stage 1g fences it in.
- Mesh and instance buffers are still made and uploaded outside the layer and adopted, until 1e.

Three decisions, taken here against the design above:

- Per-draw constants go through `CommandList.SetConstants`, not a new draw-data buffer. On Vulkan that stays push constants, so desktop speed and shaders don't change. On the web it is the uniform ring with one dynamic offset a batch.
  - Instances are already in a storage buffer that the vertex shader reads by its instance index, which includes the first instance on both APIs.
  - What remains is the 64-byte `Draw` block, which is per batch.
  - WGSL has no base-instance built-in, so a draw buffer couldn't be indexed by it anyway.
  - If the ring is slow in the browser, stage 4 moves the block into the instance records.
- Material binding becomes `MaterialBinding` with `BindGroupId For(MaterialHandle material)`. The draw loop binds group 1 only when the answer changes.
  - In 1d there is one implementation, `GlobalMaterialBinding`, which returns the adopted global set for every material.
  - The per-material shape comes with the `SUPER_WEB` material shaders in stage 2, because without them nothing on desktop can draw with it or test it.
- WebGPU has no `clearAttachments`, so a shadow atlas tile is cleared by a depth-only draw of `depth_clear.vert`. It is a fullscreen triangle at the far depth, with compare Always, in the tile's viewport.

### Stage 1d1, Task 1: Drawing meshes in the layer

**Files:**
- Create: `src/Rendition/Shaders/test_mesh.vert`, `src/Rendition/Shaders/test_mesh.frag`
- Modify: `src/Rendition/Gpu/Descriptions.cs`, `src/Rendition/Gpu/CommandList.cs`, `src/Rendition/Gpu/Vulkan/VulkanGpu.cs`, `src/Rendition/Gpu/Vulkan/VulkanPlayer.cs`, `src/Rendition/Vulkan/PipelineFactory.cs`, every `RenderPipelineDescription` caller, `docs/design.md`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`, `tests/Super.Tests/Gpu/CommandListTests.cs`

**Interfaces:**
- Produces, shaped like WebGPU:
  - `enum VertexFormat { Float32, Float32x2, Float32x3, Float32x4, Uint32, Uint8x4, Unorm8x4 }`
  - `readonly record struct VertexAttribute(int Location, VertexFormat Format, int Offset)`
  - `readonly record struct VertexLayout(int Stride, bool PerInstance, VertexAttribute[] Attributes)`
  - `enum CullMode { None, Back, Front }`
  - `enum CompareFunction { Always, Greater, GreaterEqual, Equal }`
  - `readonly record struct DepthState(GpuFormat Format, CompareFunction Compare, bool Write)`
  - `enum BlendFactor` (the factors decals and transparency use) and `readonly record struct BlendState(BlendFactor ColorSource, BlendFactor ColorTarget, BlendFactor AlphaSource, BlendFactor AlphaTarget)`, with `static BlendState Premultiplied`
  - `readonly record struct ColorTargetState(GpuFormat Format, BlendState? Blend = null, bool Writes = true)`
- `RenderPipelineDescription` changes:
  - `ColorFormats` and `Blend` are replaced by `Targets`, a list of `ColorTargetState`.
  - It gains `Vertices` (vertex layouts), `DepthState? Depth`, `CullMode Cull` (default `None`) and `Overrides`, the specialization constant values by id, which are WebGPU's override constants.
- `CommandList` gains `SetViewport(float x, float y, float width, float height)` and `SetScissor(int x, int y, int width, int height)`, both valid only inside a render pass. The existing `SetVertexBuffer`, `SetIndexBuffer` (32-bit indices only), `Draw` and `DrawIndexed` are now played.
- Topology stays triangle lists, counter-clockwise front faces. A render pass sets the full target as its viewport and scissor when it begins, as WebGPU does.

- [ ] **Step 1: Write the failing tests** in `GpuLayerGpuTests`. Each uses `test_mesh.vert` (position plus a per-instance offset and colour) and `test_mesh.frag`, at 64×64:
  - `The_nearer_of_two_triangles_wins_the_depth_test`: two full-target triangles at depth 0.25 and 0.75, drawn in both orders, with reversed-Z Greater. The centre reads as the 0.75 triangle's colour both times.
  - `A_back_facing_triangle_is_culled_unless_culling_is_off`: a clockwise triangle draws nothing with `CullMode.Back` and its colour with `None`.
  - `Each_instance_reads_its_own_attributes`: four instances of a quarter-size quad, each with its own offset and colour from a per-instance vertex buffer. Each quadrant reads its own colour.
  - `An_indexed_draw_uses_the_index_buffer_and_first_instance`: a quad drawn from 4 vertices and 6 indices, with first instance 2. It reads instance 2's colour.
  - `A_scissor_keeps_the_draw_inside_its_rectangle`: a full-target draw under a 16×16 scissor at (8, 8). Pixels outside keep the clear colour.
  - `A_target_whose_writes_are_off_keeps_what_it_held`: two targets, the second with `Writes = false`. The second reads its clear colour.
  - `An_override_constant_changes_what_the_shader_does`: `test_mesh.frag` outputs blue when constant 0 is 1. Draw with `Overrides = [1]` and with `[0]`.
  - Extend `Recording_and_playing_a_pass_again_allocates_nothing` with an indexed, instanced draw.
  - In `CommandListTests`: `Setting_a_viewport_outside_a_render_pass_throws` checks that the message names the command.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write it.**
  - `PipelineFactory`'s `PipelineDescription` takes the vertex layouts, depth, cull, per-target blend and write masks, and specialization values from the layer's description.
  - Existing callers of `PipelineDescription` keep their meaning, and the CPU-side tests that cover it still pass.
  - The player binds vertex and index buffers, draws, and sets the viewport and scissor.
  - `FullscreenPass` and its callers move to `Targets`.
- [ ] **Step 4: Run the new tests and the CI tests.** Expected: they pass, with 0 validation messages. Prove each test can fail: for example, flip `CullMode` in the player, or skip the scissor, and watch the test fail.
- [ ] **Step 5: Commit.** `feat: draw meshes through the GPU layer`

### Stage 1d1, Task 2: The instanced passes

**Files:**
- Modify: `LinePass.cs`, `OverlayPass.cs`, `GridOverlayPass.cs`, the lens flare draw, `ParticlePass.cs`, `DecalPass.cs` and `ProbeDebugPass.cs` (in `src/Rendition/Passes/` or wherever they live), and the sets they bind

**Interfaces:**
- Consumes: Task 1's description and commands. It also uses `VulkanGpu.Adopt(Buffer, long)` for each instance buffer and `Adopt(DescriptorSet)` with borrowed layouts for sets the layer can't make yet.

- [ ] **Step 1: Move each pass.**
  - A pass's instance buffer is adopted once for each ring slot.
  - Its own sets become bind groups made by name where the layer can make them. Where it can't, they are adopted with their layout lent, and the ledger says why for each one.
  - Push constants become `SetConstants`.
  - Its hand-recorded rendering begin and end become `BeginRenderPass` and `EndPass` on adopted targets.
- [ ] **Step 2: Run the GPU suite and the shots** with seed 1, 120 ticks, 1280×720, `--validate`.
  - Use Shapes, Courtyard, Hamlet and Reef, plus a scene for each moved pass: lines and the grid overlay from the debug drawing examples, the overlay from a UI showcase, decals, particles and the lens flare.
  - Expected: byte-identical to the branch's base where the base is identical from run to run, and otherwise within the base's own PSNR from run to run, with 0 validation messages.
- [ ] **Step 3: Commit.** `refactor: run the instanced passes through the GPU layer`

### Stage 1d1, Task 3: Pull request

- [ ] Delete what only the moved passes used (`dotnet roe`), update `design.md`, run CI's tests and the GPU suite, then open the pull request. Write what moved, what stays and the shot comparison, with no pictures. Run one review of the whole branch and fix what it finds.

### Stage 1d2, Task 1: Measure first

- [ ] Measure the CPU frame time of Reef and Hamlet, as `docs/profiling.md` describes, at seed 7, 420 ticks and 300 frames. Measure it on the base of 1d2 and on `main` before stage 1 began (the stage's budget is 0.2 ms over `main`). Write both in the ledger, along with the draw call count for each.

### Stage 1d2, Task 2: Material binding and the scene draws

**Files:**
- Create: `src/Rendition/Passes/MaterialBinding.cs`
- Modify: `SceneDraws.cs`, the G-buffer, shadow, transparent and mirror passes, `MeshAssets.cs`, and the material assets
- Test: `tests/Rendition.Gpu.Tests/`, which already covers G-buffer, shadow, transparency, mirrors and surface shaders

**Interfaces:**
- Produces:
  - `abstract class MaterialBinding { BindGroupId For(MaterialHandle material); }` and `sealed class GlobalMaterialBinding : MaterialBinding`.
  - A mesh carries `BufferId Vertices, Indices`, adopted when it is made and released when it is destroyed.
  - `SceneDraws.Record` takes a `CommandList`, not a `CommandBuffer`.
- Consumes: Task 1 of 1d1.

- [ ] **Step 1: Write the failing test** `A_mesh_destroyed_and_made_again_draws_without_validation_errors`: make, draw, destroy, then make a mesh of another size and draw it. Watch it fail by not releasing the adopted buffers, with the layer's live buffer count read through a test hook.
- [ ] **Step 2: Move the scene draws.**
  - `SceneDraws.Recorder` records `SetPipeline`, `SetVertexBuffer` and `SetIndexBuffer` only when they change, plus `SetBindGroup(1, binding.For(material))` when that changes, and `SetConstants` and `DrawIndexed` per batch.
  - The G-buffer, shadow, transparent and mirror pipelines, and every surface shader's six, are layer pipelines with the frame set's and pass sets' layouts lent. Live reload keeps working, because the layer's pipelines are `LivePipeline`s. Show it with the existing reload test.
  - Shadow tiles clear with `depth_clear.vert` (see the decisions above).
  - The depth-first round stays.
- [ ] **Step 3: Run the GPU suite and the shots,** adding Crypt and Skylark (skinned draws) and an example with a material graph. Expected: as in 1d1 Task 2.
- [ ] **Step 4: Measure again** as in Task 1. Expected: within the budget.
  - If the recording costs more, the Vulkan backend gets a `CommandList` mode that records straight into the command buffer behind the same methods, as the design allows. Tests run both modes.
  - Write the timings in the ledger.
- [ ] **Step 5: Commit.** `refactor: draw the scene through the GPU layer`

### Stage 1d2, Task 3: Pull request

- [ ] As 1d1 Task 3, with the timings from Tasks 1 and 2 in the description.

### Stage 1d3, Task 1: Grass

**Files:**
- Modify: the grass stage, its pipelines and field, the grass scatter's compute pass, and `CommandList` and `VulkanPlayer` for `DrawIndirect`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs` and the existing grass GPU tests

**Interfaces:**
- Produces: `CommandList.DrawIndirect(BufferId buffer, int offset)`, which reads the four ints WebGPU and Vulkan share. An indirect buffer written by a dispatch is visible to the draw through the per-dispatch barrier from 1c.

- [ ] **Step 1: Write the failing test** `An_indirect_draw_draws_as_many_instances_as_a_dispatch_wrote`: a compute pass writes `(6, 2, 0, 0)` into a buffer, and an instanced quad draw of `test_mesh` reads it. Two quadrants show and the other two stay clear.
- [ ] **Step 2: Move the scatter, the ground draws, the blade draws and the grass shadow.** The grass set's per-ring-slot copies become bind groups, one for each ring slot.
  - With the blades in the layer, the G-buffer and the cascades begin their passes through it, and `ShadowPass.BeginOver` goes. Until then their lists hold draws with no begin-pass word, played into rendering begun by hand, which a WebGPU encoder would reject.
  - The light and reflection probes' cube captures do the same, for multiview. They need a pass per face, or a layer pass with view masks, before 1f; decide which here.
- [ ] **Step 3: Run the GPU suite and the shots,** adding the grass example. Expected: as in 1d1 Task 2.
- [ ] **Step 4: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: draw grass through the GPU layer`.

## Stage 1e: targets, uploads, mips, present, capture, timers

Today the layer makes only samplers, shaders, pipelines and bind groups. Every image and buffer is made outside it and adopted. Stage 1e is five pull requests, simplest first, each stacked on the one before. The first is on `feat/gpu-layer-grass`.

| Part | Branch | What moves |
|---|---|---|
| 1e1 | `feat/gpu-layer-mips` | The three `CmdBlitImage` mip chains become downsample draws, and glass's scene copy becomes a draw |
| 1e2 | `feat/gpu-layer-timers` | `GpuTimer` and `GpuWorkCounter` mark passes through the layer, as WebGPU's `timestampWrites` do |
| 1e3 | `feat/gpu-layer-present` | Acquire, present and capture go behind a `GpuSurface`; capture becomes a readback request that completes on a later frame; `RendererOptions` loses `InstanceExtensions` and `CreateSurface` for a surface source with no Vulkan types |
| 1e4 | `feat/gpu-layer-images` | The layer makes images and views (`CreateImage`, `CreateView`, `WriteImage`): `RenderTarget`, `GpuTexture`, the cubes and arrays, and resize waits for the frames that use a target, not for the whole device |
| 1e5 | `feat/gpu-layer-buffers` | The layer makes buffers (`CreateBuffer`, `WriteBuffer`, mapped ring slots): `GpuBuffer`, `InstanceBuffer`, `UploadQueue` and the frame slots |

1e2 to 1e5 each get their task list when the part before them is done, as the plan's header says of the stages.

### Stage 1e1, Task 1: Mips by drawing

**Files:**
- Create: `src/Rendition/Shaders/mip_down.frag`, `src/Rendition/Passes/MipDraws.cs`
- Modify: `src/Rendition/Gpu/Vulkan/VulkanBindGroups.cs` (`AdoptedView`), `VulkanTargets.cs`, `Passes/TransparentTargets.cs`, `MirrorTargets.cs`, `Vulkan/EnvironmentCube.cs`, `Passes/ReflectionCaptureCube.cs`; delete `Passes/MipBlits.cs`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs` or a new `MipDrawsGpuTests.cs`

**Interfaces:**
- `AdoptedView` gains `uint Mip = 0, uint Layer = 0`: the one mip and layer a view drawn to covers. Render passes move only that subresource in and out.
- `MipDraws(VulkanGpu gpu, VulkanContext context, MipImage image, ImageView copyFrom = default)` with `readonly record struct MipImage(Image Image, GpuFormat Format, Extent2D Extent, uint Mips, uint Layers)`. It makes a 2D view for each mip and layer and adopts them.
  - `Record(CommandList commands)` draws each mip of each layer from the one above with `mip_down.frag`, one pass each, so every mip ends up resting ready to sample. Mip 0 of every layer must be resting ready to sample when it starts.
  - `Play(CommandBuffer cmd)` records the same into a list of its own and plays it, for the callers that still record by hand.
  - With `copyFrom`, `Record` first draws that view into mip 0 of layer 0, at the same size, with a nearest sampler. Glass makes its chain again when the picture is resized, so the source is fixed for a chain's life.
- `mip_down.frag` samples `source` at the pixel's centre with a linear sampler, which is the 2×2 box `CmdBlitImage` with a linear filter gives, even for odd sizes.

- [ ] **Step 1: Write the failing tests.**
  - `Each_mip_is_the_average_of_the_four_texels_above_it`: a 4×4, 3-mip, 2-layer image whose mip 0 holds known values per layer. Mip 1 and mip 2 read back as the hand-worked averages, per layer.
  - `A_view_drawn_to_moves_only_its_own_mip`: draw into mip 1 while a bind group samples mip 0 of the same image. 0 validation messages.
  - `Copying_into_mip_0_keeps_every_texel`: a 5×3 source copied in reads back identical.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write it,** then move the four users. Each keeps its hand barriers only where it hands mip 0 over to rest ready to sample. `EnvironmentCube` images gain `ColorAttachmentBit`. `MipBlits` and every `CmdBlitImage` outside baking go.
- [ ] **Step 4: Run the GPU suite and the shots,** adding Gallery (reflection captures), a scene with glass (Courtyard) and the planar mirror (Courtyard). Expected: as in 1d1 Task 2, within the noise of the blit. Prove the tests can fail: average two texels instead of four, or move the whole image in `VulkanTargets`.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: fill mips by drawing through the GPU layer`.

### Stage 1e2, Task 1: Timestamps through the layer

WebGPU writes timestamps only at the start or end of a pass (`timestampWrites`), resolves them into a buffer, and maps that buffer later. It has no pipeline statistics, so `GpuWorkCounter` stays a Vulkan-only tool that `GpuTimer` drives at the same marks.

**Files:**
- Modify: `src/Rendition/Gpu/Ids.cs`, `GpuDevice.cs`, `CommandList.cs` (`Command.WriteTimestamp`), `Gpu/Vulkan/VulkanGpu.cs`, `VulkanPlayer.cs`, `Vulkan/GpuTimer.cs` and its makers (`FrameStages`, `BakeSlicer`, `BackgroundBakes`, `AssetsAndBakes`)
- Create: `src/Rendition/Gpu/Vulkan/VulkanQuerySets.cs`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`, `tests/Super.Tests/Gpu/CommandListTests.cs`

**Interfaces:**
- `readonly record struct QuerySetId(int Value)`.
- `GpuDevice.CreateQuerySet(int count)` makes `count` timestamp queries, or returns none (`Value` 0) when the GPU can't time both graphics and compute. `Destroy(QuerySetId)`.
- `GpuDevice.ReadQuerySet(QuerySetId set, Span<ulong> nanoseconds)` reads the newest finished writes, in nanoseconds since some fixed point; false while any query has none. The caller waits for the frame that wrote them first.
- `CommandList.WriteTimestamp(QuerySetId set, int index)`, only between passes. The browser backend writes it as the next pass's `beginningOfPassWriteIndex`, or the last pass's end when none follows; the Vulkan player resets the one query and writes it.
- `GpuTimer(VulkanGpu gpu, int framesInFlight, string[]? passNames = null, GpuWorkCounter? counter = null)`: one query set per frame slot, marks played through the layer.

- [ ] **Step 1: Write the failing tests.**
  - `Timestamps_around_a_pass_read_back_in_order_in_nanoseconds`: write 0, run a compute pass, write 1, submit, wait; `ReadQuerySet` is true, the second is not below the first, and the gap is under a second.
  - `A_query_set_never_written_reads_false`.
  - `A_query_set_written_each_frame_reads_without_validation_errors`: three rounds of writes and reads.
  - `WriteTimestamp_inside_a_pass_throws` (CommandListTests), with its message.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write it,** then move `GpuTimer` onto it.
- [ ] **Step 4: Run the GPU suite, the stats panel (`--stats`) on Hamlet and a shot.** Expected: pass times show as before. Prove the tests can fail: skip the per-query reset, or read ticks without the period.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: time passes through the GPU layer`.

### Stage 1e3, Task 1: The surface, present and capture

A WebGPU canvas has no swapchain, no acquire semaphore and no present call: the page takes the canvas's current texture each frame and the browser shows it. Reading it back is `copyTextureToBuffer` and `mapAsync`, which finishes on a later turn of the browser's loop, so a capture can't wait in place.

**Files:**
- Create: `src/Rendition/RendererSurface.cs`, `src/Rendition/FrameCapture.cs`, `src/Rendition/Gpu/GpuSurface.cs`, `src/Rendition/Gpu/Vulkan/VulkanSurface.cs`, `src/Rendition/Vulkan/WindowSurfaces.cs`
- Modify: `RendererOptions.cs`, `Renderer.cs`, `Vulkan/VulkanContext.cs`, `Vulkan/VulkanStartup.cs`, `FrameTargets.cs`, `FramePresenter.cs`, `FrameDrawer.cs`, `FrameRecorder.cs`, `FrameSlot.cs`, `FrameSlots.cs`, `FinishStage.cs`, `Passes/FinishPass.cs`, `Rendition.csproj` (Silk.NET.GLFW), Super's `GameWindow.cs` and `OsWindow.cs`, `Rendition.Sample/Program.cs`, the GPU tests' `TestSurface.cs` and `GpuFixture.cs`, `tests/Super.Tests/GrassTests.cs`
- Test: `tests/Rendition.Gpu.Tests/FrameCaptureGpuTests.cs`

**Interfaces:**
- `public sealed class RendererSurface` names what the renderer draws into without a Vulkan type: `RendererSurface.Window(nint glfwWindow)` and `RendererSurface.Headless` (draws to nothing a window shows, for tests and machines without a display). The browser adds a canvas later. `RendererOptions.Surface` replaces `InstanceExtensions` and `CreateSurface`. `WindowSurfaces` makes the Vulkan surface for one.
- `GpuSurface`: `GpuFormat Format`, `int Width`, `int Height`, `Configure(int width, int height, bool vsync)`, `bool Acquire(int frame, out ViewId image)` (false when the surface is out of date), `bool Present()` (false when it must be configured again), `FrameCapture RequestCapture()` and `Collect(int frame)`, which completes the captures that frame slot recorded once its fence has been waited on.
- `VulkanSurface : GpuSurface` keeps the swapchain, the acquire semaphores per frame slot, the adopted image views, and the Vulkan-only `Begin(CommandBuffer)` and `End(CommandBuffer)`, which move the image in and out and copy it for a capture, plus the semaphores the frame's submit waits on and signals.
- `public sealed class FrameCapture`: `IsReady`, `Width`, `Height`, `Pixels` (RGBA, opaque; throws until ready). `Renderer.RequestCapture()` captures the next frame drawn, and it is ready once a later frame has waited for it. `Renderer.Capture` stays, as a request it waits for.

- [ ] **Step 1: Write the failing tests.**
  - `A_requested_capture_is_ready_once_a_later_frame_has_waited_for_it`: not ready after its own frame or the next, ready after `FrameRing.Count` more, at the view's size.
  - `A_requested_capture_holds_what_a_waited_capture_does`: a still view's colour means agree within 2 of 255 per channel.
  - `Requesting_twice_before_a_frame_gives_one_capture`.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write it,** then move Super's window, the sample and the tests onto `RendererSurface`.
- [ ] **Step 4: Run the GPU suite and the shots.** Expected: shots as before with 0 validation messages, and resizing the sample's window still works. Prove the tests can fail: complete a capture at its own frame, or skip the BGRA swap.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `feat!: draw to a renderer surface instead of a Vulkan one`, as the options change.

### Stage 1e4: images through the layer, in four parts

A survey on 2026-11-28 found about 35 places that make images outside baking: 32 `RenderTarget`s (12 of them in baking), 10 `GpuTexture`s, the environment and probe cubes, the probe arrays and the `CellVolume` 3D images. Raw Vulkan still moves their layouts in about 20 files, and the bindless table writes its descriptors by hand. That is too much for one review, so 1e4 is four pull requests, each stacked on the one before:

| Part | Branch | What moves |
|---|---|---|
| 1e4a | `feat/gpu-layer-images` | `CreateTexture`, `CreateView` and `Destroy(TextureId)` in the layer. `RenderTarget` is made through them, so every pass draws to `target.Id`; only passes that move a G-buffer target's layout themselves still adopt it as held |
| 1e4b | `feat/gpu-layer-textures` | `WriteTexture` and a recorded upload in place of `TextureUploads`; `GpuTexture`, the bindless slots and the overlay atlas go through the layer |
| 1e4c | `feat/gpu-layer-volumes` | Cubes, cube arrays and 3D images: `EnvironmentCube`, `ProbeCubes`, `DeviceImages`, `CellVolume` |
| 1e4d | `feat/gpu-layer-retire` | The overlay atlas swaps without waiting: written in place, or the old one handed to `Retired`. Target remakes keep waiting until stage 3 (see 1e4d) |

Raw layout moves on layer-made images stay until the passes that make them move (1f and stage 3). Vulkan-only code (baking, tracing, FSR) reads a layer image's handles through `VulkanGpu`.

### Stage 1e4a, Task 1: Render targets the layer makes

**Files:**
- Create: `src/Rendition/Gpu/Vulkan/VulkanImages.cs`
- Modify: `Gpu/GpuDevice.cs`, `Gpu/Ids.cs` (`TextureId`), `Gpu/Descriptions.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `Vulkan/RenderTarget.cs`, every `new RenderTarget(` caller, `AdoptedTarget.cs` (it keeps only `ForHeld`), and `AdoptedTargets.cs`, which goes
- Test: `tests/Rendition.Gpu.Tests/GpuLayerTextureGpuTests.cs` (new), `GpuLayerGpuTests.cs`

**Interfaces:**
- `[Flags] internal enum TextureUsage { Sampled, RenderTarget, Storage, CopySource, CopyDestination }`, as WebGPU's usages.
- `internal readonly record struct TextureDescription(int Width, int Height, GpuFormat Format, TextureUsage Usage)` with init-only `Layers = 1`, `Mips = 1`, `Cube = false`. No `Samples`: nothing draws multisampled, and WebGPU allows only 1 or 4.
- `internal readonly record struct ViewDescription` with `BaseMip`, `Mips` (0 for all from `BaseMip`), `BaseLayer`, `Layers` (0 for all from `BaseLayer`), and `Array`, which makes a one-layer view a 2D array. The default view covers the whole texture.
- `GpuDevice.CreateTexture(in TextureDescription) → TextureId`, `CreateView(TextureId, in ViewDescription) → ViewId`, and `Destroy(TextureId)`, which destroys the texture's views too. Binding or drawing to a destroyed view throws.
- `VulkanGpu.Bridge.ImageOf(TextureId) → Image` and `VulkanGpu.Bridge.HandleOf(ViewId) → ImageView`, for code that isn't on the layer yet and for Vulkan-only code.
- `RenderTarget` takes the `VulkanGpu`. It keeps `Image`, `View`, `LayerViews`, `Format`, `Mips` and `Aspect` for raw users, and adds `ViewId Id` (the whole view) and `ViewId[] LayerIds`.
- A layer image rests as an adopted one does: `ShaderReadOnlyOptimal`, or `General` when its usage includes `Storage`. Its views carry the size of their first mip.

- [ ] **Step 1: Write the failing tests.**
  - `A_texture_the_layer_made_is_drawn_to_and_read_back`: a fullscreen draw into a made texture's view reads back as the colour drawn, with 0 validation messages.
  - `A_view_of_one_layer_draws_only_that_layer`: in a 2-layer texture, drawing to layer 1's view leaves layer 0 cleared.
  - `A_view_of_one_mip_is_that_mips_size`: a pass on mip 1 of a 16-texel texture covers 8 × 8.
  - `Binding_a_view_of_a_destroyed_texture_throws`, which checks the message.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write `VulkanImages` and the `GpuDevice` methods,** then make `RenderTarget` through them and move its callers from adopting to `target.Id`.
- [ ] **Step 4: Run the fast tests, the GPU suite, Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: make `CreateView` ignore `BaseLayer`, and give a mip view the texture's full size.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: make render targets through the GPU layer`.

### Stage 1e4b, Task 1: Textures filled through the layer

**Files:**
- Create: `src/Rendition/Gpu/Vulkan/VulkanWrites.cs`, `src/Rendition/Gpu/GpuFormats.cs`
- Modify: `Gpu/GpuDevice.cs`, `Gpu/Descriptions.cs`, `Gpu/Vulkan/VulkanImages.cs`, `VulkanGpu.cs`, `VulkanBridge.cs`, `Vulkan/GpuTexture.cs` (over a layer texture), `UploadQueue.cs` (buffers only), `ChunkPageUploader.cs`, `ChunkBakePool.cs`, `TextureAssets.cs`, `ResourceTable.cs`, `EnvironmentSky.cs`, `EnvironmentPrefilter.cs`, `OverlayPass.cs`, `FrameRecorder.cs`, `SceneStores.cs`; `TextureUploads.cs` and `TextureShape.cs` go
- Test: `tests/Rendition.Gpu.Tests/GpuLayerWriteGpuTests.cs` (new)

**Interfaces:**
- `internal readonly record struct TextureWrite(int Mip = 0, int Layer = 0, int FirstRow = 0, int Rows = 0)`, where `Rows` 0 means every row of the mip from `FirstRow`.
- `GpuDevice.WriteTexture(TextureId, in TextureWrite, ReadOnlySpan<byte>)`, as WebGPU's `queue.writeTexture`: the bytes are copied at once, and the copy lands before the next work submitted. The bytes must be exactly the rows' size, and a band of a block-compressed format starts on a block row and holds whole ones unless it reaches the bottom; otherwise it throws, saying why.
- `GpuFormats.Size(GpuFormat, int width, int rows)` and `GpuFormats.BlockRows(GpuFormat)`, the layer's own byte sizes.
- `ViewDescription.Cube`, a view of six layers as a cube.
- `VulkanGpu.Bridge.RecordWrites(CommandBuffer, List<IDisposable> retire)` records every waiting write and hands its staging to `retire`; `Bridge.FlushWrites()` runs them now and waits. The frame records them where `UploadQueue` recorded textures, and the bake page uploader records its band right after writing it, so a page still goes up a band a frame and is sampled only once its last band has landed.
- `GpuTexture(VulkanGpu, …)` holds a `TextureId` and a whole `ViewId`, and keeps `Image`, `View`, `Width`, `Height`, `MipCount`, `Layers` and `Format` for the bindless slots and the environment. The constructors that fill a texture at once flush; `TextureAssets` and the bake pages don't.

- [ ] **Step 1: Write the failing tests.**
  - `A_written_texture_reads_back_as_the_bytes_written`.
  - `A_band_write_leaves_the_rows_outside_it_as_they_were`: rows 1 to 2 of a 4-row texture are written over, rows 0 and 3 keep the first write.
  - `A_write_to_one_mip_of_one_layer_leaves_the_others_as_they_were`.
  - `A_texture_made_for_writes_is_ready_to_sample_once_the_writes_are_recorded`: no wait when it is made, 0 validation messages.
  - `Destroying_a_texture_before_its_write_lands_drops_the_write`: 0 validation messages.
  - `A_write_of_the_wrong_size_throws` and `A_band_that_splits_a_block_row_throws`, which check the messages.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write `VulkanWrites`,** then move `GpuTexture` and its makers onto the layer and delete `TextureUploads`.
- [ ] **Step 4: Run the fast tests, the targeted GPU tests, Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: drop `FirstRow` from the copy, and keep a destroyed texture's writes.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: fill textures through the GPU layer`.

### Stage 1e4c, Task 1: Cubes, cube arrays and volumes the layer makes

**Files:**
- Modify: `Gpu/Descriptions.cs`, `Gpu/Vulkan/VulkanImages.cs`, `VulkanWrites.cs`, `VulkanBridge.cs`; `Vulkan/EnvironmentCube.cs`, `ProbeCubes.cs`, `ProbeFaces.cs`, `ProbeVolumeAtlases.cs`, `CellVolume.cs` and their makers (`EnvironmentMap`, `EnvironmentPrefilter`, `ReflectionProbes`, `ProbeVolume`, `CloudStage`, `CloudNoise`, `CloudTargets`, `FogGrid`, `GradeLut`, `ColorLuts`); `DeviceImages.cs` goes
- Test: `tests/Rendition.Gpu.Tests/GpuLayerVolumeGpuTests.cs` (new), `MipmappedSamplerGpuTests.cs`

**Interfaces:**
- `TextureDescription.Volume`, a 3D texture whose `Layers` are its depth slices, as WebGPU's `dimension: "3d"`. Its one view covers every slice; picking slices, `Array` or `Cube` throws.
- A `Cube` view of 6n layers is a cube array, as WebGPU's `"cube-array"`.
- `TextureWrite.Layer` is a depth slice of a volume.
- `VulkanGpu.Bridge.CreateTexture(in TextureDescription, ImageLayout rests)`: a texture that rests where its own raw code moves it from and to, which the layer's rule wouldn't pick. It is placed there when it is made. The probe cubes rest sampled though compute writes them, and the stand-in probe atlases rest in `General` though nothing writes them. It goes once those passes are on the layer.
- The five image owners take the `VulkanGpu` and keep their raw `Image` and `ImageView` handles for their callers. Their raw layout moves and clears stay, as 1e4 says.

- [ ] **Step 1: Write the failing tests.**
  - `A_volume_reads_back_the_slices_written_into_it`: a 4 × 2 × 3 volume, each slice written apart, read back slice by slice through a copy, with 0 validation messages.
  - `A_cube_view_of_twelve_layers_samples_both_cubes`: a cube array view of two cubes of different colours, sampled by a compute shader at index 0 and 1.
  - `A_texture_made_to_rest_sampled_is_placed_there`: a `Storage` texture the bridge makes to rest in `ShaderReadOnlyOptimal`, then moved from there to `General` and back by raw code, with 0 validation messages.
  - `A_view_that_picks_slices_of_a_volume_throws` and `A_cube_view_of_seven_layers_throws`, which check the messages.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Add volumes, cube arrays and the bridge's `CreateTexture`,** then move the five owners onto the layer and delete `DeviceImages`.
- [ ] **Step 4: Run the fast tests, the targeted GPU tests (environment, reflection probes, light probes, fog, clouds, grade), Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: write every slice to slice 0, and make a 12-layer cube view a single cube.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: make cubes and volumes through the GPU layer`.

### Stage 1e4d, Task 1: The overlay atlas swaps without waiting

A survey on 2026-11-28 found that the target remakes (`FrameTargets`, fog, clouds, planar reflections) and the environment and probe cubes can't simply retire the old image: their new views go into raw descriptor sets that are rewritten in place (`TargetDescriptors.Write` into `FrameSlots`, `LightingStage`, the transparent, particle, fog inject and exposure sets, the lens flare and the lit capture), and the frames still in flight read those sets. They keep `WaitIdle` until their sets are layer bind groups in stage 3, and `ImageGroup.Make` will then have to retire its old group, not destroy it. A remake comes with a resize or a setting change, which is rare. The overlay atlas is the one swap a game makes while it plays, each time its text meets a new character, so 1e4d is that.

**Files:**
- Modify: `Passes/OverlayPass.cs`, `FinishStage.cs`, `TextureAssets.cs`, `RendererAssets.cs`, `docs/design.md`
- Test: `tests/Rendition.Gpu.Tests/OverlayAtlasGpuTests.cs` (new)

**Interfaces:**
- `OverlayPass.SetAtlas(TextureData data, RetiredSlot retired)` and `FinishStage.SetOverlayAtlas(TextureData, RetiredSlot)`. An atlas of the same size, format and mips is written over the old one; any other is made new, and the old texture and its `ImageGroup` go into `retired.FreedOthers`. `TextureAssets` passes `stores.Retired.AfterLastSubmitted`.

- [ ] **Step 1: Write the failing tests.** Views are the window's own size, so no frame configures the surface again.
  - `An_atlas_the_same_size_is_written_in_place_without_waiting_for_the_gpu`: a solid atlas, then a clear one of the same size; no new `WaitIdle`, the box shows the sky, 0 validation messages.
  - `An_atlas_of_a_new_size_replaces_the_old_one_without_waiting_for_the_gpu`: 8 × 8, then 16 × 16, then 4 × 4 one frame later, then 4 frames; no new `WaitIdle`, the box is white, 0 validation messages.
- [ ] **Step 2: Run them.** Expected: both fail on the `WaitIdle` count.
- [ ] **Step 3: Write in place or retire** in `SetAtlas`, and update the docs that said it waits.
- [ ] **Step 4: Run the fast tests, the targeted GPU tests, Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: free the old atlas at once, and skip the in-place write.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `perf: swap the overlay atlas without waiting for the GPU`.

### Stage 1e5: buffers through the layer, in four parts

A survey on 2026-11-28 found about 40 places that make buffers outside baking and tracing. They come in four kinds, which WebGPU treats differently, so 1e5 is four pull requests, each stacked on the one before:

| Part | Branch | What moves |
|---|---|---|
| 1e5a | `feat/gpu-layer-buffers` | `CreateBuffer`, `WriteBuffer` and `Destroy(BufferId)` in the layer, as WebGPU's `createBuffer` and `queue.writeBuffer`. Meshes are made through them, and `UploadQueue` goes |
| 1e5b | `feat/gpu-layer-static-buffers` | Buffers the GPU fills or the CPU writes now and then: the environment's uniforms, grass's blades and arguments, the bindless table's material buffer, exposure state. Fog volumes and grass's uniforms and squares are written every frame, so they move in 1e5c; sky light is read back, so it moves in 1e5d |
| 1e5c | `feat/gpu-layer-frame-buffers` | Buffers the CPU writes every frame: `FrameBuffers`, `FrameSlots`, `InstanceBuffer`, particles, fog volumes, grass uniforms and squares. They become mapped ring slots, mapped on Vulkan and written through `writeBuffer` on the web |
| 1e5d | `feat/gpu-layer-readbacks` | Buffers read back: exposure, lens flare visibility, the probe test hooks. Each becomes a read request that completes on a later frame, as capture did in 1e3 |

Baking and tracing buffers stay Vulkan-only, and read a layer buffer's handle and address through `VulkanGpu.Bridge`.

### Stage 1e5a, Task 1: Buffers the layer makes and writes

**Files:**
- Create: `src/Rendition/Gpu/Vulkan/VulkanBuffers.cs`
- Modify: `Gpu/GpuDevice.cs`, `Gpu/Descriptions.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `VulkanBridge.cs`, `Mesh.cs`, `MeshAssets.cs`, `SceneStores.cs`, `FrameRecorder.cs`, `Renderer.cs`, `RendererBaking.cs`, `Vulkan/BottomLevels.cs`, `Vulkan/RayTracing.cs`, `Vulkan/GpuBuffer.cs`; `Vulkan/UploadQueue.cs` goes
- Test: `tests/Rendition.Gpu.Tests/GpuLayerBufferGpuTests.cs` (new)

**Interfaces:**
- `[Flags] internal enum BufferUsage { Vertex, Index, Uniform, Storage, Indirect, CopySource, CopyDestination }`, as WebGPU's usages.
- `internal readonly record struct BufferDescription(long Size, BufferUsage Usage)`.
- `GpuDevice.CreateBuffer(in BufferDescription) → BufferId`, which rests in GPU memory; `WriteBuffer(BufferId, long offset, ReadOnlySpan<byte>)`, as `queue.writeBuffer`: the bytes are taken at once and land before the next work submitted. The buffer must be made with `CopyDestination`, and offset and length are multiples of 4 that fit, as WebGPU asks; otherwise it throws, saying why. `Destroy(BufferId)` frees it at once and drops a write still waiting.
- `VulkanGpu.Bridge.CreateBuffer(in BufferDescription, BufferUsageFlags extra)`, for a mesh that acceleration structures are built from; `Bridge.BufferOf(BufferId) → GpuBuffer`, for baking and tracing; `Bridge.Writing(BufferId)`, whether a write into it waits. `Bridge.RecordWrites` and `FlushWrites` record and run buffer writes too, buffers first.

- [ ] **Step 1: Write the failing tests.**
  - `A_written_buffer_reads_back_as_the_bytes_written`, with 0 validation messages.
  - `A_write_at_an_offset_leaves_the_bytes_around_it_as_they_were`.
  - `Destroying_a_buffer_before_its_write_lands_drops_the_write`: nothing retired, 0 validation messages.
  - `A_write_past_the_end_throws`, `A_write_not_in_whole_words_throws` and `A_write_into_a_buffer_not_made_for_copies_throws`, which check the messages.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write `VulkanBuffers`,** then make meshes through the layer and delete `UploadQueue`.
- [ ] **Step 4: Run the fast tests, the targeted GPU tests (meshes, tracing, baking), Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: drop the offset from the copy, and keep a destroyed buffer's writes.
- [ ] **Step 5: Commit and open the pull request** as 1d1 Task 3 describes. The commit is `refactor: make buffers through the GPU layer`.

### Stage 1e5b, Task 1: Buffers written now and then

**Files:**
- Modify: `FrameSlot.cs`, `FrameSlots.cs`, `FrameRecorder.cs`, `FramePresenter.cs`, `Baking/ChunkPageUploader.cs`, `Baking/ChunkBakePool.cs`, `EnvironmentSky.cs`, `GrassTargets.cs`, `Vulkan/EnvironmentUniforms.cs`, `Vulkan/EnvironmentMap.cs`, `Vulkan/EnvironmentPrefilter.cs`, `Vulkan/ExposureMeter.cs`, `Vulkan/MaterialTable.cs`, `Vulkan/ResourceTable.cs`
- Test: `tests/Rendition.Gpu.Tests/MaterialUpdateGpuTests.cs` (new), `EnvironmentBake.cs`, `EnvironmentPrefilterGpuTests.cs`

**Interfaces:**
- Each `FrameSlot` gets a `Writes` command buffer, submitted ahead of the frame's own in the same submit. The writes waiting when the frame begins, and those made while it records, go into it, so a write made mid-frame lands before the frame, as `queue.writeBuffer` does.
- `VulkanGpu.SubmitLikeAFrame(context, record)` (in `Gpu/Vulkan/FrameLikeSubmit.cs`) runs work outside a frame as a frame runs: the writes made while recording land first. The sky redraws outside a frame through it.
- `MaterialTable((VulkanGpu Gpu, BufferId Buffer) target, in MaterialDefaults)` writes each material through `WriteBuffer`.

- [ ] **Step 1: Write the failing test** `A_material_updated_between_frames_draws_with_its_new_colour_in_the_next_frame`, with 0 validation messages.
- [ ] **Step 2: Move the buffers,** then run the sky, environment, material, grass and exposure GPU tests. Prove they can fail: submit `Writes` after the frame, skip the material write, and zero the grass's start vertices.
- [ ] **Step 3: Run the fast tests, the full GPU suite, Roe and the shots.** Expected: shots as before with 0 validation messages.
- [ ] **Step 4: Commit and open the pull request.** The commit is `refactor: write static buffers through the GPU layer`.

### Stage 1e5c, Task 1: Buffers the CPU writes every frame

**Files:**
- Create: `Gpu/CpuBuffer.cs`, `Gpu/Vulkan/VulkanMapped.cs`, `Gpu/Vulkan/VulkanPipelines.cs`
- Modify: `Gpu/Descriptions.cs`, `Gpu/GpuDevice.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `Gpu/Vulkan/VulkanBuffers.cs`, `Gpu/Vulkan/FrameBuffers.cs`, `FrameSlot.cs`, `FrameSlots.cs`, `SceneStores.cs`, `FrameCameras.cs`, `FrameUniformWriter.cs`, `LocalLightShadows.cs`, `ChunkRelight.cs`, `GrassTargets.cs`, `GrassStage.cs`, `Vulkan/InstanceBuffer.cs`, `Vulkan/FogVolumeBuffers.cs`, `Vulkan/VolumetricFogVolume.cs`, and the instanced passes and `ParticlePass`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerBufferGpuTests.cs`

**Interfaces:**
- `BufferUsage.CpuWrites` makes a buffer the CPU writes in place. `GpuDevice.Mapped(BufferId)` returns its bytes as a `Span<byte>`, and `MarkWritten(id, offset, length)` names the bytes written, in whole words that fit. Marked bytes go at the next submit as they stand then; on the web, through `queue.writeBuffer`.
- With validation on, Vulkan writes a copy and sends only the marked bytes, as the web does.
- `CpuBuffer.Create(gpu, size, usage)` with `Write`, `Items`, `Mark` and `Dispose`. `FrameBuffers(gpu, frames, bytes, usage)` with `Write(frame, items)` and `Grow`.

- [ ] **Step 1: Write the failing tests** for mapped writes: marked bytes read back, unmarked bytes don't reach the GPU under validation, a destroyed buffer drops its marks, marks past the end or not in whole words throw, and per-word marks across two buffers in turn keep their gaps.
- [ ] **Step 2: Move the writers** to `CpuBuffer` and `FrameBuffers`, then run the GPU subset. Prove the coalescing can fail by dropping its buffer check and by letting it bridge a gap.
- [ ] **Step 3: Run the fast tests, the full GPU suite, Roe and the shots.** Expected: shots as before with 0 validation messages.
- [ ] **Step 4: Commit and open the pull request.** The commit is `refactor: write frame buffers through the GPU layer`.

### Stage 1e5d, Task 1: Buffers read back

A survey on 2026-11-29 found three CPU reads outside baking and tracing. Exposure and lens flare visibility never reach the CPU, and `ProbeTestHooks` stays on Vulkan with the traced passes, as the section on what stays says. That leaves the environment's flat colours, the frame path's only read, and the sky light's test read. The lens flare's buffer, which only the GPU uses, moves to the layer as well.

**Files:**
- Create: `Gpu/Vulkan/VulkanReads.cs`
- Modify: `Gpu/Descriptions.cs`, `Gpu/GpuDevice.cs`, `Gpu/CommandList.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `Gpu/Vulkan/VulkanBuffers.cs`, `Gpu/Vulkan/VulkanBridge.cs`, `Gpu/Vulkan/VulkanPlayer.cs`, `Gpu/Vulkan/FrameLikeSubmit.cs`, `FramePresenter.cs`, `Vulkan/CubeCentres.cs`, `Vulkan/EnvironmentFlat.cs`, `Vulkan/EnvironmentMap.cs`, `Vulkan/EnvironmentCube.cs`, `Passes/SkySh.cs`, `Passes/LensFlareVisibility.cs`, `GrassStage.cs`
- Test: `tests/Rendition.Gpu.Tests/GpuLayerReadGpuTests.cs`

**Interfaces:**
- `BufferUsage.CpuReads` makes a buffer the CPU reads, only with `CopyDestination`, as WebGPU's `MAP_READ` is only with `COPY_DST`.
- `GpuDevice.ReadBuffer(BufferId, Span<byte>)` asks for the buffer's bytes as they are once the frame being recorded has run, and returns false. Later calls return false until they are there, then true with the bytes, which ends the read. On the web, `mapAsync` goes after that frame's submit.
- Copying into a buffer whose read was asked for in an earlier frame throws until the read ends, as WebGPU can't copy into a buffer being mapped.
- `CommandList.CopyBuffer` becomes `CopyToBuffer`, with an overload that copies a `TextureCopy` (texture, mip, x, y, width, height, first layer, layers) into a buffer with `bytesPerRow`. More than one row or layer needs `bytesPerRow` to be a multiple of 256, as WebGPU's `copyTextureToBuffer` does.
- On Vulkan, a frame's submit tags the reads asked for with its slot and fence. A read ends once that fence is signalled, asked without waiting, as a WebGPU map ends once the GPU is done, or when the wait for its slot's fence comes round. `VulkanBridge.FinishReads()` ends them all once the queue is idle, for work outside frames; `SubmitLikeAFrame` calls it.

- [ ] **Step 1: Write the failing tests**: a copied buffer reads back once its frame is done, a read isn't there before its frame has run, copying into a buffer being read throws, a texture copy reads back its texels, and a texture copy whose `bytesPerRow` isn't a multiple of 256 throws. Check the messages.
- [ ] **Step 2: Move the readers**: the environment's flat colours copy with the layer and read through `ReadBuffer`, skipping a copy while a read is out and making it up on a later frame. The sky light's test read copies into a read buffer. The lens flare's buffer is made by the layer. Then run the GPU subset, and prove the tests can fail by ending reads at submit and by dropping the copy check.
- [ ] **Step 3: Run the fast tests, the full GPU suite, Roe and the shots.** Expected: shots as before with 0 validation messages.
- [ ] **Step 4: Commit and open the pull request.** The commit is `refactor: read buffers back through the GPU layer`.

### Stage 1f, Task 1: Cube captures with multiview optional

The light and reflection probes' captures are the last passes that begin their rendering by hand, and the only ones that need multiview, which WebGPU lacks. 1d said to decide between a pass a face and a layer pass with view masks; this does both: one pass a cube where the device has multiview, six passes a cube where it doesn't.

**Files:**
- Create: `Shaders/probe_capture.glsl`, `Shaders/probe_capture_face.vert`
- Modify: `Gpu/GpuDevice.cs`, `Gpu/CommandList.cs`, `Gpu/CommandWords.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `Gpu/Vulkan/VulkanPlayer.cs`, `Gpu/Vulkan/VulkanTargets.cs`, `Gpu/Vulkan/VulkanBindGroups.cs`, `Gpu/Vulkan/VulkanImages.cs`, `RendererOptions.cs`, `Vulkan/VulkanContext.cs`, `Vulkan/VulkanDevice.cs`, `Vulkan/ProbeFaces.cs`, `Vulkan/ProbeVolume.cs`, `Passes/CubeCapture.cs`, `Passes/ProbeCapturePass.cs`, `Passes/ReflectionCapturePass.cs`, `Passes/ReflectionCaptureCube.cs`, `FrameReflectionCapture.cs`, `Baking/BakeProbePass.cs`, `Shaders/probe_capture.vert`
- Test: `tests/Super.Tests/Gpu/CommandListTests.cs`, `tests/Rendition.Gpu.Tests/LiveProbeTests.cs`, `tests/Rendition.Gpu.Tests/ReflectionProbeGpuTests.cs`

**Interfaces:**
- `GpuDevice.Multiview` says whether a pass can draw a view of several layers at once. `RendererOptions.DisableMultiview` turns it off on Vulkan.
- A pass's view mask comes from its targets' layer counts, which must match; without multiview a view of several layers throws `NotSupportedException`.
- `CommandList.SetConstants(int offset, ReadOnlySpan<byte>)` sets constants from a byte offset that is a whole number of words; the words are `[offset, byteCount, data...]`.
- `CubeCapture.Record(target, CubeViews, CubeShot, scene, kept)` draws one cube, a pass for each view in `CubeViews`.

- [x] **Step 1: Write the failing tests**: `SetConstants` at an offset records it, and an offset that isn't whole words throws; with multiview forced off, a red wall tints a light probe as much as in one pass, and a mirror shows the same reflection probe picture.
- [x] **Step 2: Move the captures** onto the layer through `CubeCapture`, with `probe_capture_face.vert` taking the face from the probe constant's w. Prove the tests can fail by drawing face 0 every time and by dropping the offset.
- [x] **Step 3: Run the fast tests, the full GPU suite, Roe and the shots.** Expected: shots as before with 0 validation messages.
- [x] **Step 4: Commit and open the pull request.** The commit is `refactor: capture probe and reflection cubes through the GPU layer`.

## Stage 1g: the fence around Vulkan-only code

A survey on 2026-11-29 took `using Silk.NET.Vulkan` out of every file outside `Gpu/Vulkan`, `Vulkan` and `Baking` and built. 79 files broke, on about 1,000 lines. What they still use, most first: raw descriptor sets and their layouts (frame, lighting, materials and pass sets), `CommandBuffer` passed from stage to stage, `ImageView` sources for those sets, Vulkan `Format`, raw samplers, and the scene pipelines `PipelineFactory` builds. `src/Rendition/Vulkan` holds browser passes too (exposure, grade, clouds, fog, sky, environment, probe volumes), so it can't all be on the allow-list.

So 1g lands the import test first, with two lists: `VulkanOnly`, the files that stay Vulkan for good (the layer's Vulkan backend, the context and device, swapchain and validation, ray tracing and acceleration structures, baking, FSR, the bindless table, `ProbeTestHooks`), and `NotYetMoved`, every other file that still imports Vulkan. The test fails when a file outside both imports Vulkan, and when a file on `NotYetMoved` no longer does, so the list only shrinks and stays true. Each part after that moves a group of files and shortens the list; 1g is done when `NotYetMoved` is empty.

| Part | Branch | What moves |
|---|---|---|
| 1g1 | `feat/gpu-layer-fence` | The import test. Shared bind group layouts in the layer, as WebGPU's `createBindGroupLayout`, lent to pipelines by group; a comparing sampler. `DescriptorKit`'s samplers and layouts, the frame set and the lighting set become layer objects |
| 1g2 | `feat/gpu-layer-pass-sets` | Every pass's own raw set becomes a bind group: exposure, grade, fog, clouds, particles, glass's environment, the probe capture's atlas, the lit captures, the lens flare, depth of field, the image sets, grass. Their `ImageView` sources become `ViewId`s |
| 1g3 | `feat/gpu-layer-scene-pipelines` | The scene pipelines are made by the layer: shaders from bytes for surface shaders, overrides for the variants. `PipelineFactory` stays for baking and tracing only |
| 1g4 | `feat/gpu-layer-frame` | The frame is recorded on command lists, not a `CommandBuffer`: the frame slots' pools, fences and submit move into the layer, and Vulkan-only work records at its place in the list through the bridge. The window's format is a `GpuFormat`, and the last hand-made layout moves go |
| 1g5 | `feat/gpu-layer-leftovers` | Whatever `NotYetMoved` still names, until it is empty |

### Stage 1g1, Task 1: The import test and shared group layouts

**Files:**
- Create: `tests/Super.Tests/Gpu/VulkanFenceTests.cs`, `src/Rendition/Gpu/GroupLayout.cs`
- Modify: `Gpu/Ids.cs`, `Gpu/Descriptions.cs`, `Gpu/GpuDevice.cs`, `Gpu/Vulkan/VulkanGpu.cs`, `Gpu/Vulkan/VulkanBindGroups.cs`, `Gpu/Vulkan/VulkanPipelines.cs`, `Gpu/Vulkan/VulkanBridge.cs`, `DescriptorKit.cs`, `FrameSlot.cs`, `FrameSlots.cs`, `TargetDescriptors.cs`, `LightingStage.cs`, and the passes that adopt the frame or lighting set
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- `GroupLayoutId`, an id like the others. `GroupEntry(string Name, int Binding, ResourceKind Kind, ShaderStages Visibility, int Count = 1)` and `[Flags] ShaderStages { Vertex, Fragment, Compute }`, as WebGPU's visibility.
- `GpuDevice.CreateGroupLayout(ReadOnlySpan<GroupEntry>) → GroupLayoutId`, `CreateBindGroup(GroupLayoutId, ReadOnlySpan<Bind>) → BindGroupId`, binding by the entries' names, and `Destroy(GroupLayoutId)`.
- `RenderPipelineDescription.Groups` and `ComputePipelineDescription.Groups`, a `ReadOnlySpan<GroupLayoutId>` by group number; a default id leaves that group to be laid out from the shaders. Making the pipeline throws when a shader's binding in a lent group isn't in its layout, or is there with another kind, naming the shader, the binding and the group. The `borrowed` set layout overloads go.
- `SamplerDescription.Compare`: compares depth, reversed-Z, for shadow maps.
- `VulkanGpu.Bridge.Adopt(DescriptorSetLayout) → GroupLayoutId` and `Bridge.SetLayoutOf(GroupLayoutId)`, for the bindless table and the pipelines `PipelineFactory` still builds.

- [ ] **Step 1: Write the failing tests.** `VulkanFenceTests`: `Only_the_listed_files_import_Vulkan` and `Every_file_not_yet_moved_still_imports_Vulkan`, which name the files. In `GpuLayerGpuTests`: `A_group_made_from_a_shared_layout_binds_in_two_pipelines`, `A_pipeline_whose_shader_needs_a_binding_the_lent_layout_lacks_throws` and `A_comparing_sampler_reads_a_shadow_map_as_lit_or_not`, with 0 validation messages, checking the messages.
- [ ] **Step 2: Run them.** Expected: they fail to compile.
- [ ] **Step 3: Write the shared layouts,** then move `DescriptorKit`, the frame set, the lighting set and their users, and take each file that no longer needs Vulkan off `NotYetMoved`.
- [ ] **Step 4: Run the fast tests, the targeted GPU tests, Roe and the shots.** Expected: shots as before with 0 validation messages. Prove the tests can fail: import Vulkan in a file not listed, leave a moved file on the list, skip the lent layout check, and turn compare off.
- [ ] **Step 5: Commit and open the pull request.** The commit is `refactor: share bind group layouts and fence in Vulkan`.

---

## Stage 0 findings

Measured on 2026-11-27 in Chrome on an NVIDIA RTX 40-series (Lovelace) desktop, with the throwaway code in `spikes/web-cube`, `spikes/web-headless` and `spikes/web-jolt`.

### 0.1 Winding

Chrome treats a triangle that turns counter-clockwise on screen as front-facing with `frontFace: "ccw"` (`spikes/web-cube/wwwroot/winding.html`). naga negates `position.y` at the end of every vertex shader, which undoes the flipped y of Vulkan's clip space, and Vulkan's own winding rule already counts on-screen counter-clockwise as front. So the web backend sets the same front face Rendition sets on Vulkan and keeps naga's y flip. Stage 4 confirms it with a culled mesh in a shot.

### 0.2 Texture arrays by index, and push constants

Binding arrays (bindless) are only behind Chrome's "Unsafe WebGPU Support" flag ([toji.dev, October 2026](https://toji.dev/2026/10/06/webgpu-bindless.html)) and absent from Firefox and Safari. The browser uses a bind group per material, as the design assumed.

Immediates, WebGPU's push constants, shipped in Chrome 149–150 (`immediate_address_space`, `maxImmediateSize` 64, `setImmediates`; [Chrome blog](https://developer.chrome.com/blog/new-in-webgpu-149-150)). Firefox and Safari don't have them yet. 54 shaders use push constants and 11 of those pass 64 bytes (the grass shaders use 96), so the web sends all constants through the uniform ring. Immediates become an optimisation for later, for blocks of 64 bytes or less.

### 0.3 Converting the shaders

There are 82 compiled shaders, not 84. Compiling the web variant with `--target-env=vulkan1.1` fixes every `discard` shader: `discard` stays a kill and is not compiled as demote. With that and the source fixes below, naga converts 70 of 82. The 12 that don't convert:

- Five ray-query shaders, which aren't built for the web.
- `decal.vert` and `decal.frag` pass a `mat4` between stages. WGSL can't, so it is passed as four `vec4` columns.
- `probe_capture.vert` uses multiview.
- `lighting.frag`, `mirror.frag` and `reflection_capture.frag` index `textures[]`, the global material set. They need the per-material path.
- `probe_fold.comp` fails only with `-O`, from a naga structuring bug. Built without `-O`, it converts.

The source fixes, each harmless on Vulkan, so they go into the shared GLSL:

- `writeonly` storage buffers declared as plain `buffer`.
- `isnan` and `isinf` replaced by helpers that test bits (`web_float.glsl` in the spike).
- `findLSB(bits)` on a `uint` made `findLSB(int(bits))` in `reflection_probes.glsl`, because the uint result added to an int fails in naga.
- The integer `%` in `cloud_noise.comp` written out as `r = a - b * (a / b)` plus a wrap for negatives. naga lowers signed modulo through a float `floor`, which is a type error.

Then Chrome compiles the WGSL. 53 of 71 compiled as naga wrote them. The rest fail for four reasons:

- Seven sample a texture in control flow WGSL can't prove uniform (`ao`, `dof_blur`, `grid_overlay`, `probe_debug`, `reflections`, `sss_blur`, `taa`). Putting `diagnostic(off, derivative_uniformity);` at the top of each file fixes all seven. Vulkan has always allowed this, so the build adds the line to every fragment shader.
- Seven are the shaders that use the material set, which naga writes as `enable wgpu_binding_array`, and no browser has that. They are `finish`, `gbuffer`, `grass_ground`, `overlay`, `probe_capture.frag`, `shadow` and `transparent`. The per-material path fixes them.
- `paint_filter.comp` and `probe_blend.comp` call `workgroupBarrier` in flow WGSL calls non-uniform, with or without `-O`. naga copies built-ins such as `gl_WorkGroupID` into `var<private>` globals, and WGSL's analysis treats a private variable as non-uniform. Stage 2 picks one fix: rewrite those reads in the WGSL to use the entry point's parameters, restructure the two shaders so the barrier sits outside the branch, or try Tint. Tint isn't installed and was not tried.
- `lens_flare_visibility` declares an array in `var<immediate>`, which is not allowed. This goes away when constants move to the uniform ring.

naga stays the converter. With the fixes above, everything outside ray tracing, multiview and the material set compiles in Chrome.

### 0.4 Limits and formats

`spikes/web-cube/limits.js` counts what each split shader binds. 14 of 82 go over a WebGPU default limit:

- `lighting.frag` binds 24 textures and 24 samplers once its combined samplers are split. That passes 16 samplers, and 16 textures by default, so it needs separate textures and a few shared samplers in GLSL.
- `bake_filter` and `bake_trace` go over on storage images, but they are desktop-only.
- The other 11 go over only on push-constant bytes, which the uniform ring removes.

16 shaders use unsized texture arrays, which are the material set again.

This adapter offers more than the defaults: 48 sampled textures, 16 samplers, 16 storage buffers and 8 storage textures a stage, 4 bind groups, 12 uniform buffers, 8 colour targets, 128 colour-target bytes a sample, 2048 array layers, 64 immediate bytes and 28 values between stages. It offers these features: `float32-filterable`, `float32-blendable`, `rg11b10ufloat-renderable`, `texture-compression-bc`, `texture-formats-tier1`, `texture-formats-tier2`, `timestamp-query`, `shader-f16`, `subgroups`, `dual-source-blending` and `clip-distances`.

The render targets are mostly `rgba16float`, `rgba32float`, `rgba8unorm`, `rg16float`, `rg32float`, `r8unorm`, `r32uint`, `rgba8uint`, `depth32float` and `rg11b10ufloat`. Their sampled textures add BC4 to BC7. The web device requires `float32-filterable`, `rg11b10ufloat-renderable` and `texture-compression-bc`. It also requires `texture-formats-tier1`, for `r8unorm` and `rg16float` as storage, and `texture-formats-tier2`, for read-write `rgba16float` and `rgba32float`. When one is missing, the page says which. Three-channel 32-bit formats exist only as vertex formats.

### 0.5 Super without a renderer

`spikes/web-headless` runs a `HeadlessGame` with 10,000 entities moved by a query, in the browser.

| | Interpreter (Debug) | Ahead of time (Release) |
|---|---|---|
| Game created | 307 ms | 168 ms |
| One tick, 10,000 entities | 23.1 ms | 0.365 ms |

Both give the same checksum. The ahead-of-time publish takes about 4 minutes. `_framework` is 22.4 MB raw and 5.16 MB with brotli. `dotnet.native.wasm` is 14.2 MB of it, `Super.wasm` 2.56 MB and `System.Private.CoreLib` 1.59 MB.

Super compiles for `browser-wasm` as it is. No package was rejected. The trimmer warns three times:

- IL2091 at `HostServices.cs:70`: `TGame` needs `[DynamicallyAccessedMembers(PublicConstructors)]`. Without it the trimmer removes the game's constructor, and dependency injection fails with `NoConstructorMatch` at startup. The spike works around it with `TrimmerRootAssembly`; stage 3 adds the attribute.
- IL2026 at `DevSettings.cs:36` and `ContentReader.cs:31`: JSON by reflection. Stage 3 moves both to source-generated `JsonSerializerContext`s, or roots the types they read.

The headless game never touched `Task.Run`, threads or the window, so those are untested until stage 3. Loading content from the in-memory file system (step 5) and a desktop tick time for comparison were not done; stage 3 measures both.

### 0.6 Jolt

It works. `spikes/web-jolt/app` drops a 1 m box from 3 m onto a static ground box through Super.Physics, the way the physics tests do, and after 120 ticks it rests at 0.480 in Chrome and at 0.480 on desktop. A tick takes 0.160 ms in the browser and 0.146 ms on desktop. Jolt's job system ran on the one thread without changes. Jolt adds about 0.5 MB to the brotli download (5.64 MB against 5.16 MB), and `dotnet.native.wasm` grows from 14.7 MB to 15.9 MB.

JoltPhysicsSharp 2.26.0 depends on `JoltPhysics.Native` 1.3.0, which ships no `browser-wasm` build, so `joltc` is built from source. `amerkoleci/joltc` has no tags, and its head removed `JPH_Init` on 2026-11-27 (6ffc8da), so the head no longer matches 2.26.0. The spike builds b6057a0 (2026-11-19, the day before 2.26.0 came out), which fetches JoltPhysics v5.7.0. `spikes/web-jolt/build-joltc.ps1` builds it with the Emscripten that the .NET workload ships (3.1.56), the CMake and Ninja from Visual Studio, and wasm SIMD. The results are `libjoltc.a` (0.9 MB) and `libJolt.a` (7.3 MB).

Linking needs three things, all in `spikes/web-jolt/app/WebJolt.csproj`:

- `WasmBuildNative` and a `NativeFileReference` to both libraries.
- `libjoltc.a` copied as `joltc.a`. The generated P/Invoke table takes its module name from the file name, and JoltPhysicsSharp imports `joltc`. With the `lib` prefix every call fails with `EntryPointNotFoundException`.
- A target after `_GenerateManagedToNative` that removes one line from the generated `pinvoke-table.h`. JoltPhysicsSharp declares `JPH_ContactListener_SetProcs` twice, once returning `void` and once returning a pointer, and the two C prototypes don't compile. This is a bug in the bindings and worth reporting upstream; until then stage 6 keeps the target.

Stage 6 pins the joltc revision to the one that matches the JoltPhysicsSharp version in `Super.Physics.csproj`, and builds it in CI instead of committing the libraries.
