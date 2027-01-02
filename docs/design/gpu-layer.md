# GPU layer design

The layer between Rendition and Vulkan, Direct3D 12 or WebGPU, and how resources live and die.

## Choosing the backend

`RendererOptions.Backend` is a `GpuBackend`: `Auto`, `Vulkan` or `Direct3D12`.
In Super it comes from `--gpu` when given, and otherwise from `Graphics.Screen.Backend`, which `GameWindow` passes on.
The first thing `Renderer` does is `GpuChoice.Check`, before `SceneStores` loads any GPU library.
It takes whether the machine runs Windows as an argument, so the rule is tested on every machine.
`GpuChoice` is the one place that decides which backend starts.
`GpuBackends.Parse` and `GpuBackends.Name` hold the `--gpu` spellings, which the graphics profile writes too, through a converter on `GraphicsScreen.Backend`.

`GpuChoice.Order` lists the backends to try: `Auto` is Vulkan then Direct3D 12 on Windows and Vulkan alone elsewhere, and a backend asked for by name is tried alone.
`GpuStarter.StartStores` makes the `SceneStores` and the window's `GpuSurface` on the first one that starts, through `GpuStarter.Start`, which is generic over what starting makes so its rules are tested without a GPU.
`FrameTargets.Start` takes that surface rather than making it.
On Vulkan, `GpuStarter.OnVulkan` makes the swapchain inside the start, and turns an `InvalidOperationException` from it into a `GpuStartException`, after disposing the stores and the device, so a swapchain an overlay breaks falls back too.
A backend that can't start throws `DllNotFoundException` or `GpuStartException`, and the next one is tried.
Once one starts, each that didn't gets one line on the error output with its reason; when all fail, one `GpuStartException` names every reason and keeps the first as its inner exception.
Any other exception, and any failure when there's nothing after it, is thrown as it is, so a bug isn't hidden behind a fallback.
`GpuStarter.cs` is the one file outside `Gpu/D3D12` that may name Direct3D, as it makes that backend's `GpuStart` for `SceneStores`.
A device from `RendererSurface.Start`, such as the browser's, skips the starter.

