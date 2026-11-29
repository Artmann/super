# WebGPU Backend Implementation Plan (stage 4)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A game published for the browser draws in Chrome through WebGPU: Shapes first, then Hamlet, then Courtyard with its baked light, compared with desktop shots.

**Architecture:** Stage 1 put every pass's GPU work on the layer, but the renderer is still put together from the Vulkan device: the stages and passes take `(VulkanContext, VulkanGpu)`, the frame begins and ends through `VulkanGpu.Bridge.Frames`, one-off work submits through `VulkanContext`, and every scene pass binds the bindless material table that only Vulkan has. Stage 4a makes the renderer take a `GpuDevice` and reach Vulkan only where the work is Vulkan's (tracing, baking, FSR, the bindless table), through one optional part that is null in the browser. Stage 4b adds `WebGpu : GpuDevice` and `gpu.js`, which play the same command list into WebGPU, and draws Shapes. Stage 4c gives each material a bind group of its own and draws Hamlet and Courtyard.

**Tech Stack:** C# / .NET 10, `browser-wasm`, JSImport/JSExport with `Span<int>` and `Span<byte>` as memory views, WebGPU, WGSL from stage 2, headless Chrome, xunit, Roe.

**Spec:** `docs/superpowers/plans/2026-11-27-browser-target.md`: "Design", "Stage 4: the WebGPU backend", its Global Constraints and Review Focus, and "Stage 0 findings". Stage 3's plan, `2026-11-29-web-host.md`, for the browser host this builds on.

## Global Constraints

The parent plan's Global Constraints hold. These bite here:

- The desktop game must not change. After each pull request, Shapes, Hamlet, Courtyard and Reef shots with the same `--seed`, `--ticks` and `--size` match `main` from before it, and `--validate` reports no new messages.
- Desktop speed must not drop: Reef's and Hamlet's CPU frame time, measured as `docs/profiling.md` says, rises by no more than 0.2 ms.
- A running frame allocates nothing, on both backends.
- One sub-stage is one pull request into `main`, worked one task at a time in the main checkout.
- Braces on every control statement. Edit with the Edit tool. Docs change in the same commit as the code.
- `dotnet roe` clean before each commit. Conventional commits, no Claude author, no `Co-Authored-By`.
- Every new test is proven able to fail. Never pass `--no-build`.
- Every effect the browser can't run is switched off there, and the game still starts.

## Review Focus

