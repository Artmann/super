# DirectX 12: a second desktop backend

Design for drawing with Direct3D 12 on Windows, agreed on 2026-12-16.
Delete this file once the work has shipped; the lasting description goes in `docs/rendering.md`, `docs/command-line.md` and `docs/design/gpu-layer.md`.

## Why

Super is becoming an engine people ship games with.
A shipped game must start on as many Windows PCs as it can, and keep running when a PC's Vulkan is broken.
Direct3D 12 is the API Windows and its GPU drivers are tested hardest on, so it gives players a second way in.

The Steam survey of November 2026 shapes what to expect from it:

- 90.5% of systems have a DirectX 12 GPU and 0.4% a DirectX 11 one; most of the rest are Macs and Linux machines reporting as "DirectX 8 and below".
- Windows is 93.6% of the survey: Windows 11 73.2%, Windows 10 20.3%.
- Nearly every DirectX 12 GPU on Windows also has a Vulkan driver (NVIDIA from Kepler, AMD from GCN, Intel from Skylake).

So Direct3D 12 adds reliability more than reach.
The PCs it helps are the ones where Vulkan is missing or misbehaves: old or OEM-locked laptop drivers, overlays and capture tools that hook Vulkan badly, remote desktop and virtual machines, and Snapdragon laptops whose Vulkan is weak.

## Goals

- A game draws on Direct3D 12 with the same picture as on Vulkan, apart from the Vulkan-only work listed below.
- The backend is picked when the game starts, not when it's built: one Windows build carries both.
- `auto`, the default, starts on Vulkan and falls back to Direct3D 12 when Vulkan can't start, so a player never sees a crash where a picture was possible.
- When Vulkan starts but then crashes or loses the GPU, the next start under `auto` uses Direct3D 12.
- A player can choose the backend in the graphics settings, and a developer with `--gpu`.
- Screenshots, recordings and validation work on both backends, so a difference can be shown and fixed.
- Games build and ship natively for Windows on ARM (`win-arm64`), for Snapdragon laptops, where Direct3D 12 is the better-supported API.

## Non-goals

- Ray tracing (DXR), FSR's DirectX version and baking on Direct3D 12.
  They call Vulkan directly in about 20,000 lines, and players gain little: baking is a developer's tool, and ray tracing is a choice.
  On Direct3D 12 they are left out as they are in the browser: baked light is still read and drawn, and TAA stands in for FSR.
- Direct3D 11, for GPUs older than DirectX 12.
- Xbox. Direct3D 12 is a step towards it, but consoles need their own SDKs and agreements.
- Live shader reload on Direct3D 12. It stays a Vulkan tool.
- Developing on Windows on ARM. The cooker, shader tools and Assimp run on x64; an ARM developer machine runs them emulated. Only the shipped game is native ARM.

## Anti-goals

- A second renderer. The renderer draws through the GPU layer; Direct3D 12 is one more backend of that layer, like WebGPU, and no pass learns which backend it runs on except through `GpuAbilities`.
- Hand-written HLSL. The GLSL shaders stay the one source; Direct3D 12's shaders are made from them by the build.
- A weaker picture on Direct3D 12 than on Vulkan for anything the layer covers, such as the browser's cut-down shaders.
- Direct3D names leaking out of the backend, as `VulkanFenceTests` keeps Vulkan's in.

## What Super has today

The renderer draws through `src/Rendition/Gpu`, a layer shaped like WebGPU: ids for textures, views, buffers, samplers, shaders, pipelines and bind groups, a `CommandList` of int words that a backend plays, and a `GpuQueue` for frames.
`Gpu/Vulkan` (about 3,500 lines) and `Gpu/Web` (about 1,200) implement it.
`GpuAbilities` says what a backend can do that another might not: trace rays, multiview, the material table, half-float pairs and indirect first instance.

The renderer can run on a device made outside it, through `RendererSurface.On` and a `GpuStart`, which is how the browser's device reaches it.
Then `SceneStores` makes no `VulkanParts` and no `RayTracing`, so baking, tracing and FSR are left out.
The work only Vulkan does goes through `SceneStores.Vulkan`, null on other backends.