`VulkanStartup.Context`, which `SceneStores` makes its context through, turns what `VulkanContext` throws while starting (an `InvalidOperationException` for no instance, surface, device or extension, or Silk's `FileNotFoundException` for a missing `vulkan-1.dll`) into a `GpuStartException` carrying the same message.
`GpuStartException` is an `InvalidOperationException`, so callers that caught Vulkan's start errors still do.
`SceneStores` does the same for an `InvalidOperationException` while it makes Vulkan's stores after the context, disposing what it had made first.
`VulkanValidation.Require` throws `NotSupportedException` instead, so a missing validation layer stops the run rather than falling back to an unvalidated Direct3D 12.
A `VulkanContext` whose constructor throws frees what it had made, through `Dispose`, which skips what wasn't made, so a failed Vulkan leaves no instance, device or surface on the window for the next backend.

The window is made before the renderer, so `GameWindow` asks `GpuBackends.Order`, the public face of `GpuChoice.Order`, and hands the list to `OsWindow` in `WindowSetup.Backends`.
GLFW is started on `VulkanLibrary.ShareWithGlfw` whenever Vulkan is in the list, first or not, and checks `glfwVulkanSupported` only when Vulkan is the only backend, so a machine without Vulkan still opens the window under `Auto`.
The window has no client API, so the same window serves whichever backend starts, and Direct3D 12 finds it through its `HWND`.

### The crash record

`BackendRecord` is `gpu-backend.json`: a GPU name, a driver version, a `BackendState` (`Starting`, `Failed`, `Direct3D12Starting` or `VulkanOnly`) and a reason.
It is serialised through a source-generated JSON context, so a trimmed build keeps its fields, and a file missing one, or one that isn't JSON, reads as no record with one line on the error output.
`BackendHistory` is the one reader.
`GameWindow` opens it, only under `Auto` and only for live play, as `Game` leaves `WindowSetup.BackendRecordFolder` null for screenshots, recordings, profiles and bakes, and hands the same history to `GpuBackends.Order` for the window and to `RendererOptions.History` for the renderer.
`BackendHistory.Open` reads the record and, on Windows, which GPU and driver the machine has, through `D3D12Driver.Fastest`: DXGI's first hardware adapter by high-performance preference and the user-mode driver version from `CheckInterfaceSupport`.
That needs no Vulkan, so it's known before the window, and it's the GPU Vulkan's device pick usually lands on too, since that also prefers a discrete GPU.
`GpuChoice.Order` puts Direct3D 12 first when `GpuChoice.Remembered` finds the record names that GPU and driver in the `Starting` or `Failed` state, and `GpuStarter.Start` logs why.
`GpuChoice.Retried` finds a `Direct3D12Starting` record instead, which keeps Vulkan first, and `GpuStarter.Start` logs that it tries Vulkan again.

When `Auto` is about to try Vulkan with Direct3D 12 after it, `GpuStarter.Start` has the history write a `Starting` mark, before Vulkan makes its instance, so a crash anywhere in Vulkan's start leaves it behind.
When the record put Direct3D 12 first, `BackendHistory.MarkStarting` writes the same record in the `Direct3D12Starting` state, keeping Vulkan's reason, before Direct3D 12 makes its device.
A crash leaves that behind, so the next start goes back to Vulkan first rather than staying on a backend that crashes too.
A game that crashes on both goes back and forth between them.
A backend that fails to start the usual way takes its mark away, putting the record back as the run found it, as the fallback already covers that run.
Any other exception from the start is thrown rather than crashed: Vulkan's mark goes, as it would blame Vulkan wrongly, but a Direct3D 12 mark, which only the record puts there, stays, so a Direct3D 12 that throws on every start sends the next one back to Vulkan.
`D3D12Start.Make` checks with `D3D12Shaders.CheckBuilt` that every shader beside the game has its `.dxil`, so a build without dxc fails Direct3D 12's start and `Auto` stays on Vulkan.
It leaves out the shaders a project lists as `VulkanOnlyShader`, Rendition's in `Rendition.csproj` and a game's in its own project, which the Direct3D 12 pass in `Shaders.targets` writes to `shaders\<project>.vulkan-only`, one name a line, and the package carries.
A game's own Vulkan-only shader so doesn't keep the whole game off Direct3D 12; making it there throws when the game asks for it.
Surface shaders a game makes while it plays, such as a material graph's, have no `.dxil`, which `CheckBuilt` can't see.
`MaterialAssets.CreateShader` catches the `NotSupportedException` Direct3D 12 throws for one, and with a history, which `AssetsAndBakes.Make` hands it from `RendererOptions.History`, `BackendHistory.KeepOnVulkan` writes a `VulkanOnly` record and takes this run's mark away, before it throws again saying the next start draws with Vulkan.
`GpuChoice.Remembered` reads only `Starting` and `Failed`, so a `VulkanOnly` record keeps Vulkan first, and `BackendHistory.MarkStarting` writes no mark over it, so the record stays whatever the driver and a Vulkan crash doesn't send the game to Direct3D 12 again.
Under a backend picked by name there is no history, and the message says to use `--gpu vulkan`.
`BackendWatch` in Super calls `BackendHistory.Settled` after 5 seconds of presented frames, counted from the first one, or when play returns normally.
That clears a Vulkan mark and puts the record back over a Direct3D 12 one, so Direct3D 12 stays first; it leaves a record that changed since, such as a `Failed` one, alone.
The run stays marked, so a device lost later is still recorded.
`VulkanExtensions.Check` throws `GpuLostException` for `VK_ERROR_DEVICE_LOST`, and `D3D12Errors.Check` throws it, naming Direct3D 12, for a removed, hung or reset device.
It is an `InvalidOperationException`, so code that carries on after one, such as the background bakes, lets a `GpuLostException` through.
`GameWindow.Run` catches it, has the history write a `Failed` record when this run marked Vulkan, and calls `Environment.Exit(1)`, as disposing a lost device can hang.
Before it exits it hands a `GpuLoss` to `GameOptions.OnGpuLost`: the `GpuInfo` read when the device was made, the exception, and `GpuHealth.LostReason`, which on Direct3D 12 is `GetDeviceRemovedReason`, as `Present` and the other calls mostly answer only that the device was removed.

Not yet:

- Falling back when Vulkan starts and makes its swapchain but fails while making the first pipelines, in `FrameStages`.
- Running the shaders material graphs compile at run time on Direct3D 12, which would need dxc in the game; such a game stays on Vulkan.

## Direct3D 12

The backend lives in `src/Rendition/Gpu/D3D12/`, on Silk.NET.Direct3D12 and Silk.NET.DXGI, which load the `d3d12.dll` and `dxgi.dll` that ship with Windows.
`D3D12FenceTests` keeps their names inside that folder and `GpuStarter.cs`.
`D3D12Formats` is the one place the layer's formats and DXGI's cross, as `VulkanFormats` is on Vulkan.

`D3D12Start.Make(options, hwnd)` makes the backend's `GpuStart`, and `GpuStarter` hands it the window's `HWND` from `RendererSurface.Win32Window`.
It takes the GPU Windows ranks fastest, through `EnumAdapterByGpuPreference`, leaving out software devices, and moves on to the next GPU when one falls short.
`RendererOptions.UseWarp`, which only tests set, starts on WARP, Windows' software device, so the GPU tests run the same on any Windows machine.
The tests set it when `SUPER_TEST_WARP=1` or no GPU can start Direct3D 12.
The Direct3D 12 test classes that need no Vulkan renderer sit in their own collections, `Direct3D12Collection` and `Direct3D12DebugLayerCollection`, without a `GpuFixture`, so they run on a machine with no Vulkan GPU.
They need no fixture: GLFW starts with the first test window and stays up until the process ends.
The tests shared by both backends take the Vulkan device through `VulkanIfAny`, the `DebugLayerCollection` fixture, which holds the error rather than throwing when Vulkan can't start, so their Direct3D 12 rows still run and only the Vulkan rows fail.
CI runs them on WARP with `--filter "(FullyQualifiedName~D3D12|DisplayName~Direct3D12)&Needs!=HardwareGpu&Needs!=Vulkan"`, which takes the Direct3D 12 rows of the shared tests too, on the x64 Windows job and the Windows on ARM job, whose runners have no GPU.
`Needs=HardwareGpu` marks the driver check, which needs a real GPU, and `Needs=Vulkan` the tests that compare a Direct3D 12 picture with Vulkan's.
Both jobs install Windows' Graphics Tools first, for the debug layer.
`EnableValidation` turns on the debug layer, and stops start-up with a `GpuStartException` when Windows' Graphics Tools aren't installed.

The floor is feature level 11_0, resource binding tier 2, shader model 6.0 and `TypedUAVLoadAdditionalFormats`, which the volumetric fog needs to read the half-float volume that compute wrote.
A GPU below it fails start-up with a `GpuStartException` that says what fell short, such as `This GPU's Direct3D 12 driver has resource binding tier 1; Super needs tier 2.`, so `Auto` moves on.
Ray tracing and multiview stay on Vulkan, so the device reports `NoTraceReason` as `ray tracing runs on Vulkan only` and no multiview.

`Make` makes the swapchain too, before it returns, so a window Direct3D 12 can't draw to fails start-up the same way.
The swapchain is flip model, `FLIP_DISCARD`, with an image per frame in flight.
Flip model doesn't allow sRGB images, so the images are `B8G8R8A8_UNORM` and drawing goes through `B8G8R8A8_UNORM_SRGB` render target views, which gives the same picture as Vulkan's.
It's made with `ALLOW_TEARING` when the display allows it, and a present tears only when vsync is off.
`Configure` with a zero size, as a minimised window gives, keeps the images it has.
Fullscreen stays the borderless window Super makes: `exclusive` is ignored, and `MakeWindowAssociation` turns off Alt+Enter so DXGI never switches to its own exclusive mode.
A capture copies the image into a readback buffer, whose rows are padded to 256 bytes, and `GpuFormats.ToRgba` turns its BGRA bytes to RGBA as on Vulkan.

`D3D12Queue` is one direct queue with one fence that counts up with each submit.
Each frame slot keeps the fence value its last frame signalled, so `WaitFrame` waits for exactly that frame, and records into its own command allocator, which `D3D12Lists` holds with the lists.
`D3D12Player` plays a `CommandList`'s words into the native list.
It plays render passes, compute passes, pipelines, bind groups, constants, vertex and index buffers, viewports, scissors, draws, indexed draws, indirect draws and dispatches, buffer copies and clears, copies between textures and from a texture into a buffer, and timestamps; `D3D12Draws` holds the drawing half.
`GpuInfo.Backend` says which backend made the device, and the stats panel shows it after the GPU's name.

### Resources and states

`D3D12Resources` holds what the device makes: buffers, textures, views, samplers and query sets, each in its own `IdTable`.
Every resource is a committed resource, one heap each.
A buffer the CPU writes lives in an upload heap and one it reads in a readback heap, both mapped for their whole life; every other buffer lives in the GPU's own memory.
An upload heap can't hold a buffer shaders write, so a storage buffer the CPU writes, such as the frame's lights, is only ever read, and its bind groups get no written view of it.
A buffer is in one state at a time, so a dispatch that binds one buffer under two names, one `readonly` and one written, throws an `ArgumentException`: Direct3D 12 can't hold a buffer to be read and written at once, where Vulkan allows the pair.
A uniform buffer's size is rounded up to 256 bytes, as Direct3D 12 binds constant buffers in 256-byte steps.
`BufferRules` checks what is made, written and read with the same messages on Vulkan and Direct3D 12, `MappedBuffers` keeps the buffers the CPU writes in place, and `BufferReads` the reads asked for, keyed by a `VkFence` on Vulkan and a fence value on Direct3D 12.

A depth texture is `R32_TYPELESS`, so it can be both a `D32_FLOAT` depth target and a `R32_FLOAT` texture shaders sample.
A texture has one resting state, which it's in between commands: depth read for depth, unordered access for storage that's neither sampled nor drawn to, and shader resource for the rest.
That is where Vulkan's backend puts the same textures, in `General` or ready to sample.
A command that needs another state moves the subresources it touches there and back within the command.
A draw or dispatch lends images instead: a storage image it writes moves to unordered access, and a texture resting in unordered access that it samples moves to shader resource, of every mip and layer the view covers.
`D3D12Lending` tracks the state of each subresource of a texture it lent, in an array the texture keeps, so a lend moves only what isn't there yet and a run of draws sampling the same texture moves it once.
A texture sampled where it would rest as unordered access stays lent until a command needs it otherwise: a pass that draws to it, a copy, or a dispatch that writes it.
A storage image a draw writes, of a texture that rests ready to sample, goes back as soon as the draw is made, since the material table may sample it.
Whatever is still lent goes back when the play ends, so every texture is at rest between lists, and the barriers of a lend or a return go in one `ResourceBarrier` call.
Vulkan's `General` layout lets shaders sample such a texture where it rests, and Direct3D 12 doesn't.
The debug layer alone doesn't see a texture sampled in the wrong state; GPU-based validation does, and found the one that made Forest's picture differ from Vulkan's.
Buffers start and end each list in the common state: a list moves each buffer it uses into the state a command needs, and every one back to common when it closes.
`D3D12Views` makes a view's descriptors when the view is made, in CPU-only heaps of 256: a render target or depth view for a texture drawn to, a shader resource view of the same kind as Vulkan's view of it, and an unordered access view for storage.

`D3D12Writes` is an upload ring of 4 MB pages.
Pages no write has used for 300 submits go back to the device, one a submit, but for two that stay for small steady writes (`D3D12Writes.Trim`).
`WriteBuffer` and `WriteTexture` copy the bytes into a page at once, and the copies into place are recorded into a list of their own that runs ahead of the next submit, in the order they were asked for.
A texture's rows are 256 bytes apart in the page, at an offset that's a multiple of 512, as Direct3D 12 copies them.
A page is used again once the fence passes the last submit that read it.
Its writes aren't tied to a fence value until a list records them, since a `WaitIdle` in between signals the fence without a submit, and would free a page whose copies haven't run.
`SubmitNow` in the middle of a frame holds the reads the frame asked for, `BufferReads.Hold`, so they wait for the frame's own submit, which copies into their buffers, and not for the one-off one.
A copy from a texture into a buffer keeps the rows `bytesPerRow` apart, as WebGPU does, so `bytesPerRow` must be a multiple of 256 unless the copy is one row.
A query set is a timestamp query heap that's resolved into a readback buffer as each timestamp is written, and the ticks are turned into nanoseconds with the queue's timestamp frequency.

With `EnableValidation`, `D3D12Validation` registers a callback with `ID3D12InfoQueue1`, which counts and prints every warning, error and corruption the debug layer raises, as Vulkan's validation does.
A clear to a colour other than the one the target was made with is left out, since a pass clears to whatever it asks for.
`ID3D12InfoQueue1` came with Windows 11, so an older Windows prints a note and counts nothing.
`GpuDevice.Health` is how a backend reports such things: `ValidationErrors`, which `Renderer.ValidationErrors` and `--validate` read, and `Memory`, the GPU memory's use and budget for the stats panel, which Direct3D 12 reads from DXGI's `QueryVideoMemoryInfo`.
The debug layer stays on for the rest of the process once it's on, and a Vulkan swapchain made after it can lose its device on present, so the GPU tests that turn it on run in a collection of their own, last.
`RendererOptions.CheckOnGpu`, which only tests set, turns on GPU-based validation with the debug layer, which checks the state of each texture and buffer shaders reach; it's the process's too, so those tests turn it on and never off.
They leave it off on WARP on ARM64, whose pixel JIT crashes with it on, so the Windows on ARM job checks on the CPU only.
`BackendPictureGpuTests` draws whole examples on each backend in a child process of its own, both at once, which keeps the debug layer out of the test process, and checks the pictures match.
Its shots pass `--probe-frames 128`, since waiting for every light probe took most of the test's time and the backends match as closely without it.

Not yet:

- Shaders made from SPIR-V the build didn't also compile to DXIL, such as a game's material graphs made at run time.
- Shader hot reload, which writes only the `.spv`, so a reloaded shader keeps its old `.dxil`.
- More than one material table on a device, since the table's runs in both heaps belong to the device.
- Pipeline overrides, Vulkan's specialization constants, which are ignored, so every shader keeps the defaults its cuts declare.
- Moving a storage image only once for a run of draws that write it, when its texture rests ready to sample; each moves it and back, a barrier pair per subresource.
- A storage buffer the CPU writes that a shader also writes, since it lives in an upload heap.
  Placed copies need one, the instance buffer, so `FrameStages` makes `PlacedCopies` on Vulkan only.
- View instancing, Direct3D 12's multiview, so light probes capture one face a pass and copy each face into its layer, which makes about three times Vulkan's draws and leaves Shapes and Forest at 2.5 to 3.5 times its CPU time a frame (about 2.5 ms against 0.7 to 1 ms).
- Counting the GPU memory the renderer allocates, `RendererStats.GpuMemoryBytes`, which comes from Vulkan's allocator, so the stats panel shows 0 of 0 MB; the budget from DXGI is there.
- Null views of kinds other than 2D textures and 2D texture arrays, for a binding a group leaves empty.
- Copies between volumes, and copies from a texture into a buffer at offsets that aren't multiples of 512.
- Checking that uniform offsets are multiples of 256.
- Falling back to Vulkan after the debug layer is on, since the Vulkan swapchain can then lose its device.

### Drawing

`D3D12Heaps` keeps the two descriptor heaps shaders see: one of 65,536 buffer and image views and one of 2,048 samplers, which `D3D12SamplerHeap` holds.
`D3D12Slots` writes views into the slots of the first.
Every command list binds both as it opens, and they're never changed.
A run allocator hands out runs of slots, first fit, and joins a run given back to the free ones beside it.

A group layout, `D3D12GroupLayout`, places each binding in two runs: buffer and image views, and samplers.
A storage buffer or image has its views twice, read and written, so one bind group fits both a pipeline that reads it and one that writes it.
A bind group is one run in each heap, written when it's made, from the views `D3D12Views` made in its CPU-only heaps.
A binding nothing is bound to gets a null view of its kind, and an empty sampler slot the nearest, clamped sampler.
Bind groups that hold the same samplers share one run of them, as the sampler heap is small.
That makes one sampler a slot rather than one a sampler kind, as the spec first had it: the texture table's 1,280 slots take 1,280 of the 2,048, which leaves room, and sharing runs keeps the rest from filling.
`GroupRules` checks bind groups and lent layouts with the same messages on Vulkan and Direct3D 12.
A lent entry with a count of 0, an array without a size such as the material table's, fills a shader's array without a size, or one sized 1, which a shader that never reads the array declares; a sized array of more is refused.

Each pipeline makes its own root signature from what its shaders declare, `D3D12Signature`:

- Each group is two descriptor tables, its views and its samplers, left out when it has none.
  A storage binding's range points at its written half when one of the shaders writes it.
- Each array without a size the shaders read, such as the texture table, the material's texture arrays or the particles' textures, is a table of its own.
  The layout files give these arrays no count, so they're found in the DXIL's pipeline state validation part, `PSV0`, as resources whose upper bound is unbounded.
- The constants are root constants at `register(b0, space15)`.
- A vertex shader's first vertex and instance are two root constants at `register(b1, space15)`, which spirv-cross adds to `SV_VertexID` and `SV_InstanceID`, since Direct3D 12 starts both at zero where Vulkan starts them at the draw's first.
- A root signature is at most 64 words, a table costing one and a constant one, and a pipeline over that throws.

`PSV0` also says which bindings a shader writes, which picks the written half of a storage binding and moves its buffer to unordered access at the draw.
A pipeline works out once whether its shaders write a binding and keeps the answer, since every draw asks for each binding it binds.
A pipeline's groups come from the shaders' layout files, or from the layouts it's lent, checked as on Vulkan.

`SetPipeline` and `SetBindGroup` only note what's asked, and the tables, constants and vertex buffers are set at the next draw, so groups can be set before or after the pipeline.
A compute pipeline's root signature is made the same way, and a dispatch sets its tables and constants through the compute root.
Each dispatch ends with a UAV barrier on everything, so the next dispatch, draw or copy sees what it wrote, as the Vulkan backend's barrier after each dispatch gives.
An indirect draw goes through `ExecuteIndirect` with a command signature made for the pipeline the first time it's asked for.
spirv-cross adds the first vertex and instance to the indices from root constants, which a plain indirect draw doesn't set, so `D3D12Indirect` copies each draw's arguments into a scratch buffer behind those constants, which the command signature sets from there.
Each command allocator has its own scratch buffer, since one frame's list records while the last frame still reads its own; a buffer that runs out is kept until its allocator opens again.
At that draw each bound group's buffers move to the state its shaders use them in: unordered access where one writes them, and the read states otherwise.
An array without a size reads a run that holds nothing yet, so shaders that declare one read zeros until the material table fills it.

`D3D12MaterialTable` is the material table, as `BindlessSet` is on Vulkan, and `D3D12Start` hands it to the renderer as the `GpuStart`'s `CreateMaterialTable`.
Its textures are the runs beside the heaps' defaults, `D3D12Heaps.Table` and `Arrays`, of 1,024 and 256 slots in each heap.
Writing a slot copies the texture's view into the view run and writes the sampler its `SamplerKind` picks into the same slot of the sampler run.
So a slot reads with its own sampler, repeating, clamped or nearest, as each slot does on Vulkan, and a nearest texture added with clamped edges reads nearest and clamped.
The table's group, which the passes bind as on Vulkan, holds only the materials' buffer; its layout gives the two arrays no count, as they're the root signature's own tables.
A lent entry of no count holds any number, so a shader that never reads the texture arrays, which glslc then sizes 1, still fits it.

A render pass moves its colour targets to render target and its depth to depth write, and `EndPass` moves them back to their resting state.
Read-only depth must load, as on Vulkan, and is drawn through a read-only depth view while it stays in its resting depth-read state, so the pass can sample it too.
A pass sets a viewport and scissor that cover its first target, and `SetViewport` and `SetScissor` change them within the pass.
Frames need nothing of their own: the queue keeps a fence value for each slot, and `D3D12Lists` a command allocator for each.

### Shaders for Direct3D 12

`src/Shaders.targets` builds every desktop shader a second time for Direct3D 12, on Windows or wherever `SuperD3D12Shaders` is true.
Each shader is compiled by glslc with `SUPER_D3D12` defined, many to a run, turned into HLSL by `spirv-cross --hlsl --shader-model 60`, and compiled by `dxc` for shader model 6.0 into `name.ext.dxil` beside `name.ext.spv`.
The pass runs the shaders in parallel, rebuilds [only the shaders that changed](#which-shaders-are-built-again), and covers a game's own shaders and the surface builds too.
The work files, the SPIR-V and HLSL, stay in `obj/shaders/d3d12`.
A missing tool stops the build with `Building Direct3D 12 shaders needs dxc from the Vulkan SDK; install it or set SuperD3D12Shaders=false.`
The NuGet package carries the `.dxil`, and the release packs with `SuperRequireD3D12Shaders`, which fails a package without them.

spirv-cross keeps each binding's numbers, so set N binding M becomes `register(xM, spaceN)`, and Rendition's sets keep their meaning.
Three things move under `SUPER_D3D12`:

- The constants, push constants on Vulkan, are a constant buffer at `register(b0, space15)`, which the root signature fills as root constants.
- The texture table is in space 16, and the material's texture arrays in space 17, through `texture_table.glsl`.
  An unbounded array in Direct3D 12 covers every register after its own, so it can't share a space with the group's other bindings.
  Each is a texture array at register 0 and a sampler array at register 1, and `TABLE_TEXTURE(slot)` and `TABLE_ARRAY(slot)` pair a slot's texture with its sampler, where Vulkan reads one combined image sampler.
  The particles' textures are the texture table there too, as the renderer writes them into it.
- Vertex shaders are built with `--flip-vert-y`, since Direct3D's clip space has y pointing up.
- Vertex shaders read the draw's first vertex and instance from `register(b1, space15)`, through spirv-cross's `--hlsl-support-nonzero-basevertex-baseinstance`.

Direct3D 12 links a pixel shader's inputs to the vertex shader's outputs by register, and packs both in the order they're declared, so a fragment shader that leaves out an output its vertex shader writes ahead of the ones it reads reads the wrong registers, and the pipeline fails.
So a fragment shader declares every output of its vertex shader up to the last one it reads, the unread ones under `SUPER_D3D12`, as `transparent.frag` does for `gbuffer.vert`'s, and as `ao.frag`, `ao_blur.frag`, `ao_temporal.frag` and `reflections.frag` do for `fullscreen.vert`'s uv.
The Direct3D 12 pass builds without glslc's `-O`, which drops inputs that are declared and never read; dxc optimizes the code anyway.
A surface shader includes `surface.glsl`, or `transparent_surface.glsl` for a blended one, which declare all of them.

A Direct3D 12 shader resource view's kind must match the shader's declaration, where Vulkan lets a one-layer array view feed a 2D sampler.
A view of one face of a cube is a 2D array of one layer, since a plain 2D view can't pick a layer, so `mip_down.frag` declares its source as a `sampler2DArray` under `SUPER_D3D12`.
`D3D12Views` makes each plain 2D view an array descriptor of its one layer too, and a bind group writes that one for a binding whose `PSV0` dimension says the shader reads an array.
Cube captures draw one face a pass on Direct3D 12, as multiview runs on Vulkan only.

The shaders that need ray queries or multiview, `bake_*`, `probe_trace.comp`, `trace_debug.comp` and `probe_capture.vert`, are `VulkanOnlyShader` in `Rendition.csproj` and get no `.dxil`; the build lists them in `shaders\Rendition.vulkan-only`.
The Vulkan SDK's dxc signs what it compiles with its own validator, so the shaders load outside Windows' developer mode without `dxil.dll`.

`D3D12Gpu.CreateShader(name)` reads `name.dxil` and the shader's `name.layout.spv` from the game's `shaders` folder through `D3D12Shaders`.
A missing file throws a `GpuStartException`, `tonemap.frag.dxil is missing; rebuild the game with the Vulkan SDK's dxc.`, and a file that isn't a DXIL container throws `InvalidDataException`.
`CreateShader(code, stage, name)` takes a vertex or fragment shader's DXIL and reads its layout from `name.layout.spv` in the same folder.
A surface shader's other builds, `name.surface.channels.vert`, `name.surface.shadow.vert`, `name.mirror.frag` and `name.shadow.frag`, get a layout each too.
Given SPIR-V, it loads the DXIL the build wrote beside it, `name.dxil`, so the renderer's loaders, which read the `.spv`, work on both backends unchanged.
SPIR-V without a `name.dxil` throws `NotSupportedException`, `'terrain.frag' is SPIR-V, which Direct3D 12 can't run, and the shaders folder has no DXIL built from it; give it the shader's DXIL.`, and so does code without a name or a layout.
Direct3D 12 checks a shader only when a pipeline is built of it, so until then the code is only kept.

A pipeline's state object is built by `BackgroundBuilds`, as on Vulkan, while its root signature is made at once, since a bad layout is the caller's mistake and should throw there.
`D3D12Pipeline.State` waits for the build or runs it, and throws what the driver refused, so a bad shader is reported when it is first drawn with.
Destroying a pipeline drops or waits for its build before the root signature goes, which the build reads.

## GPU priority

When `RendererOptions.GpuPriority` is `High`, `VulkanContext` raises the process's GPU scheduling
class on Windows with `D3DKMTSetProcessSchedulingPriorityClass`, in `GpuProcessPriority`, which
needs no rights. `VulkanDevice` then makes its one queue at high global priority where the driver
lists the extension. A driver may refuse that with `VK_ERROR_NOT_PERMITTED` or
`VK_ERROR_INITIALIZATION_FAILED`, so the device is made again without it.

## GPU layer

The renderer draws through a small GPU layer in `src/Rendition/Gpu`, shaped like WebGPU, so Direct3D 12 and a browser backend can stand in for Vulkan.
A few things that only Vulkan does, such as ray tracing, baking and FSR, stay outside it.

Everything the layer makes is an id, a small struct around an int where 0 means none, so the
browser backend can hand ids to JavaScript as they are. `GpuDevice` makes samplers, shaders,
render pipelines and bind groups. Drawing is recorded into a `CommandList`, an int array kept
between frames, and a backend plays it. Push constants are `SetConstants`, which Vulkan plays as
push constants and WebGPU will play through a uniform ring. It takes a byte offset, a whole
number of words, so a pass can set the constants after the draw constants without writing them
again; the words are the offset, the byte count, then the bytes.

The device's `Queue` runs the frames and the work between them, as WebGPU's `device.queue` does. `WaitFrame`, `BeginFrame` and
`SubmitFrame` wait for a frame slot, hand out the command list it records into, and submit it to
draw into the image the surface acquired; on Vulkan they go to `VulkanFrames`. `SubmitNow` records
work outside a frame, such as the sky drawn at load, and submits it at once, after the writes made
before it and before anything submitted later. Vulkan waits for it too, which ends the reads it
asked for; the browser can't wait, so code that reads back what it made must not count on that.
`WaitIdle` waits for everything, before what the GPU uses is remade.
Once `Renderer.Dispose` has begun, Vulkan's `WaitIdle` (`GpuWaits.Closing`) takes a lost device as idle, since it runs nothing more.
So a game that lost the device frees what it can on the way out and reports only the error that lost it, not a second one from closing.
`Abilities` says what a backend
can do that another might not: trace rays (with `NoTraceReason` when it can't), draw with multiview,
and keep every material in one table (`MaterialTable`, which only Vulkan's bindless descriptors
allow), and `HalfFloatPairs`, the format compute keeps two half floats a texel in, if any.
`Info.NoWireframeReason` says why a pipeline can't draw triangles as lines, which WebGPU never can, and `WebPipelines` throws when asked to.
`LightTargetFormat` is the format a colour target of light without alpha is drawn into: `Rg11b10Ufloat`, or `Rgba16Float` on WebGPU without `rg11b10ufloat-renderable`.
The page asks WebGPU for an optional feature only where the adapter has it, and `WebGpu` sets the ability from `hasFeature`, so the renderer does without rather than refusing to start.
`texture-compression-bc` is optional too, but has no ability, since the web layer hides it (see "Writing textures").
The page's lists are in "Browsers that can play it" in [web.md](../web.md). `Abilities.Info` is the GPU's name,
kind and memory. `Flush` runs every waiting write now and waits for it, and `DropWrites` drops the waiting writes of
a texture or buffer about to go.

The renderer builds on `SceneStores.Gpu`, a `GpuDevice`. The work only Vulkan does, baking, tracing, FSR, the
GPU's waits and live shader reload, goes through `SceneStores.Vulkan`, a `VulkanParts`,
which is null on any other backend. `VulkanFenceTests` keeps it that way: outside the files listed as Vulkan-only,
only `SceneStores.cs` and `VulkanParts.cs` may name `VulkanGpu` or `VulkanContext`, and the Vulkan-only files reach
the context by casting the device and asking its `Bridge.Context`. A mesh's Vulkan buffers, for tracing, come from
the `MeshBuffers` extensions.

The renderer can run on a device made outside it, which is how the browser's WebGPU device reaches
it. `RendererSurface.On` takes a `GpuStart`: the device, a function that makes the surface, and the
largest image side. `SceneStores` then makes no `VulkanParts` and no `RayTracing`, so what only
Vulkan does is left out. Nothing is baked: `RendererBaking.Background` is null, `AutoBake` is
ignored, `Progress` stays null and `Bake` and `BakeChunk` throw. Bakes are still read and drawn,
since `ChunkBakePool` makes its pages on any device. `FrameTargets.Fsr` is null and TAA draws
instead. The probe test hooks need Vulkan and are only made when a test asks for them.

The `ResourceTable` keeps its slots, defaults and materials' buffer the same way on every device.
Where the device has a material table, an `IMaterialTable`, it writes each slot into it with a `SamplerKind`: repeating, clamped or nearest.
That is a `BindlessSet` on Vulkan, the descriptor set shaders index directly, and a `D3D12MaterialTable` on Direct3D 12.
`GroupFor` hands the table's one group to every pipeline, and the passes test `ResourceTable.Table` to pick the table or a group per material.
A device made outside `SceneStores` gives its table through `GpuStart.CreateMaterialTable`, which the browser's leaves null.
Without one, as on the web, `GroupFor(pipeline, group)` makes a
bind group by name for each pipeline and group, once, with the materials' buffer as `Materials`,
white in the colour slots, flat in the normal slots and the white array in the array slots. A
pipeline only gets the names its shaders declare. `NoVulkanTests` runs the renderer on a
`CountingGpu`, which draws nothing and keeps the words of the last frame, and checks the frames
reach the surface with their draws.

A bind group is filled by name. `CreateShader` reads the shader's `<name>.layout.spv`, which
keeps the names the optimized `.spv` loses, and `ShaderLayout` finds each binding's group,
number and kind in it. A name the shaders lack, or one in another group, throws with the
shader's name in the message. `VulkanGpu` lays out each group's descriptor set from what the
shaders declare, with the stages that declare each binding, and gives each bind group a pool
of its own sized to it, so destroying a group frees it at once.

`VulkanPlayer` plays a list into the frame's command buffer. Images rest in
`ShaderReadOnlyOptimal` between passes, as the renderer's other passes leave them, so a render
pass moves its targets to `ColorAttachmentOptimal` as it begins (from `Undefined` unless it
loads them) and back as it ends, and every image in a bind group is already readable. Both
moves wait for, and make the image ready for, compute shaders as well as fragment shaders,
since the exposure meter and paint's filter read the picture from compute. The
viewport and render area are the first target's size, or the depth target's in a pass that
draws depth alone, as a shadow map does. Bind groups are bound at the next draw,
so they can be set before or after the pipeline, as in WebGPU. On the web `WebWords` sends a
draw's groups only when the pass, the pipeline or a group has changed since the last draw, since
most draws change only the constants. `WebPipelines` finds the WebGPU bind group made for a
pipeline's group by one `long` key, since an AOT build looks up a tuple key through slow shared
generic code. `gpu.js` keeps one constants layout per kind of pipeline and sets the constants'
group again only when they changed. A writable depth target moves
to `DepthAttachmentOptimal` as the pass begins (from `Undefined` unless it loads) and back to
`ShaderReadOnlyOptimal` as it ends, waiting for and readying the depth tests as well as the
shaders. A read-only depth target must load, moves to `DepthReadOnlyOptimal` instead, so shaders
may sample it in the same pass, and stores nothing. A held one is left in that layout by its
caller. A pass that loads a held target begins with a barrier from
drawn colour and depth, since no move orders it after the pass that drew there. A view of
several layers draws them all at once with multiview: the pass's view mask has a bit for each
of its targets' layers, and they must all have the same count. `GpuDevice.Abilities.Multiview` says
whether the device can; without it a pass over such a view throws, so the reflection captures
make a view a layer and draw a pass a face, as WebGPU must, and the light probes draw every face
into one atlas with a viewport each and copy them into their layers. `RendererOptions.DisableMultiview` turns it
off on Vulkan, for the tests.
The list has no debug labels.

### Adopting what the layer didn't make

`VulkanGpu.Bridge.Adopt` takes an image view, a buffer or a descriptor set made outside the layer and gives it an id.
A raw set layout is adopted the same way, as a `GroupLayoutId`, so a pipeline whose group binds a hand-written set is given that set's layout, since a layout built from the shader wouldn't match it.
A view only shaders read can be adopted without its image, and drawing to one throws.
`Release` lets go of an adopted view.
Adopting the same descriptor set again gives the same id, so a pass can adopt a set it writes by hand every frame without the table growing.
`Bridge.HandleOf` goes the other way, from a group to its raw set, for the ray-traced passes that still bind raw sets.
`Bridge.Play` plays a list into a Vulkan command buffer.

### Fullscreen passes

Every fullscreen pass draws through the layer with `FullscreenPass`.
`TonemapPass`, for one, has its own group, the picture, bloom and the flare, as a bind group made by name on a layout it makes itself, so the group binds to the pipeline of every mix of its parts, and the frame's, the meter's and the grade's groups beside it.
It makes that group again whenever `PostStage.WriteSets` runs, which only happens while the GPU is idle, and draws to Ldr's own id.
Recording and playing it allocates nothing, and the `GpuLayerGpuTests` check that.

Two helpers in `Rendition.Gpu.Vulkan` serve the passes.
`AdoptedTarget` is a held target a pass draws to but doesn't own, such as the window's image, adopted again only when the target is remade.
A render target the layer made needs neither: the pass draws to its `Id` (see "Textures the layer makes" below).
`ImageGroup` is a bind group of layer views, each named as its shader names it, read through the group's sampler or one given per image, and made again whenever its images change.
Depth that glass and particles sample while it is attached read-only is named with `GroupImageUse.Depth`, which sets `ReadOnlyDepth`, so the group samples it in `DepthReadOnlyOptimal`.
A pass drawn several times a frame, such as bloom's nine steps or depth of field's three, records every draw into one `CommandList` and plays it once.

TAA, FSR's two input passes (motion and exposure) and the finish draw this way too.
The anti-aliased image rests ready to sample after TAA, so the history copy reads it from `ShaderReadOnlyOptimal` as it does the lit image.
The finish draws into the window's image,
which the layer must not move, because the marks and the overlay draw into it after and
the surface then moves it to present or copies it out. So `VulkanSurface` adopts each
swapchain image as a `Held` `AdoptedView` (`AdoptedTarget.ForHeld`), one `AdoptedTarget` per
image, and the player leaves a held target's layout to its caller, colour or depth:
The finish calls the surface's `Begin` and `End` on its command list: `VulkanSurface.Begin` moves it to
`ColorAttachmentOptimal` before the pass and `End` on after the overlay, and a WebGPU surface needs neither.
The window's format is a `GpuFormat`: `Swapchain.Formats` lists the ones it can pick, in the order it wants them,
`Bgra8UnormSrgb` then `Rgba8UnormSrgb`, and `Swapchain.Pick` takes the first the display offers in the sRGB colour
space, mapping each to Vulkan through `VulkanFormats`, the one place formats cross. Both are sRGB because the finish
pass writes linear colour and leaves the encoding to the image. `Bgra8Unorm` is a layer format too, for a browser
canvas, which prefers it, but the window never picks it. A capture reads the image's bytes in its own order, so
`GpuFormats.ToRgba`, which every backend's capture goes through, swaps red and blue only for a BGRA window.

An image's size is a `GpuExtent` too, a width and a height as WebGPU's `GPUExtent3D` gives them for one layer.
`RenderTarget.Extent`, an adopted view's size, the window's size and the passes' targets all carry one, and
`VulkanExtents` turns it into Vulkan's `Extent2D` and back where the two meet: the player's render area, FSR's
context, the swapchain and the bakers' raw targets.

Every target's format is a `GpuFormat` as well. `RenderTarget.Format` holds one, and the constants the passes share,
such as `GBuffer.NormalFormat`, `PictureTargets.HdrFormat` and the bakers'
`BakeGpu.PositionFormat`, name the layer's formats. The ambient occlusion's bounce takes `GpuAbilities.LightTargetFormat` instead, as it depends on the device. A render target is a depth target when its format is
`Depth32Float`. The code that still talks to Vulkan turns them into Vulkan's formats with `VulkanFormats.Of`: the bakers' raw
targets, and the mip and cube views made by hand.

Ambient occlusion, reflections, lighting and the spread of skin and wax draw this way as
well, each to its targets' own ids. The occlusion trace, average and blur, the reflections and the two spread
blurs each read a group of their own made by name. The lighting pass is given the kit's lighting
group layout, because the probe debug view's spheres read that group too, and the material
table's, whose set it adopts. The lighting pass writes Hdr and the scatter in one pass with
two targets, and the downward spread blends back onto Hdr with `LoadOp.Load`. Hdr rests
ready to sample after lighting, so `BlendStage` moves it to `ColorAttachmentOptimal` from
`ShaderReadOnlyOptimal`. The occlusion average rests ready to sample too. `HistoryCopier` copies a frame into
its history with `CommandList.Copy` between two textures, and the layer moves both out of their resting
layouts and back.

The descriptor kit keeps only the layouts several pipelines share: the frame's, the lighting group's and the one-texture layout.

Group layouts are shared as WebGPU's `createBindGroupLayout` shares them.
`GpuDevice.CreateGroupLayout(entries)` makes one from `GroupEntry`s, each a name, a binding, a
`ResourceKind`, a count and the stages that see it, and `CreateBindGroup(layout, binds)` fills a
group of it by name, which any pipeline given that layout binds. A pipeline takes its layouts by
group in `RenderPipelineDescription.Groups` or `ComputePipelineDescription.Groups`, and so do
`FullscreenPass` and `ComputePass` as `layouts`; a default id is laid out from the shaders.
When a pipeline is made, every binding its shaders declare in a given layout's group must
be there, of the same kind and at least as many, or it throws, naming the shader, the binding and
the group. Which stages see an entry isn't checked: `ShaderLayout` lists every binding a shader
declares, and its includes declare bindings it never uses, such as the fog's injection, which
declares the shadow atlas's depth but reads only its compare view. Vulkan's validation reports a
binding used from a stage that can't see it, and the WebGPU backend, whose limits are counted per
stage, reads each binding's visibility from the WGSL (see "Bind groups on the web"). A layout adopted from outside the layer isn't
checked at all, and adopting one the layer made gives back its own id, so it stays checked. A
layout of more than 16 sampled images, all images, is made to be updated after binding, as the
lighting group's 19 need on MoltenVK, and its groups come from pools that allow that.

The descriptor kit's three layouts are made this way, and its samplers are the device's,
asked for by description, so the kit and the layer share one sampler for each description. A
`SamplerDescription` with `Compare` compares depth with `GreaterOrEqual`, for reversed-Z shadow
maps: a point is lit where its depth is at least the map's.

Every image a group binds is a `ViewId`. Owners such as the environment map, the probe volume,
the reflection probes, the colour LUTs and the sky's tables hand out `ViewId`s, not image views. A
group is made only once all its images are known, and `ImageGroup.Make` can take a shared
`GroupLayoutId` in place of a pipeline's group. An image a group reads as depth or stores into is
aliased in the table with that use, so the same view can be sampled by one group and written by
another. A view made outside the layer, such as a baking target or the reflection cube's faces, is
adopted by its owner with no image, so the layer never moves it.
Sets still written by hand get raw handles from `KitHandles.Raw`, for a view or a sampler. Baking stays outside
the layer and reads the sky through `PreparedBakers.Sky`. The artist LUT the grade bakes from is
keyed by its view's id.

#### Groups in place of hand-written sets

A group a pass binds is made whole by an `ImageGroup` whenever one of its images changes, and only while the GPU is idle, as `TargetDescriptors.Write` and the reflection probes' growth are.
The grade's table, the light capture's group that the reflection capture and the mirror share (`LitCaptureGroup`), glass's environment, the particles' images, the lighting pass's textures and the volumetric fog's two groups are made this way.
The kit's samplers are shared: `Shadow` compares the sun's cascades, `Mip` reads
the environment's cubes with the same description as `EnvironmentMap.Sampler`, so the layer, which keeps one sampler per description, hands both the same one, and `Linear` reads the probe atlases,
which rest in `General` and so are bound as `Stored`. Glass, particles and decals have a group for each view, made
again with the rest by `WriteDescriptors`, also when the reflection probes' cube array grows. The mirror's
picture is a view of a layer texture (`MirrorTargets.Id`).

The fog's groups need both its sources and its volumes. `FogGroups` keeps each half as it is
given and makes both groups once it has the two: group i writes injected volume i, reads the
other as history and writes the sum, and binds the fog volumes' buffer i by its block's name.
When the fog is switched off its volumes go, and `Forget` lets go of the groups with them, so a
new source can't name a volume that no longer exists.

Each slot of `FrameSlots` has a frame group of its own, made by name over
the slot's buffers and five things every slot shares: the local lights' shadow atlas, the sky's
projection, the volumetric fog's sum and the clouds' shadow and picture. The scene's lighting hands
each over as it is made (`WriteAtlas`, `WriteSkySh`, `WriteVolumetric`, `WriteClouds`), and no
group is made until all five are known. A WebGPU group can't be changed, so each hand-over makes
every slot's group again, which is safe since they come from `TargetDescriptors.Write`, while the
GPU is idle. A slot's instance buffers grow after its own fence, so `ResetInstances` makes only
that slot's group again.
The cluster lists are a layer buffer.
The probe tracer and the trace debug view bind raw sets, so they take the frame's with `Bridge.HandleOf` and keep `KitHandles.FrameSetLayout`.

Still written by hand: Vulkan's material table (`BindlessSet`), and the ray-traced and baking passes' sets.

`VulkanFenceTests` in `Super.Tests` keeps `Silk.NET.Vulkan` inside the files that stay Vulkan
for good: the layer's Vulkan backend, the context, device and swapchain, ray tracing and its
structures, baking, FSR and the bindless table.
Every other file uses the layer.
The Vulkan-only files reach Vulkan's handles through the bridge: `KitHandles` gives the probe tracer, the trace debug view and the probe test hooks the kit's raw views, samplers and frame set layout, and `ProbeVolumeTraces` records the work the ray-traced probes and the bake do with raw command buffers.
The bakers make their images as a `RawTarget`, and their texel draw turns `SceneDraws.Reading` into Vulkan's vertex input itself.
FSR is AMD's code and stays outside the layer.

Meshes draw through the layer as WebGPU draws them. A `RenderPipelineDescription` gives each
colour target as a `ColorTargetState`, with its format, an optional `BlendState` and the
`ColorWrites` it may change, so a decal can leave alpha alone. `Vertices` lists one
`VertexLayout` per vertex buffer slot, with its stride, whether it steps per instance, and its
attributes' locations, formats and offsets. `Depth` sets the depth format, compare and whether
the pass writes depth, and `Cull` picks the faces to drop. `Lines` draws each triangle's three
edges and nothing inside them, for the wireframe debug view, on Vulkan and Direct3D 12 only (see
`GpuInfo.NoWireframeReason`). Every state is given, so none of
`PipelineFactory`'s own guesses apply. `Overrides` are the shader's specialization constants by
id; with none the shader keeps its own defaults, as WebGPU does, and when there are some they
go on both stages. A list sets vertex and index buffers (32-bit indices only), draws indexed,
and sets a viewport and scissor inside a render pass; until it does, both cover the first
target. Clip space is Vulkan's: y points down and counter-clockwise faces are the front, so
the WebGPU backend flips y and the front face to match. Depth is reversed, cleared to 0 and
tested with `Greater`.

The instanced passes draw this way: the debug lines, the grid overlays, the overlay's quads,
decals, the probe debug view's spheres and the lens flare's quads. Each keeps its instances in
`FrameBuffers`, one buffer the CPU writes for each frame in flight (see "Buffers the CPU writes
every frame"), which the lines grow when a frame draws more than fit. Their own images are bind groups made by name.
The bindless resource table is made outside the layer, so its layout and set are adopted.
Decals draw into the G-buffer's base colour and normals through the targets' own ids, and the normals are copied for them with `CommandList.Copy`.
The probe spheres draw into Hdr and writable depth through the layer's own views.
Particles draw inside glass's pass, in one back-to-front order with it.

Scene draws record into a `CommandList` too. Each `Mesh` adopts its vertex and index buffers
as `VertexBuffer` and `IndexBuffer` and releases them when it's destroyed. `SceneTarget` is
the list and a `MaterialBinding`, which gives the bind group a draw's material reads through as
group 1. `GlobalMaterialBinding` asks the table's `GroupFor` for the draw's pipeline: on Vulkan
that's the one bindless set adopted once, and on any other device a group of the default textures
and the materials' buffer, made by name once for each pipeline (see "GPU layer").

The layer makes the scene's pipelines. Each scene pass keeps a `SceneList`: the groups its
pipelines share, the frame's at 0, the materials' at 1 and one of the pass's own at 2 if it has
one, its `SceneTarget`, and the `PipelineVariants` it made, a culled and a two-sided id, which it
destroys when disposed. `SceneList.Make` makes both from one `RenderPipelineDescription`, or
only the two-sided one when the pass doesn't cull. Surface shaders are compiled at run time, so
the G-buffer makes each one's fragment shader from its bytes with `CreateShader(code, ...)`, and
its solid and depth-drawn variants are the same shader with `CUT_OUTS` (constant 0) turned off in
their `Overrides`, and the depth-drawn one tests `Equal` without writing. Every scene draw sets
`SceneDraws.ConstantsSize` bytes of constants, more than some shaders read, such as the
shadows' or the mirror's, so a list gives that size as the description's `ConstantsSize`, which
sizes the pipeline's constants to at least that; Vulkan would reject a push past them. The
probe captures add 16 bytes for the probe. The layer builds its pipelines through
`PipelineFactory`, so live shader reload still reaches them. The captures' multiview pipeline, which draws two faces at once, is
made by the layer too: `RenderPipelineDescription.Views` says how many layers each draw renders
to, which becomes the pipeline's view mask on Vulkan. WebGPU has no multiview, so without it, as
in the browser, the captures make a face-a-pass pipeline with `Views` of 1. Particles' pipeline is made by the layer too, testing depth with `Always` since a puff
fades near surfaces itself. `PipelineFactory` is otherwise left to baking and tracing.

`PipelineFactory` reads a pipeline's shaders, hands the build to `PipelineStore.Builds` and returns a `LivePipeline` that may not be built yet.
`BackgroundBuild` is that build: `Result` gives the pipeline, making it on the calling thread if no other has started and waiting if one has, so `SetPipeline` never binds an unfinished one.
A build that fails keeps its error, and `Result` throws it with the shaders' names, so a pipeline the driver refuses is reported when it is first drawn with and not when it is made.
A lost device throws `GpuLostException` itself, which the window looks for.
`LivePipeline.Destroy` drops a build that hasn't started and waits for one that is running, so it comes before the pipeline's layout is destroyed.
`PipelineStore.Dispose` ends the threads before it saves the cache, since builds write to it.

The shadows begin and end their passes through the layer, depth alone. The cascades' maps, the
atlas and the light probes' sun map are made by the layer, so it moves each pass's target to
drawing and leaves it ready to sample: each cascade draws into its layer's view, cleared, and the
grass loads it again, and the atlas is loaded so the tiles not drawn again keep their depths.
When no sun casts, or no tile is drawn again, nothing is moved, since they rest ready to sample
from when they were made. The atlas is one pass:
each redrawn tile sets its viewport and scissor and is cleared by drawing `depth_clear.vert`, a
fullscreen triangle at the far plane with compare `Always`, since WebGPU has no way to clear
part of a target. The grass's blades begin their own pass over each of the nearer
cascades, loading it, through `ShadowPass.Cascade`. A pass that loads a held target begins
with a barrier from drawn colour and depth to the attachments' reads and writes, since a held
target gets no moves that would order it after the pass that drew it, and WebGPU orders them.
The mirror begins its pass through the layer
too. Its two layers and its depth are layer textures, and the pass moves just the first mip of
each layer it draws, so two views of one texture are drawn at once, and then `MipDraws` halves
them. Glass and particles begin their pass through the layer over Hdr and
read-only depth, the layer's own views, which it moves to drawing and back, with one list for each run between the copies of the scene, which
`MipDraws` draws between plays. Their layouts differ, so each sets every group it reads through the layer
whenever the kind of draw changes, and glass forgets the pipeline, mesh and materials it had
bound. The G-buffer begins its pass through the layer over its targets' own ids, in
`GBufferTargets`, and the blades and the decals begin theirs over the same targets, keeping what
they hold. The light and reflection probes' captures begin their passes through the layer too,
in `CubeCapture`: one pass for every two faces of a cube with multiview or one a face without, each setting its
pipeline, its frame and lights groups and its probe constants again, since a WebGPU pass begins
with nothing set. The light probes' faces and depth are layer textures, a view a cube or a
face. The reflection capture's cube and its depth are layer textures too, drawn through views from `CubeViews.Of`, so the layer moves them to drawing, round the sky fill and through the mips.

Compute runs through `ComputePass`, which makes a compute pipeline from one shader and can
be given shared group layouts as `FullscreenPass` can. Each `Record` is a compute pass of its own with
one dispatch, the way WebGPU passes are cheap to open. `CommandList.SetBindGroups` sets each
non-zero group at its index, for passes that bind several. Vulkan has no compute pass to
begin, so after every dispatch the player puts one memory barrier from compute writes to
everything that may read them next: compute, vertex and fragment shaders, indirect draws and
transfers. A second dispatch therefore sees what the first wrote, as WebGPU promises, and a
test makes the second read from the far end of the first's buffer so it fails without the
barrier. An image compute writes is adopted with `Storage` set on its `AdoptedView` and rests
in `General` between passes; a group samples it in that layout, and a render pass refuses to
draw to it. Buffers made outside the layer are adopted with `VulkanGpu.Bridge.Adopt(buffer, size)`
and bound with `Bind.Buffer`, and storage images with `Bind.StorageImage`.
`CommandList.ClearBuffer` zeroes part of a buffer, only between passes, as WebGPU allows, and
waits for and is waited on by the same stages as a dispatch.

A compute pass also begins with a barrier, from everything an older pass on the queue may have
done, drawn targets, depth, storage and transfer writes and shader reads, to the compute
shader's reads and writes.
So a compute pass needs no barriers of its own: the exposure meter's histogram and adapt, paint's filter, the grade's bake, the lens flare's visibility taps and the light clusters run this way.
The game's own dispatches run this way too, in `FrameComputeStage`.
It reads each kernel's bindings from its unoptimized build with `ShaderLayout.Load`, binds `outputImage` when the shader declares it, and binds every storage buffer the shader declares from the frame's `FrameShaderBuffer`s by name.
Each frame slot keeps the bind group it made for each dispatch until the kernel, the texture or the buffer handles change; handles are never reused, unlike `BufferId`s, so a new buffer never matches an old group.
`Reload` waits for the device to be idle and drops a reloaded kernel with its groups, so the next frame makes it again from the new `.spv` and `.layout.spv`.
The game's buffers live in `RendererStorageBuffers`: each is a storage buffer the CPU fills with `WriteBuffer`, and a readable one has a second buffer, made with `CpuReads`, that the frame copies it into after its dispatches.
`GpuDevice.Read` asks for that copy's bytes when it is recorded, and `Collect` picks them up at the start of a later frame, so nothing waits for the GPU.
A buffer isn't copied again while its read is on the way, since WebGPU can't copy into a buffer it is mapping.
The opening barrier costs little at one dispatch a pass.

The game can supply up to 256 placed parts per frame, sharing one storage buffer or using several.
A CPU-written `Placing` uses the same 80 bytes as the shader (a matrix and four swim values).
`ShaderBuffer.Prepare` uploads only dirty ranges and clears them after submission.
`PlacedCopies` culls and simplifies copies on the GPU after any game dispatches, so the same path works for CPU and shader writers.
The planner stores each buffer's run by value in a reused list.
`PlacedPlan` makes a job of each placed part seen from each view that can see its ball: the camera and each sun cascade, with the same planes, eye and allowed error as `DetailView` gives the CPU's draws.
A job has a run of its own at the start of the frame's `InstanceBuffer`, as many copies long as the part has, with no lightmap, and a bin for the full mesh and for each of its simpler versions, up to four, and, when the part fades with distance, as many again for its fading copies.
The jobs and each bin's starting arguments, as `VkDrawIndexedIndirectCommand`, are written into buffers of the frame's slot.
After the game's dispatches, three passes run for each storage buffer of placings:
`placed_count.comp` leaves out a copy whose matrix has no size, as an empty slot of simulated particles drawn as models has, tests each copy's ball, the part's scaled by the largest axis of its matrix, against the view's planes and its distance from the camera against the part's fade, and counts it into the bin of the coarsest version within the allowed error, whole or fading, or none;
`placed_offsets.comp` lays a job's bins one after another in its run;
and `placed_write.comp` writes each kept copy into its bin: the matrix, the swim and the share of it the fade keeps, and, for the camera's jobs, from a copy of last frame's placings, where it stood, for motion vectors, unless that copy had no size then.
A fading bin's draw has a dither, so it takes the pipelines that leave pixels out, and each copy dithers by its own share, as `instanceFade` gives it.
Then the placings are copied into that kept buffer for the next frame, and a buffer no placed part used this frame lets its kept copy go.
The G-buffer pass and each cascade draw each bin with one `DrawIndirect(args, offset, indexed: true)`, so the scene's vertex shaders read the copies as any copy's.
A version swaps at once, where a CPU draw cross-fades.
An indirect draw that starts past the first copy needs Vulkan's `drawIndirectFirstInstance`; without it each job keeps every copy whole and is drawn directly over its run.
`PlacedPasses` keeps each slot's bind groups for a buffer and makes them again only when a buffer they bind changes, such as the instance buffer growing.
`GroupImage` says how a group uses each image with a `GroupImageUse`: `Sampled`, `Depth` for
read-only depth, `Stored` for an image that rests in `General` and is sampled there, and
`Written` for a storage image the shader writes. A `Written` view is bound as it is, with no alias. When the
layer made its texture to rest anywhere but `General`, such as a cube a compute shader fills and
later passes sample, the bind group records the view, and each dispatch that sets the group moves
that mip and those layers to `General` before it and back after it, keeping what they hold. So
`CubeShader`, the environment cubes and the reflection probes' blur place no moves of their own. A
view adopted without its image is bound as `General`, and its owner moves it. Paint's half-size picture rests in `General`
from the moment it is made, so the filter writes it and the composite samples it without a
move. The exposure meter's buffer and the flare's are made by the layer, and so are their groups,
which the tonemap, FSR and the flare's draw bind beside their own.

The sky, the clouds and the fog run the same way. `SkyAtmosphere`'s three tables rest in `General`
from the moment they are made, so each table's pass writes it and the next table's samples it
without a move, and the cube shaders' sky-view binding and the clouds read it in `General` too.
`SkySh` binds the sky cube and its buffer, made by the layer, in a group made by name; its test
read, `Project`, copies the projection into a buffer the CPU reads (see "Buffers read back").
`CloudNoise` bakes its three volumes through one pass. The clouds' three passes
each have two groups, one for each history the resolve writes in turn, since a group made from
one pipeline's layout can't be bound to another in WebGPU. A sampler can repeat past the edges
with `SamplerDescription.Address`, which the cloud noise needs. The volumetric fog's
inject and integrate run as two `ComputePass`es, and their own two groups, one for each
injected volume, are made by `FogGroups` from a layout of its own (see "Groups in place of
hand-written sets" above).
A compute pass's opening barrier waits for last frame's fragment reads of the history and the sum, so the fog needs no barrier of its own.

The environment's filters, the reflection probes' blur and sky fill, and the light probes' fold,
blend and invalidate are compute passes too. A sampler can read between mips with
`SamplerDescription.Mipmapped`, which the environment filter and the reflection blur need, and
`ImageGroup.Make` takes buffers too, by their block's name, so the probe passes bind the staging
slots and ids `ProbeVolumeAtlases` makes. The sky fill and the fold read only the sky's sharpest
level, so they use a plain linear sampler.
Two hand-placed barriers stay: `ProbeVolumeTraces.BeginTraces` before `ProbeTracePass`, which records outside the layer and writes the staging slots, and the one before the baker copies the staging slots back.
The ids are written in place, into a buffer of each frame's own, one for each frame in flight, with a blend group for each.
`probe_sample.comp` and the probe test hooks stay on Vulkan, as only tests run them.

That leaves `PipelineFactory.CreateCompute` with the compute passes that stay on Vulkan, each
for a reason. The ray-traced passes, `ProbeTracePass` and `TraceImagePass`, and the baker's
passes (`BakeComputePass`, `BakeFilter`, `TileResolve`) read acceleration structures, which
WebGPU doesn't have, so the browser lights from baked data and the raster probes. The grass
scatter goes through the layer with the blades' draws, as they share one group layout. `VulkanGpu.CreateComputePipeline` calls `CreateCompute` too, so the
layer and the passes that stay make their pipelines the same way.

### Textures the layer makes

`GpuDevice.CreateTexture` makes a texture from a `TextureDescription`: its size, format,
`TextureUsage` (WebGPU's usages: sampled, render target, storage, copy source and destination),
layers, mips and whether it is a cube. There is no sample count, since nothing draws
multisampled. `CreateView` gives a `ViewId` for a range of its mips and layers, sized as its
first mip, and `Destroy(TextureId)` destroys the texture with all its views. Binding or
drawing to one of them afterwards throws only until the id is given out again, since ids are
reused, so a pass reads `target.Id` each frame instead of keeping it. On Vulkan,
`VulkanImages` makes them, and puts each view in the same table as the adopted ones, so a pass
can't tell the two apart.

A render target or storage texture is moved to its resting layout as it is made, with
`SubmitAndWait`, so a pass can sample one nothing has drawn to yet: `ShaderReadOnlyOptimal`, or
`General` when it is storage but neither a render target nor `TextureUsage.Sampled`. `Sampled` is for a
storage texture that shaders mostly sample, such as the reflection probes' cubes, which the blur writes a level of at a
time: it rests ready to sample, and a group that writes it moves it to `General` and back. The wait is its own submit, so depth of
field can still make its layers while a frame is being recorded. Any other texture is only ever
filled by writes, and waiting would stall a game that makes textures during play, so its first
move waits in `VulkanWrites` and rides the next recording, ahead of its writes.
`VulkanGpu.Bridge.ImageOf` and `HandleOf` give Vulkan-only code, such as FSR, the history copies
and raw layout moves, the handles behind an id. A view made with `ViewDescription.Cube` is a
cube view, and needs a texture made as a cube and a whole number of cubes, six layers each. A
cube view of more than six layers is a cube array, as the reflection probes' `ProbeCubes` reads.

A texture made with `TextureDescription.Volume` is a 3D texture whose `Layers` are its slices,
as WebGPU's `3d` dimension is: the volumetric fog's grids, the clouds' noise and the colour
tables (`CellVolume`). Its one view is all of it, so a view that picks slices or asks for an
array or a cube throws. A `TextureWrite`'s `Layer` is the slice it fills, and a `TextureCopy`'s
`FirstLayer` and `Layers` are the slices it copies out. A `CellVolume` made cleared takes its
colour as a `Vector4`, like a pass's `ColorTarget.Clear`, and is cleared by writing that colour
into every slice, since WebGPU can only clear a texture by drawing into it. Its `Texture` can be
copied out of, which is how its test reads the cells back. The volumetric fog's `FogGrid.Result`
is the view of the volume the frame reads.

`Bridge.CreateTexture(description, rests)` makes a texture that rests in a layout other than
its usage gives, and places it at once. The reflection probes' cube array is storage, which the
filter writes, but rests ready to sample, since the frame reads it far more than the filter
writes it, and the light probe atlases rest in `General` when the device can't store into
them. WebGPU has no layouts, so the browser needs no such call.

### Writing textures

`GpuDevice.WriteTexture(id, TextureWrite, bytes)` fills one mip of one layer, or a band of a
single-mip texture's rows from `FirstRow`, as WebGPU's `writeTexture` does. The bytes are copied
into a staging buffer of their own at once, so the caller may reuse them. The copy lands on the
next frame. Each frame slot of `VulkanFrames` (`Bridge.Frames`) has a second command buffer for the
writes, which it submits just before the frame's own in the same `QueueSubmit2`. `Begin` records
the writes into it as the frame begins and `Submit` again once the frame is recorded. Each call records the waiting buffer writes (see "Buffers the layer makes") and then
every waiting move and copy in the order they were asked for, each copy moving its mip and layer
to `TransferDstOptimal` and back, and hands the staging buffers to the frame's retire list. So a
write made while the frame is recorded, such as the environment's uniforms when the sky changes,
lands before any of the frame's commands run, as WebGPU's `writeBuffer` lands before the next
submit. The first call still matters: what the frame records next, such as a mesh's acceleration
structure, may count on the writes made before it. The copy waits only for the vertex, fragment, compute and copy stages before it,
and only those wait for it, so a frame that writes still overlaps the one before it.
`Queue.Flush` runs them now and waits, for code that fills a texture and uses it at once:
`GpuTexture`'s constructors that take `TextureData`, and settling before a bake. It runs only
between frames, since a texture placed by the frame being recorded already counts as placed.
`GpuFormats.BlockRows` and `Size` give a band's row unit and bytes. A copy-destination texture
that is never written, such as the picture's history, is placed the same way, which is fine
because the frame resizes it before it records the copies into it.

On the web, `WebTextures` unpacks block-compressed textures when the device lacks `texture-compression-bc`, as most phones do.
Nothing above the layer knows: the description, the writes and the views still speak of the blocks, and `UnpackedBlocks` says what each becomes.
BC4 becomes `r8unorm`, BC5 `rg8unorm`, BC7 `rgba8unorm`, sRGB or not, and BC6H `rgb9e5ufloat`, which filters everywhere and is half the size of half floats.
BCnEncoder.Net's decoder does the work, 64 rows at a time, so a large texture never has all its unpacked pixels in the page's memory at once.
`UnpackedBlocks.LeftOut` drops the levels with a side over 1024 while a smaller one is left: a view's mips and a write's mip move down by that many, and writes to the dropped levels are checked and ignored.

A second set cooked as ETC2 or ASTC would load faster and take less memory, but isn't made, because:

- ETC2 has no high dynamic range format, and WebGPU has no ASTC one, so BC6H would need unpacking anyway.
- BCnEncoder.Net writes neither, so the cook would need another encoder.
- Every texture would be cooked, stored and published twice.
- The renderer's own images, not the textures, are most of the memory in all but the largest examples.

A bake page let go in the frame its bake was read has its placement dropped too, since the
frame that would record it runs after the page is freed.

### Buffers the layer makes

`GpuDevice.CreateBuffer(BufferDescription)` makes a buffer in the GPU's own memory from a size and
`BufferUsage` flags. It goes into the same table as adopted buffers, so bind groups and the player
find it by id the same way. `Bridge.CreateBuffer(description, extra)` adds Vulkan usage the layer
has no word for, such as being read by an acceleration structure build, and `Bridge.BufferOf`
hands baking and tracing the `GpuBuffer` behind the id. `Destroy(BufferId)` frees it at once, so
the caller waits for the frames that used it, as with textures.

`GpuDevice.WriteBuffer(id, offset, bytes)` works like WebGPU's `writeBuffer`: the bytes go into a
staging buffer of their own at once, and the copy lands at the start of the next frame, ahead of
the texture writes.
The staging buffers come from a `StagingPool`, which takes each one back once the frame that copied out of it has run, so a buffer written every frame doesn't make and free one each time.
Its sizes go up in powers of two from 256 bytes, so a write a little bigger than the last still finds one.
A write over 16 MiB gets a buffer of its own size, freed when it comes back, and the pool keeps no more than 64 MiB unused.
Blocks that waited unused through 600 recordings, about 5 seconds, are freed a few at a time (`StagingPool.Trim`), so what a loading game wrote at once doesn't stay. The buffer must be made with `CopyDestination`, and the offset and length must
be whole 4-byte words that fit, which Vulkan doesn't need but WebGPU does, so a write that would
fail in the browser fails on the desktop too. The copies sit between two barriers. The first
waits for everything that reads or writes buffers in the frames before, so a write into a buffer
the last frame drew from, or a compute shader filled, doesn't land under that work. The second
makes the bytes visible to the same users, shaders that write the buffer next included. Where the
device can trace, they include the acceleration structure build and the trace stages. A second
write into a buffer in the same recording waits for the first, so where the two overlap the later
one lands, as in WebGPU. `Bridge.Writing(id)` says whether a write still waits, and `Queue.DropWrites(id)` drops
the waiting writes of a buffer that is about to go, such as a destroyed mesh's.

A mesh is two such buffers, `Mesh.VertexBuffer` and `Mesh.IndexBuffer`, and its `Dispose`
destroys them, so the meshes are freed before the layer.

The buffers written once, or only now and then, are layer buffers too. The material table's buffer
takes each material through `WriteBuffer`, so `UpdateMaterial` lands before the next frame runs and
a frame already on the GPU keeps the old values. The sky's uniforms are written the same way: a
frame that redraws the sky writes them while it records, and the write goes into the frame's
`Writes` command buffer ahead of the draws (see "Writing textures"). `SubmitNow` draws
the sky outside a frame: on Vulkan it lends the frame's command list to the redraw through `VulkanFrames.RecordInto`, so
the sky records onto a list there as it does in a frame, and `SubmitLikeAFrame` flushes the write and then
submits the draws. The exposure meter's state
starts as a write of zeros, and the grass's blades, indirect arguments and the arguments each frame
starts from are made by the layer, the last filled with a write.

### Buffers the CPU writes every frame

A buffer made with `BufferUsage.CpuWrites` is written in place each frame, as a frame's slot of a
ring: the frame slot's uniforms, bones, local lights, shadow tiles, reflection probes and chunks,
the copies' matrices, last positions and lightmaps (`InstanceBuffer`), the instanced passes' and
particles' vertices (`FrameBuffers`), the grass's uniforms and squares, and the fog volumes.
`GpuDevice.Mapped(id)` hands out the bytes to write, and `MarkWritten(id, offset, length)` says
which bytes were written, in whole 4-byte words that fit, or it throws. The marked bytes are sent
as they stand at the next submit, so marking before writing is fine, as the frame's uniforms do:
they are marked whole every frame, and then filled. On Vulkan the buffer sits in host-visible
memory and the CPU writes the mapping, and on the web the marked ranges go with
`queue.writeBuffer`. With validation on, the CPU writes a copy of its own and only the marked
bytes reach the mapping, as on the web, so a writer that forgets to mark what it wrote shows it on
the desktop too. Both backends keep their marks in a `MarkedRanges`: a mark that starts inside
or just after one of the last four ranges marked in the same buffer grows that range.
That keeps the web from sending a `writeBuffer` call for every copy in every buffer.
`InstanceBuffer.AddCopies` and `AddPlacings` write a batch's copies in one run and
mark each of the three buffers once for it.

`CpuBuffer` holds such a buffer with its device and size: `Write` copies items in and marks them,
and `Items` hands out a span to fill, which the caller marks with `Mark` for what it filled, such
as the bones, which mark only the last frame's bones `Motion.Begin` wrote. The ring slots stay
safe to write because the frame waits on its fence before it writes its slot. The frame slots are
disposed before the layer, since they hold its buffers. Tracing's instance buffers and geometry
tables, the bakes' buffers and their readbacks are still Vulkan buffers.

### Buffers read back

A buffer made with `BufferUsage.CpuReads` is one the CPU reads, and it is made with
`CopyDestination` and nothing else, as WebGPU's `MAP_READ` goes only with `COPY_DST`. Work copies
into it with `CommandList.Copy`, from a buffer or from a `TextureCopy` (a texture's mip, a
rectangle and a run of layers) with `bytesPerRow`, which must be a multiple of 256 for more than
one row, as `copyTextureToBuffer` asks. `GpuDevice.Read(id, bytes)` asks for the bytes as
they are once the frame being recorded has run and returns false; later calls return false until
they are there, then true with the bytes, which ends the read. A copy into the buffer in the frame
that asked is fine, but once that frame is submitted, a copy into it throws until the read ends,
since on the web the buffer is being mapped. Each copy's barrier makes the bytes visible to the
host too.
On Vulkan such a buffer asks for host-cached memory (`GpuBuffer.CreateHostVisible` with `cached`), which is quicker for the CPU to read, and takes the plain kind on a device without it.

Work copies one texture into another with `CommandList.Copy(source, destination)`, two
`TextureCopy`s of the same size, as `copyTextureToTexture` does. On Vulkan both move out of their
resting layouts for the copy and back. Volumes can't be copied this way yet.

On Vulkan the buffer is mapped for its whole life, and `BufferReads` keeps the reads. The frame's
submit calls `Bridge.Submitted(slot, fence)`, which tags the reads asked for with that frame's slot
and fence. A read ends once its fence is signalled, asked without waiting, so it is there as soon
as the GPU is done, like a WebGPU map; or when `Acquire` waits on that slot's fence and calls
`Bridge.Finished(slot)`. A fence is reset only after that wait, so a running read's fence is its
own. Work outside a frame ends its reads with `Bridge.FinishReads()`, which waits for the queue
only when a read is waiting; `SubmitLikeAFrame` calls it.

The environment's flat colours are the frame path's only read. `EnvironmentFlat` copies the
middle of each face of the irradiance and the roughest reflections (`CubeCentres`) into one read
buffer when the environment is redrawn, and takes the means once the read ends. While a read is
out it can't copy, so it owes the copy, and `EnvironmentMap.RecordFrame` makes an owed copy even on
a frame with nothing else to draw, so the flat colours never trail a sky that has settled.
`SkySh.Project`, which only tests use, copies the projection into a read buffer it makes for the
call. Exposure and the lens flare's visibility never reach the CPU, and `ProbeTestHooks` stays on
Vulkan with the traced passes.

Vulkan frees a destroyed texture only once the frames in flight are done, so `TextureAssets`
and the bake pool call `Queue.DropWrites` (through `GpuTexture.DropWrites`) as they mark one
dying, so no later frame copies into it. WebGPU needs no such call: its `destroy` is already
deferred, and drops what was queued for it.

`GpuTexture` holds a layer texture and its whole view, and no Vulkan handles: the bindless
table asks the bridge for the view's handle when it writes a slot.

`RenderTarget` is made this way from a `TextureUsage`, and holds only layer ids:
`Texture`, `Id`, the whole view, and `LayerIds`, one per layer. The
G-buffer's, the occlusion's and the picture's targets, bloom's chain, depth of field's layers,
FSR's inputs, the flare's target and the probes' sun shadow are made through the layer, and
each pass draws to the target's id at the view's own size. The baker's targets are a `RawTarget`
instead, because bakes run on background threads and the layer's tables aren't safe
to share between threads.
`Renderer.Dispose` lets go of the frame's targets before the layer, which
destroys any texture still alive.

### Mips by drawing

WebGPU has no blits, so every mip chain outside baking is drawn instead, by `MipDraws`. It
makes one 2D view of each mip of each layer of a layer texture, and each pass draws a mip with `mip_down.frag`,
which samples the mip above it linearly at the pixel's centre. That weighs the texels exactly
as a linear blit does: at even sizes the sample lands between four texels and averages them,
and at odd sizes it leans the same way the blit does (a 5×3 chain matches the blit within one
step of 8 bits).
A view covers one mip and layer, and a pass moves only those, so one pass draws a mip while
the mip above rests ready to be sampled.
Where the device has multiview, a texture of several layers, such as a cube, gets one view of each mip covering every layer instead, and one pass a mip draws them all with `mip_down_layers.frag`, which reads the layer `gl_ViewIndex` names in the mip above.
A pass a layer cost more than the drawing: Hamlet's sky took 2.5 ms a frame at Low on an M4 with 84 passes, and 1.0 ms with 14.
Given a view to copy from,
`MipDraws` first draws that into the first mip with a nearest sampler, which keeps every texel,
as the glass copy of HDR does from Hdr's own view. The glass copy, the environment cubes, the
reflection capture and the mirror are all layer textures, and the layer leaves their sharpest mip ready to sample after the
pass or dispatch that wrote it.

`CreateSampler` hands back the sampler it made before for the same description. The layer has
no way to destroy a sampler, and the glass copy's `MipDraws` is made again each resize.

### Timestamps

`GpuTimer` marks the passes with `CommandList.WriteTimestamp` into a query set from
`CreateQuerySet`, one set per frame slot, and reads them with `Read` in nanoseconds
once that frame's fence is done. A mark goes on the frame's command list, the one `Begin` was given, between
passes; a `WriteTimestamp` recorded inside a layer pass throws, and one played
inside a raw Vulkan render pass is a validation error, since resetting a query isn't allowed
there. A frame that left a mark out isn't read, since that query still holds an older frame's
time. WebGPU writes timestamps only at the
beginning or end of a pass, through `timestampWrites`, so a browser timer would write a mark
as the next pass's beginning, or the last pass's end when none follows, and several marks with
no pass between them would read the same time.
That is the right time, since a skipped pass records nothing between its marks.
The web times nothing for now (see "Bind groups on the web"). On Vulkan the player resets the one query just
before writing it, so lists need no reset command. The set remembers which queries were ever
written, since Vulkan can't read one that was never reset, and `Read` is false until
all of them were. Ticks become nanoseconds in `decimal`, as ticks since the GPU started can
pass the 53 bits a `double` holds exactly. `CreateQuerySet` gives no set (an id of 0) where the
GPU can't time both drawing and compute, which is what `GpuTimer.IsSupported` reads.

WebGPU has no pipeline statistics, so `GpuWorkCounter` stays on Vulkan: the timer still
begins and ends its queries at the same marks, on the frame's command list, whose command buffer it asks `Native` for,
and a browser timer could give pass times but no shader counts. The background bake's own timer has no counter, so it
marks any list.

### Presenting

What the frame is drawn into is a `GpuSurface`: its format and size, `Configure` to make it
again at a new size or vsync, `Acquire`, which gives this frame's image as a view or false when
the surface is out of date, and `Present`, false when it must be configured again. A game names
the surface with the public `RendererSurface`, a GLFW window or `Headless`, and
`WindowSurfaces` makes the Vulkan surface for it, so `RendererOptions` has no Vulkan types.
Rendition takes Silk.NET.GLFW for that, since GLFW makes a window's surface.

`VulkanSurface` is the Vulkan one. It keeps one acquire semaphore per frame slot, a
`HeldSwapchain` (the swapchain and its adopted images, made again together) and a
`SurfaceReadback` (the captures copied but not yet read), and adds what only Vulkan needs: the semaphores the frame's submit
waits on and signals, and `Begin` and `End`, which move the image into drawing and on to
present. A browser canvas has no swapchain, no acquire semaphore and no present call: the
page takes the canvas's texture each frame and the browser shows it.

A capture is a request the surface completes later, because the browser reads a texture back
with `mapAsync`, which finishes on a later turn of its loop. `RequestCapture` gives a
`FrameCapture`; the next frame's `End` copies its image into a buffer the CPU can read and tags
the capture with that frame slot. When a later frame waits on that slot's fence,
`FramePresenter` calls `Collect`, which turns the BGRA bytes to RGBA, opaque, and makes the
capture ready. `Renderer.Capture` is the same request, then `WaitIdle` and `Collect`. If the
window changed size during that frame, so nothing was drawn, it throws.

### Which shaders are built again

Every pass in `src/Shaders.targets` starts with the `FindStaleShaders` task, which picks the shaders to build.
A shader's key is a hash of its text, the text of every include it reaches, the pass's tools and flags, and `Shaders.targets` itself.
Each pass keeps the keys of what it built in `obj/shaders`, such as `desktop.keys`, `web.keys` and `d3d12.keys`, and builds the shaders whose key changed or whose output is missing.
So a changed `probes.glsl` builds the few shaders that use it, a changed `common.glsl` builds about half of them, and a file that git wrote again with the same text builds none.
The task follows every `#include` without reading the `#if` around it, so a shader can be built when it didn't need to be, but never the other way round.
When a shader fails, its key is gone, so every build reports it until it's fixed.
A build at normal verbosity says how much it did, such as `desktop.keys: building 8 of 102 shaders.`

A shader with the same key but a newer source still gets a new date on its output.
[Live reload](hot-reload.md) writes compiled shaders straight into the program's folder, and after an undone edit the build has to copy its own over them, which it only does when they're newer.

The keys don't cover the tools' own versions, only where they are.
Delete `obj/shaders` after updating naga, or the Vulkan SDK in place.

### Shaders for the web

The browser runs WGSL, so the same GLSL shaders are built a second time for it. `src/Shaders.targets`
compiles each one with `glslc` for Vulkan 1.1 with `SUPER_WEB` defined, splits its combined image
samplers with `spirv-opt --split-combined-image-sampler`, as WGSL keeps textures and samplers
apart, optimizes it with `-O` in the same run, numbers the bindings, and turns the SPIR-V into WGSL with
naga. The numbering is the same in every shader, so two stages of one pipeline agree: binding n
becomes 2n, and a sampler split from it 2n + 1.
glslc's `--resolve-binding-conflicts` isn't used, because it numbers each shader on its own, so two stages of one pipeline could give different bindings the same number in one group.
The `.wgsl` files land in `obj/shaders/web`. Every fragment shader starts with `diagnostic(off, derivative_uniformity);`,
because browsers refuse a derivative or an implicit-lod sample after a branch that isn't uniform, and
Vulkan allows it.

Every step of the build, desktop and web, runs through the `RunShaderCommands` task in
`Shaders.targets` rather than `Exec`, so one command runs per core at once. glslc writes its errors
as `file:line: error:`, which MSBuild doesn't read as an error, so the task logs each one as an
error at that file and line.
Starting a program costs time of its own, and far more on a PC where an antivirus or a game's anti-cheat looks at each one, so the passes start as few as they can.
glslc takes many files at once, so each pass runs it once per core with a share of the shaders, and the other tools run once per shader without a shell around them.
The surface builds of a shader have defines and output names of their own, so they still run glslc once each.
The web pass runs spirv-opt for every shader, then `MoveSplitSamplers` and the numbering, which need every split shader written, and then naga.
In each pass, only [the shaders that changed](#which-shaders-are-built-again) go through these steps.

The split renames a combined sampler, so `hdrTexture` becomes `hdrTexture_image` and
`hdrTexture_sampler`, and numbers the bindings again, so the web binds in other places than Vulkan
does. glslc compiles without optimizing so the split keeps every name. Optimizing after the
split keeps the numbers and the names and drops only the bindings the code never reads, and its
output, which naga turns into WGSL, is kept beside the WGSL as `<shader>.layout.spv`, the web layout
`ShaderLayout` reads. The layout can't come from before the optimizing: the split can number an
unused binding the same as a used one, as it did when `probe_capture.frag`'s unused `shadowAtlasDepth`
sat right after `shadowAtlasCompare` and landed on the binding of its sampler, and WebGPU refuses
two bindings at one number.

A shader that declares samplers of its own beside combined ones trips a bug in the split: it gives
the new variables the pointer types the shader's own samplers made, which glslang wrote further
down, so the result uses ids before it defines them and naga rejects it. The `MoveSplitSamplers`
task in `Shaders.targets` moves each such variable to just before the first function, which
changes no binding or name.

`WebShaderLayoutTests` checks every web layout against WebGPU's default limits, which every
browser gives: 4 groups, and a stage may bind 16 sampled textures, 16 samplers, 8 storage buffers,
4 storage textures and 12 uniform buffers and write 8 colour targets. WebGPU has no arrays of
bindings, images bound with their sampler or acceleration structures either. Where naga isn't
installed there are no web layouts and the test checks nothing.

`lighting.frag` reads every image of the frame at once, 26 sampled textures, so the test lets it
bind up to 32 (`WebLimits.RaisedSampledImages`), which the web device has to ask the browser for.
Desktop browsers and most phones give 48 or more; SwiftShader gives only 16 and can't light a frame, so `loader.js` checks `maxSampledTexturesPerShaderStage` and says so in place of the game. Samplers stay at
16 everywhere, so on the web `lighting.frag` shares three: `nearestSampler`, `mipSampler` and
`shadowSampler`, declared at set 1, bindings 19 to 21 before the split numbers them again, like the kit's `Nearest`, `Mip` and `Shadow`. Each
texture read straight from `main` or its own helpers is declared as `<name>_image` and a `#define`
builds its sampler where it's read, as `sampler2D(baseColorMetallicTexture_image, nearestSampler)`.
A texture handed to a shared function stays combined, because GLSL only takes a built sampler at
the point of use, so those the split pulls apart: 15 samplers in all. The toon ramps are layers of
one `texture2DArray` at set 2, binding 0 on the web, rather than entries of the material table,
and the drawn bake's two probe atlases sit at set 2, bindings 2 and 3, which the includer names
with `BAKED_PROBE_SET`, `BAKED_PROBE_BINDING` and `BAKED_PROBE_SAMPLER` before `soft_light.glsl`.

On the desktop the shaders that draw with a material read its textures from the material set, one
bindless array of every material's textures. On the web, group 1 holds one material's textures
instead, so a draw binds the group of the material it draws, and draws with different materials,
decals included, can't share one call. `material_textures.glsl` declares them, a `texture2D` for
each slot named for it (`baseColorTexture`, `normalTexture` and on to the four `shaderTexture`s,
bindings 2 to 14), the four shader texture arrays at 15 to 18, and `MATERIAL_TEXTURE(m, slot)`
reads `textures[m.slot]` on the desktop and the slot's own texture on the web. The slots share
three samplers, at 19 to 21, as 13 of their own would leave a stage almost none: `materialSampler`
repeats, as every slot but the mask and occlusion does on the desktop, and the arrays read with it
too; `maskSampler` clamps, as a mask is an atlas of islands; and `occlusionSampler` is the
material's own, clamping for occlusion on the second UV set and repeating otherwise. The desktop
picks clamp per texture rather than per slot, so a texture used both as a mask and as a colour
clamps everywhere there and repeats as a colour on the web. The material table stays at binding 1.
A material's 17 textures plus a pass's own would go past 16, but no shader reads all of them, and
the optimizing drops the ones it doesn't, so only the lighting pass takes the raised 32.

The bake's lightmap pages sit in the material set on the desktop too. On the web they are layers
of two `texture2DArray`s at set 2, one per page format, as every page is `LightmapLayout.PageSize`
a side: `lightmapHalfPages` at binding 0 holds the half-float pages (irradiance and the four sky
and sun transfers), `lightmapBytePages` at binding 1 the byte pages (direction, tint and shadow
mask), and `lightmapSampler` at binding 2 reads both. `mirror.frag` and `reflection_capture.frag`
take the drawn bake's probe atlases at set 2, bindings 16 and 17, with `bakedProbeSampler` at 18.
The three passes that read one texture of the set each bind it alone on the web: `finish.frag`
its paper as `paperTexture`, `grass_ground.frag` its density map as `densityTexture`, and
`overlay.frag` the image a draw shows as `imageTexture`, so the web's overlay breaks a batch where
its image changes.


In this repository the pass runs where naga is installed (`cargo install naga-cli`), or with
`-p:SuperWebShaders=true`, and a shader that stops converting fails the build with naga's message.
Where naga isn't found the pass is skipped, and Rendition's build warns that the web layouts and WGSL are missing or
stale; `-p:SuperWebShaders=false` skips the pass on purpose, without the warning.
A game built from the Super package runs it only when it builds for the browser (`-r browser-wasm`), so a desktop build never needs naga and a shader naga can't convert doesn't stop it.
The package carries Rendition's own web shaders in `shaders/web`, and its targets copy them into a browser build's `shaders\web`, where `_SuperContentInBundle` puts them in the bundle.
The release packs with `SuperRequireWebShaders`, so a package without them fails to pack. Windows CI installs naga, so a
shader change that breaks the web fails there. `DesktopOnlyShader` in `Rendition.csproj` lists the
shaders a browser never runs: light is baked on the desktop and ships with the game, so every
`bake_` shader stays there, the traced probes need ray queries, and
`probe_capture.vert` draws two faces at once with multiview, where the web captures with
`probe_capture_face.vert`. Every other shader converts. `WebShaderUnoptimized` lists the
ones the web takes without `-O`: optimized, `probe_fold.comp` reads a value outside the block that
makes it, which naga rejects.

The shared shaders are written so both targets take them:

- `numbers.glsl` tests for NaN and infinity by the float's bits, since WGSL has no `isnan` or
  `isinf`.
- Storage buffers are never `writeonly`, as WGSL storage is read or read-write.
- Matrices go between stages and into vertex input as four `vec4` columns, as in `decal.vert`.
- `findLSB` takes an `int`, because naga gives `findLSB` of a `uint` a `uint`, which an `int`
  can't be added to.
- `cloud_noise.glsl` writes out the remainder that wraps a cell, because naga turns a signed `%`
  into a float `floor`, which WGSL rejects for integers.
- Constants are declared `layout(CONSTANTS) uniform` with `constants.glsl` included. That is
  push constants on the desktop and a uniform block at group 3, binding 0 on the web
  (`ShaderLayout.WebConstantsGroup`), as WebGPU has no push constants. The block lays out by
  std140 on the web and std430 on the desktop, which differ only for arrays of scalars or `vec2`s,
  so constants hold none. `WebConstantsTests` checks that every web block puts each member where
  the desktop's push constants do, so the same bytes fill both.
- Every invocation of a workgroup reaches every `barrier()`, as WGSL only allows a barrier in
  uniform control flow, and browsers count a branch on a built-in such as `gl_WorkGroupID` or on a
  shared value as not uniform. A shader that has nothing to do keeps going to its last barrier
  with its work guarded, then returns, as `paint_filter.comp` and `probe_blend.comp` do.

### Bind groups on the web

In the browser the GPU layer is `WebGpu`, and the WebGPU device lives in the page's `gpu.js`. The
C# side gives every texture, buffer, sampler, shader, pipeline and group an id, and gpu.js keeps
the WebGPU object under it. A frame's command words go to the page in one call, `run`, which plays
them into one command encoder. Small calls, such as making a texture, go one by one.

A web shader's layout holds only the bindings it reads, after the optimizing drops the rest (see
above), so a group's layout belongs to the pipeline it is drawn with, not to the group. `WebGpu` therefore keeps a bind group as the binds
it was made with. `WebWords` rewrites the frame's words before they go: it holds each
`SetBindGroup` back. At each draw or dispatch it sets, for each group the pipeline's shaders
read, the WebGPU group made for that pipeline from those binds. It sends a group again only when
it changes within a pass. `WebPipelines.Resolve` makes that group the first time a
(pipeline, group, bind group) is asked for. `WebBindings` turns the names into the pipeline's
numbers. A name bound as `X` fills both `X_image` and `X_sampler`, and a sampler a web shader
shares, such as `nearestSampler` or `materialSampler`, is one the device made once by that name.
A name the pipeline doesn't declare in that group is left out, as a group made from a
`GroupLayoutId` serves pipelines that each read part of it. A binding the pipeline declares that
no bind fills throws "Nothing fills…", naming it, as WebGPU would refuse the group. So the defaults
every scene group gets (`ResourceTable.DefaultBinds`) include the drawn bake's probe atlases,
`bakedIrradianceAtlas` and `bakedDepthAtlas`, white until a bake is drawn, and the G-buffer pass binds
the lightmap pages at group 2, where `gbuffer.frag` declares them on the web. `ResourceTable.Baked`,
a `BakeBinds` (`src/Rendition/Vulkan/BakeBinds.cs`) that only a device without the bindless table
has, names the loaded space bake's page arrays and probe atlases, white until a bake shows its own
(see [Drawing a bake](bakes.md#drawing-a-bake)). Its `Version` moves on each time they change, and a group that holds them,
the G-buffer's pages or a capture's atlases, is made again when it has. The lighting group's
names are the shaders' own, as the web binds by them: `probeIrradianceAtlas` and `probeDepthAtlas`
for the light probes, and the tonemap reads the grade's table as `gradeTable`
(`DescriptorKit.GradeGroup`).

Without the bindless table a shader can't pick a material's textures by index, so each scene
draw binds a group of its material's own at group 1. `MaterialGroups`
(`src/Rendition/Passes/MaterialGroups.cs`), which `SceneList` uses when `ResourceTable.Bindless`
is null, makes one per (pipeline, material) the first time it is drawn. It starts from
`DefaultBinds` and binds the material's slots by the web shaders' names (`baseColorTexture` to
`occlusionTexture`, `shaderTexture0`–`3` and `shaderArray0`–`3`), with the plain textures
`GpuMaterials` gives on Vulkan where it names none: flat for the normals, grey for the detail
colour, white for the rest and the white array. The `Materials` buffer stays bound with them,
indexed by the material as on the desktop. Draws are grouped by material, so a group is set once
per run of draws. A group is kept while the material's count of writes
(`MaterialSlots.WritesOf`) and the `BindlessSlots.Changes` of the textures and arrays stay as they
were. When one moves the group is checked again, and made again, with the old one destroyed, only
when the views it binds differ. A freed slot reads the slots'
fallback, white, as its bindless descriptor does. The toon ramp isn't in the material's group:
the lighting pass reads it, and on the web that is still the white array. The shared
`materialSampler` repeats, so a texture made with clamped edges repeats in the browser.

`DecalPass` keeps a `MaterialGroups` of its own on the web. The decals keep their order, as a
later one blends over an earlier one, so it draws them in runs of one material each, binding that
material's group 1 before each run and starting the run's draw at its first instance. Decals that
alternate materials cost a draw each.

Since a binding's web number is twice its desktop one, and a split sampler's the odd one after,
no two names of one pipeline share a number, and `WebBindings`, which throws when they do, finds
each by its name. `WebShaderLayoutTests` checks that every web sampler sits at an odd number and
everything else at an even one. A bind's name has to be the shader's: the variable's, or its
block's when the variable has none.

A pipeline with colour targets but no fragment shader, such as the G-buffer's depth-only
pre-pass, gets an empty fragment stage on the web. WebGPU checks a pipeline's targets against the
pass's attachments, and a pipeline without a fragment stage declares no targets, so the pass
would refuse it.

The page asks for no `texture-formats-tier1` or `tier2`, which many browsers lack.
So a web shader reads and writes storage only as core WebGPU allows: an `rgba8`, `rgba16` or `rgba32` format, or an `r32` one, written or read, and read and written in one shader only for the `r32` ones.
`WebShaderLayoutTests` checks every built WGSL file for that.
A pass that reads what it writes reads it through a sampler from another texture or another dispatch, as the probe blend and the reflection capture's sky fill do.

WebGPU can't write `rg16float` storage without `texture-formats-tier1`, and the probe store writes the depth atlas.
So `GpuAbilities.HalfFloatPairs` names the format a compute shader keeps two half floats a texel in: `Rg16Float` on Vulkan with `shaderStorageImageExtendedFormats`, `Rgba16Float` on the web, or none, where the probes are off.
The depth atlas is made in that format, and `probe_store.comp` declares it `rgba16f` under `SUPER_WEB`, using only the first two channels.

gpu.js makes each layout from the WGSL itself. It reads each shader's `@group @binding`
declarations, and a binding's visibility is every stage that declares it. A depth texture is
`unfilterable-float` and a non-filtering sampler pairs with it. A pipeline is made lazily for the
layouts of the groups it is drawn with, so the same pipeline drawn with groups of other layouts
gets another variant. A group below the last one a pipeline reads that it doesn't read itself
gets an empty group. WebGPU makes a variant the first time it draws, which makes that draw slower.

WebGPU has no push constants, so the constants are group 3, binding 0 on the web. `SetConstants`
writes its bytes into the next 256-byte block of a 64 KB ring in gpu.js, and the draw sets group 3
with that block's dynamic offset. A run writes every block it filled with one `writeBuffer` a
segment before it submits. A draw whose constants didn't change keeps the block before it.

WebGPU has no "don't care" load, so `LoadOp.DontCare` clears. A capture copies the canvas to a
buffer with rows padded to 256 bytes, and `takeCapture` repacks them and swaps BGRA to RGBA. A
`Read` of a buffer asks gpu.js to copy it to a staging buffer at the end of the next run and map
it. `takeRead` returns the bytes once they are there, a frame or more later, as on the desktop.
Timestamps need WebGPU's `timestamp-query`, which the page doesn't ask for, so the web times
nothing.

## Resource lifetime

Meshes and textures are made during play, so neither creating nor destroying one
may wait for the GPU.

Uploads ride the next frame. `Renderer.Assets` (`RendererAssets`) hands meshes to `MeshAssets`, textures
and the overlay's atlas to `TextureAssets`, and materials and surface shaders to `MaterialAssets`, which checks
each material with `MaterialChecks`. `CreateMesh`, `CreateDrawItem`, `CreateTexture` and
`CreateTextureArray` copy their bytes into a staging buffer and queue the copy: a mesh's with
`GpuDevice.WriteBuffer` (see "Buffers the layer makes"), a texture's with `GpuDevice.WriteTexture`
(see "Writing textures"). The next
`Render` records every queued copy, with its layout transitions, at the start of its command
buffer, so a resource made before a `Render` is drawable in that same frame. The staging buffer is retired through the
destroy queue below. `SetEnvironment` rides the next frame too (see "Environment
lighting"), and so do reflection probe captures. `SetOverlayAtlas` doesn't wait either, since a game's text
grows its atlas as it meets new characters: an atlas of the same size and format is written over the old one by the
next frame's copy, whose barrier waits on the frames that read it, and one of another size is made new while the old
image and its bind group go to the destroy queue below. `CreateSurfaceShader` still waits, and says so: it's for
loading screens.

Destroying returns at once. The resource is added to the destroy slot of the frame
most recently submitted (`RetiredResources`, `src/Rendition/RetiredResources.cs`), and released when a later `Render`
has waited on that frame's fence, so no frame in flight can still read it. Destroying something whose
upload is still queued cancels the copy first, so the copy never runs into freed
memory. A released texture's descriptor slot is rewritten to the white texture, so
whatever takes the slot next starts from something harmless; a material that still
names a destroyed texture must not be drawn, which Super's `Content` enforces by
refusing to unload a texture that a live mesh names.

Handles are recycled through a free list per kind, and each kind remembers which
slots are on their way out, so destroying a handle twice fails rather than freeing
whatever reused the slot. Nothing here allocates once the lists have grown.

Super's `SceneRenderer` (`src/Super/Rendering/SceneRenderer.cs`) owns the `Renderer` and makes each frame from
small parts, each in its own file next to it. `ItemReads` reads a content item's files on a background thread;
`UploadedItems` keeps what each item became on the GPU, by its index, and `ItemUploads` makes and frees it on the
main thread. `DressedDraws` copies the parts each draw shows and dresses them, with `PoseSkinning` for the bones,
`DecalMaterials` makes the decals, `OverlayUpkeep` keeps the interface's atlas and images, and `FrameMaker` turns
the view into the `FrameView`, with `ViewSky` for the sky, water and fog. `ReflectionProbeUpdater` asks for
reflection probe pictures, and `SceneBakes` connects the bake store, the bake cache and the background bake. The
renderer's own settings and counters are read on `SceneRenderer.Renderer`.

The built-in shapes live outside `Content`. The cube is index 0, slot 0 of the
`ContentLoader`, and content items count up from 1. The other shapes take negative
indices, so adding one never moves an index a game already holds. `UploadedItems`
builds them from `Shapes.BuiltIn` once, with the shared white material, and keeps them
for its whole life; `Content` treats any index of 0 or below as always ready and never
unloadable, and `View.Model` refuses a negative index with no shape behind it.

Models, textures and interface images reuse the slots of unloaded ones (`ContentItems.AddReusable`), so a game that
streams chunks for hours keeps `ContentItems`, `ItemProgress` and the `ContentLoader` lists bounded. A slot goes on
the free list only once nothing on the GPU can still come from it: at once if the loader never walked it
(`ItemSlots.Seen`, which the loader sets each frame), or else after `ItemUploads.UnloadPending` has taken and
destroyed what it made (`ItemSlots.ReleasePendingUnloads`). The slot bookkeeping lives in `ItemSlots`
(`src/Super/Data/ItemSlots.cs`), reached as `ContentItems.Slots`. Each slot keeps a generation that moves on as it's
given back, and `ModelRef`, `TextureRef` and `GameImage` carry the generation they were made with, so
`ItemSlots.IsGone` tells a stale ref from the item now in its slot; `ItemChecks`, `View.Model` and
`UploadedItems.Require` ask it. A slot the loader had walked goes on `ItemSlots.Retaken` when it's taken again, and
the loader's next `Update` starts
preparing the new item there. `ItemProgress` counts named and loaded items as running totals, so a slot taken again
counts as a new item. Colour tables are Rendition's `ColorLut`, which has no room for a generation, so they, shaders,
texture arrays and skies keep their slot for good. A `MeshMask` remembers only its model's index, not its
generation.

An item is uploaded once, so nothing in the window reads its data again.
`ContentLoader` calls `ContentItems.Uploaded` after each upload, which swaps a mesh or texture made with `FreeAfterUpload` for one without its data.
A merged mesh lets go of the parts it was made from, which would keep their data.
What's left keeps the mesh's surface, for the check that a texture is no longer used when it's unloaded.
Merging, texture arrays and bake identities read the data later, so they check `IsFreed` and throw.

Generated meshes share materials. `ItemUploads` keeps one material per surface in
`SharedMaterials`, counting the meshes that use it, and destroys it when the last of them is
unloaded or fails to upload. Surfaces are compared by value, with their arrays compared item
by item, and the cache keeps its own copy of each surface's arrays, so a game changing one in
place can't change a key under the dictionary. A mesh with its own `GeneratedTexture` names
that texture in its material, so it gets one of its own and destroys it with the mesh.

A draw with `ModelOptions.Texture` gets copies of its parts' materials.
`DressedDraws` hands its shown parts to `RetexturedMaterials`, which swaps each part's `DrawItem.Material` for a copy with the texture in its colour slot, made with `RendererMaterials.MaterialOf` and `CreateMaterial`.
Every pass reads the part's material, so nothing in Rendition knows of the swap, and copies with one texture share one handle, so they batch.
A copy is keyed by its source's slot, `RendererMaterials.WritesOf` that slot, and the texture's slot.
A slot's writes only grow, so a source changed, or freed and made again in the same slot, gets a new copy rather than an old one.
`MaterialSlots` keeps the `Material` each slot was last written with for `MaterialOf`.
The copies go when content unloads, as decal materials do, since they name textures being freed, and past 256 the ones a frame didn't use are let go.

Device memory is sub-allocated from 16 MB blocks in `GpuMemory`, one set of pools
per memory type, kept apart for buffers and images and for host-visible memory.
Anything larger than a quarter of a block gets its own allocation, as screen-sized targets would
leave much of a block empty. A block left empty is freed when its pool
has another empty one, so loading's staging memory goes back while a pool in steady use doesn't
free and make a block over and over. `UsedBytes` adds up what every
block's arena has handed out and the allocations of their own, and `ReservedBytes` counts
every block whole, for the stats panel's GPU memory. Both walk the pools, which number a
handful, so they are read once a frame at most.

Where the device has `VK_EXT_memory_priority` and `VK_EXT_pageable_device_local_memory`, every allocation carries a priority.
Images drawn to or written by compute, render targets, get 1, and everything else Vulkan's default of 0.5, each in pools of their own.
When other programs crowd the GPU's memory, the system moves what a program holds past its budget out to system memory, and without priorities that is whatever was made last, often a render target a pass then writes over the bus every frame.
With them the driver moves textures and buffers out first.
Where the device has `VK_EXT_memory_budget`, `DeviceBudget` reads the largest device-local heap's use, budget and size, which `GpuDevice.Health.Memory` gives the stats panel and `--profile`.
The driver's use counts only what is still in the GPU's memory, so a budget well below the heap's size is the sign that memory has moved out, not use above the budget.

Where `VulkanContext.CanTrace` is true, every device memory allocation, block or dedicated,
carries `MemoryAllocateFlagsInfo` with `DeviceAddressBit`, so any buffer made later can have a
device address. A `GpuBuffer` made with `ShaderDeviceAddressBit` reads its address once after
binding and keeps it in `Address`; it is 0 for any other buffer. `GpuBuffer.TraceInput` gives the
usage flags a buffer needs to feed an acceleration structure build (its own address, and being a
read-only build input), and `CreateMesh` adds them to the vertex and index buffers. On a device
that can't trace, `TraceInput` is empty and nothing is chained onto the allocation, so those
are plain buffers.

`tests/Rendition.Gpu.Tests` runs the renderer on a real GPU. `GpuFixture` opens a hidden 256 by 256
window the way `GameWindow` does and makes one `Renderer` with validation on. The tests carry
`[Trait("Speed", "Slow")]` and `[Trait("Needs", "GPU")]`, and run in
lanes, described below. CI runs on machines without a GPU, so it filters them out with
`--filter "Needs!=GPU"`; run them locally before merging rendering work. The other test projects
use the same `Speed` trait for any test that takes more than about half a second on its own, so
`--filter "Speed!=Slow&Needs!=GPU"` is the [fast run](../testing.md#a-fast-run) for working, and CI
still runs every test that needs no GPU. Tests of an example whose models aren't in the repository, such
as Cannonball's Mixamo stuntman, carry `[Trait("Needs", "Assets")]`. CI doesn't have them, so it runs
`--filter "Needs!=GPU&Needs!=Assets"`; run them locally once you have the assets. A test that needs tracing fails with a message saying so on a GPU that
can't trace, rather than passing without checking anything. `GpuFixture.Matte` is a plain opaque
material for tests to draw or trace with, and `RenderOneFrame` renders one frame, empty or of the draws given,
which also runs every queued upload; `CaptureOneFrame` does the same through `Capture` and returns the pixels. A test can make a fixture of its own, such as one whose device can't
trace, or one with a larger window, as `PaintGpuTests` does so its brush spans enough pixels to tell strokes from a blur; GLFW starts with the first window and stays up until the test process ends, since terminating it and starting it again between collections crashed the process.

One test keeps a processor core busy and the GPU nearly idle, so the GPU tests run several at a time.
`GpuLanes` deals the classes in `GpuCollection` out to half as many lanes as there are logical processors, at most eight.
Each lane has a `GpuFixture` of its own and runs its tests one at a time on it, so a plain `dotnet test` is all it takes.

- A class that needs the process to itself goes in `GpuAloneCollection`, which runs after the lanes: one that times the GPU or the processor, replaces one of the engine's compiled shaders, or reads a count every renderer in the process adds to, such as `RendererStats.DrawCalls`.
- A class is never split over two lanes, so split one that takes much longer than the rest.
- A test can't rely on what ran before it, since that changes with the number of lanes. The reflections of a new sky take three frames to draw, so a test that compares them calls `GpuFixture.SettleSky` first, and light probes and temporal anti-aliasing build up over many more, so a test that measures a surface turns them off.
- Waiting for a file read on the thread pool goes through `FrameLimit`, which gives up only when both its frames and its time have run out.
