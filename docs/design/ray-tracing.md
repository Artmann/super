# Ray tracing design

How Rendition builds Vulkan acceleration structures and traces rays against them from compute shaders.
Light probes and the lightmap baker are the main users; see [probes](probes.md) and [lightmaps](lightmaps.md).

## Ray tracing

`VulkanDevice.Create` turns ray queries on only where the device has everything they need.
`Renderer.Gpu.CanTrace` says whether it did, and `Renderer.NoTraceReason` says what was missing.
Super prints nothing about it at start.
The reason shows only when something that needs tracing is asked for, such as `--debug-view trace`, whose start-up error carries it.
A GPU that can't trace still plays the game; it just falls back to the raster paths.

`SceneStores.Tracing` is a `RayTracing`, made only where `VulkanContext.CanTrace` is true.
Everywhere else it is null, and nothing below runs.
Its `StructureBuilder` loads `KhrAccelerationStructure` from the device once, reads `MinAccelerationStructureScratchOffsetAlignment` from the device's properties, and keeps the shared scratch buffer.
`BottomLevels` keeps the bottom-level structures and `TopLevelPool` the top-level ones.

### Bottom-level structures

Bottom-level structures are built the first time something traces a mesh.
`BottomLevel(cmd, mesh, parts)` returns the structure's device address.
The first call for a mesh and a part list records the build into `cmd`; after that the same address comes back and nothing is recorded.
The key is the mesh and its `TracePart` list together, because the same mesh can be drawn with different index ranges.

Each part becomes one triangle geometry over the mesh's own vertex and index buffers:

- `R32G32B32Sfloat` positions at `Vertex.Position`, with a stride of `sizeof(Vertex)`.
- `Uint32` indices.
- The part's first index as the range's byte offset.

A geometry is `Opaque`, so rays skip the any-hit check, unless its material has cut-outs or is `Transparent`.
Builds use `PreferFastTrace` and aren't compacted.

Every build shares one scratch buffer, which grows when a build needs more.
Its address is rounded up to the device's scratch alignment, so the buffer is made that much bigger.
An outgrown scratch buffer is retired into the destroy slot of the frame being recorded, because the command buffer being recorded may still use it.
A barrier follows each build, from the build's writes to acceleration structure reads and writes at the build stage.
That covers the next build reusing the scratch buffer and the top-level build that reads the structure.

A mesh's bytes arrive through `GpuDevice.WriteBuffer`.
Where the device can trace, the write barrier also covers the acceleration structure build stage, so a build later in the same command buffer reads the uploaded bytes.
It also covers storage reads in the stages that trace (`RayTracing.TraceStages`, compute for now), because a hit fetches its triangle's indices and vertices through the buffers' addresses.
A texture's upload likewise ends its layout transition with those stages among the sampled readers.
So a mesh or texture created this frame can be traced this frame.
Where the device can't trace, both barriers name only the raster stages.

`BottomLevel` throws if the mesh's vertex or index copy is still waiting (`Bridge.Writing`), rather than caching a structure built from empty memory.
Inside `Render` that never happens, because the frame's uploads are the first thing recorded.
A caller that builds in its own `SubmitAndWait` straight after `CreateMesh` has to render a frame or call `Queue.Flush` first.

`DestroyMesh` calls `Forget`, which drops the mesh's structures at once, since its handle may be handed to another mesh.
The structures and their buffers go into the same destroy slot as the mesh's own buffers, so they are released once no frame in flight can read them.