- A browser with no WebGPU, or a GPU without a feature the renderer needs: the page says what is missing in a sentence instead of a black canvas. Pinned in 4b.
- The canvas resized while a frame is in flight: the targets are made again once, and no destroyed texture is used. Pinned in 4b.
- A file outside the Vulkan-only list that names `VulkanGpu` or `VulkanContext`: the fence test fails, so the browser can't reach Vulkan by a path nobody noticed. Pinned in 4a.
- A one-off submit at load (cloud noise, the sky's SH, probe cubes) in the browser, where nothing can wait for the GPU: its work still runs before the first frame that reads it. Pinned in 4a's `SubmitNow` contract and 4b's player.
- A material whose textures change after it was first drawn, in the browser: its bind group is made again, not left pointing at the old textures. Pinned in 4c.

---

## Stage 4a: the renderer takes a GpuDevice

Branch `feat/web-renderer-seam`. Nothing changes on screen.

### Task 1: What the renderer asks of the device

**Files:**
- Modify: `src/Rendition/Gpu/GpuDevice.cs`, `src/Rendition/Gpu/Vulkan/VulkanGpu.cs`, `src/Rendition/Gpu/Vulkan/VulkanFrames.cs`, `src/Rendition/Gpu/Vulkan/FrameLikeSubmit.cs`
- Create: `src/Rendition/Gpu/GpuAbilities.cs`
- Modify: the callers of `RecordLikeAFrame`, `SubmitAndWait`, `WaitIdle`, `Bridge.Frames`, `Bridge.FlushWrites`, and `Context.Abilities`, `Context.CanTrace`, `Context.Gpu` outside the fence
- Test: `tests/Rendition.Gpu.Tests/GpuLayerGpuTests.cs`

**Interfaces:**
- `GpuAbilities(bool CanTrace, string? NoTraceReason, bool Multiview, bool MaterialTable, bool TimerQueries)`. `MaterialTable` is true where every material sits in one bindless table (Vulkan), false where each has its own group (the web).
- `GpuDevice.Abilities`, replacing the `Multiview` property; `GpuDevice.Info → GpuInfo`; `GpuDevice.WaitIdle()`.
- `GpuDevice.SubmitNow(Action<CommandList> record)`: records a list and submits it with the writes waiting before it. Work it does runs before anything submitted later; on Vulkan it also waits, and on the web it does not. Replaces `RecordLikeAFrame` and the `SubmitAndWait` calls that play a list.
- `GpuDevice.BeginFrame(int slot, List<IDisposable> retire) → CommandList`, `WaitFrame(int slot)`, `SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface)`, which `FrameRecorder` and `FramePresenter` call in place of `Bridge.Frames`. Vulkan-only work inside a frame still gets the command buffer with `VulkanGpu.Native(list)`.

- [ ] **Step 1: Write the failing tests.** In `GpuLayerGpuTests`: `Work_submitted_now_lands_before_the_next_frame_reads_it` (a `SubmitNow` that clears a buffer to a value through a copy, then a frame that copies it to a readable buffer, reads the value), and `The_device_says_what_it_can_do` (on the test GPU, `Abilities.MaterialTable` is true, and `Abilities.CanTrace` agrees with `NoTraceReason` being null). 0 validation messages.
- [ ] **Step 2: Run them.** `dotnet test tests/Rendition.Gpu.Tests -c Release --filter "FullyQualifiedName~GpuLayerGpuTests"`. Expected: they fail to compile.
- [ ] **Step 3: Implement** the members on `GpuDevice` and `VulkanGpu`, then move the callers to them.
- [ ] **Step 4: Run** the fast tests and the GPU tests. Expected: pass. Prove they can fail: skip the writes in `SubmitNow`, and report `MaterialTable` false.
- [ ] **Step 5: Commit** `refactor: ask the GPU device for frames, one-off work and what it can do`, with `design.md`'s "GPU layer" updated.

### Task 2: Stages and passes take a GpuDevice

**Files:**
- Create: `src/Rendition/VulkanParts.cs`: what only Vulkan has, made with the device and null without it: the context, the bindless table and slots, tracing, the trace passes, FSR, live pipeline reload.
- Modify: `SceneStores.cs`, every stage, pass and `Vulkan/` helper that takes `(VulkanContext Context, VulkanGpu Gpu)` or a `VulkanGpu`, and `Renderer.cs` (`ValidationErrors`, `NoTraceReason`, `Gpu`)
- Create: `src/Rendition/Passes/SceneMaterials.cs`: the material group's layout and a `MaterialBinding`, which scene passes take in place of the `ResourceTable`. On Vulkan it adopts the table; 4c adds the other shape.
- Test: `tests/Super.Tests/Gpu/VulkanFenceTests.cs`

**Interfaces:**
- `SceneStores.Gpu → GpuDevice`, `SceneStores.Vulkan → VulkanParts?`.
- Stages and passes take `GpuDevice gpu`. Code that does Vulkan-only work takes `VulkanParts`, and code that does it only when it can takes `VulkanParts?`.
- `SceneMaterials(GroupLayoutId Layout, MaterialBinding Binding)`.

- [ ] **Step 1: Write the failing test.** In `VulkanFenceTests`: `Only_the_listed_files_name_the_Vulkan_device`: a file outside `VulkanOnly` and a short `MakesTheDevice` list (`SceneStores.cs`, `VulkanParts.cs`) whose text names `VulkanGpu` or `VulkanContext` fails, with the files named.
- [ ] **Step 2: Run it.** Expected: fails, naming the 60-odd files of the survey.
- [ ] **Step 3: Move them,** a group at a time (post, compute, geometry, capture, frame), building and running the fast tests between groups.
- [ ] **Step 4: Run** the fast tests, the GPU tests, Roe, the shots of Shapes, Hamlet, Courtyard and Reef against `main`, and Reef's and Hamlet's CPU frame time. Expected: shots match, 0 validation messages, time within 0.2 ms. Prove the test can fail: name `VulkanGpu` in a pass.
- [ ] **Step 5: Commit** `refactor: build the renderer on a GpuDevice`, with `design.md` updated, and open the pull request.

---

## Stage 4b: WebGPU draws Shapes

Branch `feat/webgpu-device`, planned to task level when 4a has merged. What it holds:

- The page asks for an adapter and a device with the features the parent plan lists (`float32-filterable`, `rg11b10ufloat-renderable`, `texture-compression-bc`, and the format tiers) before `Main`, and names what is missing in a sentence when it can't.
- `WebGpu : GpuDevice` in `src/Rendition/Gpu/Web/`, with every create, write and destroy one JSImport call taking ints and spans, and `gpu.js` beside the loader, which keeps the JS objects in tables by id.
- Shaders: the web build ships each `.wgsl` and its `.layout.spv` beside the content, and `CreateShader` reads them through `ShaderLayout`, the same reflection the Vulkan backend uses.
- The command player in `gpu.js`: one `runCommands(words)` a frame, with `SetConstants` going through a ring of uniform data at a dynamic offset in group 3.
- The canvas as a `GpuSurface`, configured on resize, and a page mode that runs a seed and a number of ticks and posts the canvas as a PNG to the server that serves the page.
- `WebGame` makes a `Renderer` on `WebGpu`, with tracing, FSR, the bindless table and baking off.
- A test marked `[Trait("Needs", "Browser")]` that publishes Shapes, serves it, drives headless Chrome, and compares the shot with a desktop shot made with ray tracing off.

## Stage 4c: materials per group, Hamlet and Courtyard

Branch `feat/web-materials`, planned to task level when 4b has merged. What it holds:

- The second `SceneMaterials` shape: a bind group per material with its textures and constants, made again when they change, chosen when `Abilities.MaterialTable` is false. Draws are grouped by material already, so it costs one bind per group.
- Material textures through the layer on the web, block-compressed as cooked.
- Hamlet drawn, then Courtyard with the light baked on desktop, each compared with desktop shots, and the error threshold written down.
- `docs/web.md`'s "What doesn't work yet" loses drawing, and names what the browser draws differently.