Shaders are GLSL, built by `src/Shaders.targets` with `glslc` to SPIR-V, plus a `.layout.spv` that keeps the binding names `ShaderLayout` reads.
The web pass builds them again with `SUPER_WEB`, splits combined samplers with `spirv-opt`, and turns them into WGSL with naga.
The Vulkan SDK on the developer's machine already has `dxc` and `spirv-cross`.
Only the bakers, `probe_trace.comp` and `trace_debug.comp` use ray queries.

## Approaches

These were weighed:

1. Reuse the browser's shaders: naga turns the `SUPER_WEB` SPIR-V into HLSL, `dxc` compiles it.
   Quickest, as the web pass has already made every shader work without Vulkan-only features.
   But Direct3D 12 would draw the browser's picture: no material table, constants in a uniform block, and the other `SUPER_WEB` cuts.
2. Use the desktop shaders: `spirv-cross` turns the Vulkan SPIR-V into HLSL, `dxc` compiles it to DXIL, and the material table becomes a descriptor table on Direct3D 12.
   The picture matches Vulkan apart from tracing, FSR and baking.
   More work up front: root signatures, a descriptor heap for the table, and shaders where the conversion stumbles.
3. Full parity: the second, plus DXR, FSR's DirectX version and baking on Direct3D 12.
   About 20,000 more lines for features players hardly need.

The user picked the second.
The third can come later, a piece at a time, if a game needs it.

The user also chose that `auto` covers Vulkan that crashes after it starts, not only Vulkan that fails to start, and that a native `win-arm64` build is part of this work.

## Design

### Choosing the backend

`RendererOptions.Backend` is a `GpuBackend`: `Auto`, `Vulkan` or `Direct3D12`.
`--gpu auto|vulkan|d3d12` sets it from the command line, and the graphics profile keeps a player's choice, shown in the graphics settings.
The choice takes effect at the next start; switching while running is not needed.

`Auto` is Vulkan everywhere, with Direct3D 12 as the fallback on Windows.
It falls back when Vulkan can't be loaded, no instance or device can be made, or the swapchain can't be made, and logs why in one line.
Vulkan is first because it's the tested path and the only one with ray tracing and FSR.
This order is my call; flipping it later is one line.

### Falling back after a crash

`auto` also remembers a Vulkan that started and then failed.
Before it makes the Vulkan device, it writes a "starting on Vulkan" mark to the player's user data, beside the graphics profile, with the GPU's name and driver version.
Once the game has presented frames for a few seconds, the mark is cleared.
If Vulkan reports a lost device, the renderer records "Vulkan failed on this GPU and driver" with the reason, and the game exits with a short message rather than hanging.
A crash leaves the mark in place, which counts the same.

At the next start, `auto` reads the record and uses Direct3D 12, and logs why.
It stays on Direct3D 12 for that GPU and driver until the driver version changes, when it tries Vulkan once more, or until the player picks a backend themselves.
An explicit `--gpu` or setting ignores the record.
The record is small JSON in user data (`docs/user-data.md`), so it survives updates and a player can delete it.

Switching while the game runs is still a non-goal: the fallback takes effect at the next start.

Asking for `Direct3D12` off Windows throws with a sentence that says so.
`GpuAbilities.Info` and the stats panel name the backend, so a bug report says which one ran.

Starting must not need `vulkan-1.dll` when Direct3D 12 is chosen or fallen back to.
Today GLFW is started with the renderer's Vulkan loader (`VulkanLibrary`, `OsWindow`); that becomes conditional, and the window gets its `HWND` from `glfwGetWin32Window`.

### Where it lives

`src/Rendition/Gpu/D3D12/`, beside `Vulkan/` and `Web/`, with `D3D12Gpu : GpuDevice` at its heart and the same split into small files: buffers, textures, views, samplers, pipelines, group layouts, bind groups, the player, frames, queue, surface, reads, writes, query sets and formats.