Each part's opaque flag is baked into the structure when it is built.
So `UpdateMaterial` calls `ForgetMaterial` when a change makes the material start or stop having cut-outs or being `Transparent`.
Destroying a material always calls it, because material handles are slot numbers and the slot may come back as a material with a different flag.
`ForgetMaterial` drops every structure with a part in that material and releases it the same way as `Forget`; the next trace rebuilds it.
A background bake holds its top-level structure over many frames, so both paths stop it first when it traces that material (see [Background bakes](lightmaps.md#background-bakes)).

### What rays can hit, and the top-level structure

`TraceScene.Collect(draws)` turns a frame's draws into `TraceInstance`s: one per distinct mesh and transform, in the order they are first drawn, with that placement's parts in draw order.
The renderer keeps one `TraceScene`, made with its material flags, and each call reuses its instance list and part array.
So the result is valid until the next call, and an instance's `Parts` is a slice of that array.

It leaves out:

- Ghosts, which are previews, not things.
- Skinned and swimming draws, whose structure would be the bind pose they move away from.
- Draws with no indices.

An instance's `TraceFlags` are the union of its parts': `Cutout` when a material has cut-outs, `SeeThrough` when it is `Transparent`.

`TraceScene.ToVulkan` turns a transform into Vulkan's 3×4.
System.Numerics multiplies row vectors with the translation in `M41..M43`, while Vulkan's matrix is row-major and acts on column vectors.
So it is the transpose: row r of the result is column r of the transform.

`TopLevel(cmd, instances)` builds each instance's bottom-level structure if it isn't built yet.
Then it records a build of the whole top-level structure, from scratch every call, with `PreferFastTrace` and no refitting.
`TraceEncoding.Pack` writes the instances.
An instance's custom index is where its first part sits in the geometry table, which lists every instance's parts in order, so a hit's entry is `gl_InstanceCustomIndexEXT + gl_GeometryIndexEXT`.
The mask is `0xFF`, with bit `0x02` clear on see-through instances, so a shader can skip them with a cull mask.
The custom index has 24 bits, so a frame can trace at most 16,777,216 parts; more throws.

Each call takes a top-level structure, its host-visible instance buffer and its geometry table from a pool, sized for a power of two of instances, at least 16.
They go back to the pool through the destroy slot of the frame being recorded.
So a frame in flight never has its structure or instances rewritten, however many builds a frame makes.
When no free one is big enough, the free ones are freed and a bigger one is made.
The build uses the shared scratch buffer and is followed by the same barrier as a bottom-level build.

The build has to come after the frame's uploads, which `BottomLevel` insists on.
Inside `Render` it does, so a mesh made this frame is traced this frame.
Nothing may destroy a material or change whether it is opaque to rays between a `TopLevel` call and the frame's submit, because `ForgetMaterial` frees into the slot of the frame submitted before.
Nothing in `Render` does.

The renderer builds a top-level structure only when something traces: the trace debug view (`FrameView.Picture.DebugView = DebugView.Trace`), a main view filling missing reflections, or a frame with light probes to update on a GPU that can trace.
It is built once in that frame and shared by both, before the GPU timer's first mark, so its build counts in no pass's time.
A frame with neither builds nothing.

### The geometry table

`TopLevel` fills the geometry table in the same call that builds the structure, so the two always describe the same scene.
The table is a host-visible storage buffer of `GpuTraceGeometry`, one 32-byte std430 entry per part:

- The mesh's vertex buffer address and index buffer address, both `ulong`.
- The part's first index.
- Its material's slot.
- Its draw's `Tint` (white when it has none), as three half floats in two words, which `traceTint` unpacks with `unpackHalf2x16`.

`TraceScene.Collect` keeps each part's tint beside it in `TraceInstance.Tints`.
Tints stay out of `TracePart`, which keys the cached bottom-level structures, so a tint that changes never rebuilds one.
Shaders read the addresses as `uvec2` through `GL_EXT_buffer_reference_uvec2`, so they need no 64-bit integers.
`TopLevelStructure` carries the table and its entry count, and `ReadGeometries()` reads it back for tests.
The table grows with the structure it belongs to and goes back to the pool with it.
`TraceGeometryLayoutTests` pins the layout and `Vertex`'s offsets against what the shader reads.

A build ends with a barrier for the next build, at the build stage.
Before a shader reads a structure, `RayTracing.ReadyToTrace(cmd)` records one more, from the build's writes to acceleration structure reads in the tracing stages.
It covers only the structures; the mesh and texture bytes a hit reads are made visible by their own upload barriers (see "Bottom-level structures" above).

### Tracing from shaders: trace.glsl

`Shaders/trace.glsl` is what any shader that traces includes, after `common.glsl`.
The including shader defines `TRACE_GEOMETRY_SET` and `TRACE_GEOMETRY_BINDING` (where the geometry table is bound) and `TRACE_RESOURCE_SET` (the resource table: textures at binding 0, materials at 1).
The resource table's bindings are visible to compute shaders for this.

`traceVisible(scene, origin, direction, maxDistance)` is a shadow ray: it ends at the first confirmed hit and says whether there was none.
`traceClosest(scene, origin, direction, maxDistance, out hit)` finds the nearest hit.
Both have an overload that takes `skipSeeThrough` before `hit`, which passes through every `Transparent` material, as the light probes need.
`traceCandidateStops` holds the test both share.

Opaque geometry is hit outright.
A non-opaque candidate looks up its table entry, reads its three indices at `firstIndex + 3 × primitive` and their vertices' UVs through the buffer addresses.
It is confirmed only when it passes the same cut-out test as the shadow pass: base colour alpha times the base colour and surface textures' alpha against `alphaCutoff`, sampled at mip 0.
So a ray passes through the holes in leaves and fences.

`TraceHit` holds the world position, the interpolated normal (taken to world space by the world-to-object matrix and turned to face the ray), the UV, the material, the draw's tint and whether the ray hit the front face.
`hitAlbedo(hit)` is the base colour factor times the base colour texture times the tint, as `probe_capture.frag` colours a rasterized probe's faces, with no surface shader, variation, wear, dirt or puddles.
Shaders that trace include this file instead of copying it.

### The trace debug view

`FrameView.Picture.DebugView = DebugView.Trace` shows what the acceleration structures hold.
`Render` collects the draws, builds the top-level structure after the uploads, and `TraceImagePass` runs `trace_debug.comp` in place of the lighting, subsurface and transparent passes.
It sends one ray per pixel from the near plane, through `inverseViewProjection`, and writes the hit's albedo, or `(0.25, 0.35, 0.55)` for a miss, into `Hdr` as a storage image.
`Hdr` has storage use only where the device can trace.
The pass keeps one descriptor set per frame in flight and leaves `Hdr` ready to sample and `Depth` read-only, as the passes it replaces would.

The colours reach the screen unchanged.
The view turns off anti-aliasing (and so FSR), bloom, depth of field and auto exposure.
It sets bit 30 of `frame.off` (`OFF_DEBUG_VIEW`, not a `RenderEffects` bit), under which `tonemap.frag` writes the clamped linear colour with no exposure, grade, curve or screen effects.
`finish.frag` then skips sharpening, the vignette, the screen effects and grain, keeping only the dither.
Puddles and surface shaders aren't geometry, so the view doesn't show them.

Asking for the view where the device can't trace throws an `InvalidOperationException` that names `NoTraceReason`.
Super sets it from `--debug-view trace` through `SceneRenderer.DebugView`.
Before anything plays, `Game` asks `GameArguments.DebugViewError` whether the view can be shown.
Where `CanTrace` is false, it prints `--debug-view trace needs a GPU that can trace rays, and this one can't (reason).` to stderr, with `NoTraceReason` as the reason, and exits with code 1, so the renderer's exception is never reached.
The unlit and wireframe views reach the screen the same way without tracing: see [The unlit and wireframe views](rendition.md#the-unlit-and-wireframe-views).

A game can set the view too, with `Graphics.DebugView`.
`WindowFrames.RendererSettings` picks what `ApplyGraphics` gives `SceneRenderer.DebugView` each frame: the command line's view when it named one (set through `GameWindow.DebugView`), else the game's.
A game's Trace is turned to None where `CanTrace` is false.
That is ignored rather than refused, because the renderer would throw and a game can't know its player's GPU.

### What a hit skips, and what is known to be rough

A hit is the geometry the structures hold, not everything drawn, and it is deliberately cheap:

- Skinned and swimming draws and ghosts aren't in the structures, since their built shape isn't where they are drawn. Skinned characters are missing from the view.
- Wind-swayed parts are traced at rest, because the structures are built from the mesh as stored.
- A hit's colour is the base colour factor times the base colour texture times the draw's tint only, with no surface shader, variation, wear, dirt, puddles or lighting. Anything whose colour comes from a surface shader shows its plain factor, and draws with the default white material show white.
- Textures are sampled at mip 0, since a ray has no derivatives, so fine textures alias into noise in the view.
- The debug view hits glass and other `Transparent` geometry as if solid, and rays aren't tinted by it.
- The structures are rebuilt from scratch every frame that traces, with no refitting or compaction.
- The tracing barriers (the upload barriers' `RayTracing.TraceStages` and `ReadyToTrace`) aren't caught by synchronisation validation, so they are checked by review and by the GPU tests.