It uses `Silk.NET.Direct3D12` and `Silk.NET.DXGI` at 2.23.0, the same family and version as `Silk.NET.Vulkan` today, so there is one binding style and one version to bump.
(My call; Vortice.Direct3D12 is the fallback if Silk's COM wrappers get in the way.)

The Direct3D 12 device is made inside Rendition the same way the Vulkan one is, and reaches the renderer as a `GpuStart`, like the browser's.
Without `VulkanParts`, what only Vulkan does is already left out.

The renderer still assumes in a few places that a device from a `GpuStart` is the browser's, and those change:

- The `GpuStart` branch of `SceneStores` makes `new ResourceTable(Gpu, bindless: null)`. It takes the device's table instead when `GpuAbilities.MaterialTable` is true (see "Bind groups and root signatures").
- `ParticlePass` takes a `BindlessSet`, and several passes test `resources.Bindless is null`. They test `GpuAbilities.MaterialTable` and use the layer's table instead.
- The validation count, the GPU's memory and budget, and idle waits come from `VulkanParts`, so `Renderer.ValidationErrors` is 0 for any other device. They move onto `GpuDevice` (or `GpuStart`), which both backends fill and the browser leaves at 0.

A fence test like `VulkanFenceTests` keeps Direct3D 12's names inside `Gpu/D3D12` and the one place that picks the backend.

### What the GPU needs

The floor is a Direct3D 12 device at feature level 11_0 with resource binding tier 2 and shader model 6.0.
Tier 2 lets a descriptor table hold every texture, which the material table needs.
That keeps every DirectX 12 GPU from NVIDIA's Kepler, AMD's GCN and Intel's Skylake on.
It leaves out Intel's Haswell and Broadwell graphics (HD 4600 and kin, about 0.2% on Steam), which are tier 1; supporting them would need a second shader set without the table.

`GpuAbilities` on Direct3D 12:

- `CanTrace` is false, with the reason "ray tracing runs on Vulkan only".
- `Multiview` is false. View instancing draws at most 4 views, and the cube captures draw 6 faces at once, so they go a face a pass, as on the web. Splitting them 4 + 2 can come later if the captures show up in the timings.
- `MaterialTable` is true.
- `HalfFloatPairs` is `Rg16Float` where typed UAV loads of it are supported, else `Rgba16Float`.
- `IndirectFirstInstance` is true; `ExecuteIndirect` takes a start instance.

### Shaders

A third pass in `Shaders.targets` builds every shader the desktop uses from its desktop SPIR-V into HLSL with `spirv-cross` at shader model 6.0, then compiles it with `dxc` into `name.ext.dxil` beside the `.spv`.
The shaders it skips get a list of their own, `VulkanOnlyShader`: the bakers, `probe_trace.comp`, `trace_debug.comp`, and `probe_capture.vert`, which needs multiview.
`DesktopOnlyShader` can't be reused, since it also lists `mirror_surface*.vert`, which Direct3D 12 needs for planar mirrors.
The surface shaders' extra builds (channels, shadow and `SurfaceMirror`) get their `.dxil` too, for the engine's shaders and a game's own.
The `.layout.spv` stays the source of binding names for both backends, so `ShaderLayout` is unchanged.

The conversion keeps Vulkan's set and binding as Direct3D's register space and number, `register(tN, spaceM)`, so the backend can build root signatures from the layout it already reads.
Combined image samplers become a texture and a sampler with the same number.
Push constants become a constant buffer the root signature fills as root constants, at a space no group uses.
Vertex shaders flip Y (`--flip-vert-y`), because Vulkan's clip space points down and Direct3D's up, so the same matrices give the same picture.

The pass runs on every Windows build, the game's included, since `Shaders.targets` also compiles a game's own shaders.
`dxc` and `spirv-cross` come with the Vulkan SDK, which the build already needs for `glslc`, so a missing tool fails the build with a sentence naming it, rather than shipping a game without `.dxil`.
On a Mac or Linux it runs only with `SuperD3D12Shaders=true`.
A shader that stops converting fails the build, as on the web.
As a second guard, Direct3D 12 refuses to start when a `.dxil` it needs is missing, and `auto` then stays on Vulkan with a log line.

Stage 2 checks first that the SDK's `dxc` signs the DXIL it writes, since there's no `dxil.dll` beside it and Direct3D 12 refuses unsigned shaders outside developer mode.
If it doesn't, the build takes `dxc` and `dxil.dll` from Microsoft's DirectXShaderCompiler release, as a pinned package.

The material table's textures each carry their own sampler today: combined image samplers, repeat, clamp or nearest per slot.
Converted as they are, that would be a sampler array as long as the table, past Direct3D 12's 2,048 shader-visible samplers.
So with `SUPER_D3D12`, `material_textures.glsl` declares the table as plain textures and samples through a small fixed set of samplers, picked by a sampler kind kept per slot.
Vulkan's shaders stay as they are, so the Vulkan picture can't change.
(My call; making both backends use the sampler kind would mean one path, but would touch Vulkan's picture for no gain there.)

Any other workaround the conversion needs also goes under `#ifdef SUPER_D3D12`, as `SUPER_WEB` does today, kept as small as possible.

### Resources and states

Images rest readable between passes, as on Vulkan: `PixelShaderResource | NonPixelShaderResource` for colour, the same plus `DepthRead` for depth.
The player moves a pass's targets to `RenderTarget` or `DepthWrite` as it begins and back as it ends, following the same rules the Vulkan player follows for layouts, held targets and read-only depth.
Legacy resource barriers are enough; enhanced barriers would need the Agility SDK.

Depth textures that shaders sample are made typeless (`R32_TYPELESS`) with a `D32_FLOAT` depth view and an `R32_FLOAT` shader view.
`D3D12Formats` is the one place formats cross, as `VulkanFormats` is.

Buffers come from committed resources at first; a sub-allocator like `StagingPool` can come when the numbers say so.
Uniform buffer views need 256-byte alignment, so the layer's uniform offsets are checked for it.
Uploads go through an upload ring; reads and captures copy to a readback buffer with rows padded to 256 bytes and strip the padding.

### Bind groups and root signatures

One shader-visible CBV/SRV/UAV heap and one sampler heap for the device.
A bind group is a contiguous run in each heap, written once when the group is made, freed when it's destroyed.
A group layout maps to one descriptor table of resources and, if it has samplers, one table of samplers.
A pipeline's root signature is its groups' tables in group order, then the root constants.
Binding a group sets its tables at the next draw, so groups can still be set before or after the pipeline.

The material table is one unbounded SRV range at its own space, filled as `BindlessSlots` fills slots today.
`ResourceTable` reaches it through a small layer interface in place of the Vulkan-only `BindlessSet`, which both backends implement.
That interface is the one change to the layer this work needs; everything else implements what is there.

### Frames and the window

A DXGI flip-model swapchain (`FLIP_DISCARD`) on the window's `HWND`, with as many buffers as frames in flight.
Flip model can't make sRGB buffers, so the swapchain is `B8G8R8A8_UNORM` and its render target views are `B8G8R8A8_UNORM_SRGB`, which the finish pass writes linear colour into as it does on Vulkan.
Vsync off presents with `ALLOW_TEARING` where the display allows it.
A fence per frame slot backs `WaitFrame`; `SubmitNow` and `WaitIdle` use the same fence.
The window's images are held targets, as `AdoptedTarget.ForHeld` makes them on Vulkan.
`RenderSettings.ExclusiveFullscreen` is a borderless window on Direct3D 12, which the flip model makes as fast as exclusive fullscreen; DXGI's exclusive mode isn't used. (My call.)

GPU timings use a timestamp query heap, read back and divided by the queue's timestamp frequency.

### Validation

`--validate`, and the screenshots and recordings that validate by default, turn on Direct3D's debug layer.
Its messages come through `ID3D12InfoQueue1`'s callback and are counted on the device (see "Where it lives"), and printed the same way Vulkan's are, so "how many validation messages" means the same on both.
`--no-validate` turns it off.

### Windows on ARM

`dotnet publish -r win-arm64` makes a native ARM game.
The natives a game ships already have ARM builds in the packages Super uses: GLFW (`Ultz.Native.GLFW`), OpenAL Soft (`Silk.NET.OpenAL.Soft.Native`) and Jolt (`JoltPhysics.Native`).
AMD's FidelityFX library in `third_party/fidelityfx` is x64 only, so FSR is left out on ARM even on Vulkan, and TAA draws instead; `FrameTargets.Fsr` is already null wherever FSR can't load.
`Super.targets` and the package's `buildTransitive` learn `win-arm64` wherever they name `win-x64`, such as for ReadyToRun and the natives copied beside the game.
Under `auto`, ARM goes the same way as x64: Vulkan first, where Qualcomm's driver has it, then Direct3D 12.
(Whether ARM should start on Direct3D 12 instead is worth deciding once it has run on a real Snapdragon laptop.)

Nobody here has a Snapdragon laptop yet, so ARM is checked three ways:

- CI publishes an example for `win-arm64` and checks every native it needs is in the folder and is an ARM64 image.
- GitHub's `windows-11-arm` runners run the fast tests and the Direct3D 12 tests on WARP.
- A Snapdragon machine runs an example by hand before this ships, and its shot goes in the PR.

### Tests

The layer's GPU tests (`GpuLayerGpuTests` and the others that only use the layer) run on both backends, as a theory over `GpuBackend`.
A picture test draws a few examples on both backends and compares them within a tolerance, so a difference in the conversion shows as a failed test rather than on a player's screen.
On a machine without a GPU, Direct3D 12's WARP adapter draws on the CPU; that lets CI run the Direct3D 12 tests on GitHub's Windows runners, which have no GPU.
`RendererOptions` gets a way to ask for WARP for the tests only.

### Docs

- `docs/rendering.md`: choosing the backend, what each one can do, and what `auto` does.
- `docs/command-line.md`: `--gpu`.
- `docs/design/gpu-layer.md`: a Direct3D 12 section beside the Vulkan and web ones.
- `docs/getting-started.md`: that a Windows build carries both, which GPUs Direct3D 12 needs, and publishing for `win-arm64`.
- `docs/user-data.md`: the backend record `auto` keeps.

## Stages

Each stage ends with something to see or test, and they land on `feat/directx`.

1. Choosing: `GpuBackend`, `--gpu`, the setting, the start-up fallback, starting GLFW without the Vulkan loader. Direct3D 12 makes a device and swapchain and clears the window to a colour.
2. Shaders: the signing check, then the build makes `.dxil` for every shader the desktop uses, the engine's and an example game's, and a test makes a shader from each on a Direct3D 12 device.
3. Resources: buffers, textures, views, samplers, writes, reads and query sets, with the layer's resource tests on both backends. Validation counts move onto `GpuDevice`.
4. Drawing: root signatures, bind groups, the player, frames. Fullscreen passes and simple examples (Shapes, Bricks) draw.
5. The full picture: the material table with its sampler kinds, indirect draws, compute, the renderer's `GpuStart` assumptions. Showroom, Forest and Reef draw and match Vulkan in the picture test.
6. Falling back after a crash: the start mark, the lost-device record, and the next start's choice, with tests on a fake clock and a temp user-data folder.
7. Windows on ARM: `win-arm64` publishing, the native check, the ARM CI runner.
8. Finishing: captures and `--screenshot`, WARP in CI, docs, and before-and-after shots of an example on both backends.

## Left to the builder

- How root constants and spaces are numbered, as long as no group's space collides.
- The size of the descriptor heaps and how runs are freed and reused.
- Which examples the picture test uses and its tolerance.
- Whether `spirv-cross` runs as the `.exe` or through `spirv-cross-c-shared.dll`; the `.exe` is simpler in MSBuild.
- Workarounds for shaders the conversion trips on, as long as each is small and commented.

## Not yet

- Ray tracing on Direct3D 12 (DXR).
- FSR on Direct3D 12.
- Baking on Direct3D 12.
- Intel Haswell and Broadwell (resource binding tier 1).
- Live shader reload on Direct3D 12.
- Switching backend without restarting.
- Multiview on Direct3D 12 (cube captures in 4 + 2 views).
- FSR on Windows on ARM.
- A list of known bad drivers that `auto` sends straight to Direct3D 12.
