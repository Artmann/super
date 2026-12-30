# Rendition design

Rendition is a deferred, PBR renderer in modern .NET, generic enough for any 3D game.
It only does rendering and owns nothing beyond the window it draws into.

## Goals

- AAA-style architecture from the first commit: the rotating cube goes through
  the real deferred path, not a throwaway demo.
- No managed allocations per frame, measured and enforced by `--check`.
- Clean under the Vulkan validation layers.

## Non-goals (for now)

Editor, physics, audio, game logic and platforms other than Windows and macOS. Rendition keeps to
rendering. Game-facing features belong in Super, which has the audio (see
[Audio](../audio.md)).

## Decisions

| Area | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10, unsafe code enabled | Current LTS; direct control over memory |
| Graphics API | Vulkan 1.3 minimum | Dynamic rendering and synchronization2 remove boilerplate; leaves Linux open |
| Second desktop API | Direct3D 12 on Windows, behind the same GPU layer, chosen by `RendererOptions.Backend`; see [GPU layer](gpu-layer.md#choosing-the-backend) | Runs where Vulkan's driver is missing or crashes; one renderer, so the picture matches |
| Bindings | Silk.NET.Vulkan, and Silk.NET.Direct3D12 and Silk.NET.DXGI | Thin, no per-call allocations |
| Window | Silk.NET.GLFW | Small and portable; the renderer never depends on it directly |
| Shaders | GLSL compiled to SPIR-V by `glslc` at build time, and to WGSL by naga for the web | No compiler in the shipped game; a game compiles its custom shaders the same way |
| Pipeline cache | One `VkPipelineCache` per device, in `PipelineStore`, every pipeline built through it, read from `RendererOptions.PipelineCacheFile` at start and written back on dispose when it grew. A file whose header names another vendor, device or cache UUID is dropped before the driver sees it | Building pipelines is a large part of starting up, and a driver's own shader cache doesn't skip all of it; not every driver checks a foreign cache well |
| Pipeline builds | `PipelineFactory` on Vulkan and `D3D12Pipelines` on Direct3D 12 return at once and a thread of `BackgroundBuilds` builds the pipeline; whatever first needs its handle waits for it, or builds it when no thread has started. The web builds as it creates | A first start with no cache builds over 80 pipelines, and an interface needs under 30 of them. Building only on first use would start as fast, but every effect would then stop the game the first time it draws |
| Math | System.Numerics | SIMD-accelerated value types |
| Model import | Cooked by `Super.Cook.Models` through the asset pipeline, using Assimp, writing our own `.rmodel` | The game loads a fast flat file and never ships an FBX or glTF parser; see [Asset pipeline](content.md#asset-pipeline) |
| Textures and materials | One global descriptor set indexed by material | Adding materials adds no binding work per draw |
| Skinning | Four joints and weights per vertex, packed as bytes. Each frame's bone matrices go in one storage buffer (set 0, binding 1, up to `Renderer.MaxBones` = 16,384, with room for as many again after them for last frame's, which motion vectors use), and a draw's push constants hold -2 for a per-instance bone offset, -1 for no skin or the first bone for a swimming character | Unskinned models use the same shaders and vertex format, and many characters cost one upload |
| Morph targets | In the vertex shader, before the skin, from the bone buffer. Each mesh's table of moved vertices (`MorphTargets.Table`) stays after both frames' bones, and a draw's weights follow its own skin matrices, sixteen to a matrix. The first skin matrix's fourth row, always 0, 0, 0, 1 otherwise, holds the table's place and how far on the weights are. A place of 0 means nothing to do, which is what a draw with every weight 0 gets | No new binding or pass, so Vulkan, Direct3D 12 and the web share it, and every pass that skins gets it through `skinning.glsl`. Last frame's weights come along with last frame's bones, so motion vectors need nothing more. A compute pass would write a vertex buffer per character and need its own copy for last frame, and would have to change where every pass, and the culling and batching before it, reads vertices |

## Frame structure

`Renderer` is a thin public face over a few parts. `SceneStores` holds what assets, bakes and frames share: the
GPU device and, on Vulkan, its Vulkan-only parts, the settings, the meshes, the bindless table, the GPU layer, what waits to be freed, the frame slots and the
ray tracing structures. `SceneLighting` holds the shadow maps, the sky, the reflection and light probes and the fog,
and `FrameStages` the stages every view shares, from the G-buffer to the finish. `FrameTargets` keeps the swapchain and the
window's view and makes its targets again when the window or a resolution changes, and `TargetDescriptors` points the
passes at them.
What belongs to one view of the scene is kept in a `ViewState`: its G-buffer, its `FrameCameras` with the jitter and last frame's matrices, and its `ViewStages`, the stages that hold a picture or a history of their own (occlusion, lighting, the resolve, post-processing and the held picture).
The window's is `FrameTargets.Main`, and the steps of a frame are handed a `ViewState` in place of reaching for the one in `FrameParts`, so a second view can be drawn by the same code.
A view's stages make their own pipelines, so two views compile them twice.
A picture camera (`FrameExtras.Pictures`, a `PictureCamera` each) is such a second view.
`PictureCameras` keeps a `PictureCameraState` per picture: a `ViewState` at the picture's size, the list its draws are picked into, a bind group and uniform buffer per frame slot, and the output texture, an `Rgba8UnormSrgb` image in the bindless table that `renderer.Assets.CreatePicture` returns as a `TextureHandle`.
Each frame `FrameDrawer` has it plan, pick and write uniforms beside the window's, and `FrameRecorder` has it record after the shadow maps, the light tiles and the light probes and before the window's G-buffer, so a surface sampling a picture reads this frame's.
A picture's uniforms are written by `PictureUniforms` with its own camera, jitter, size and history, and with `PictureUniforms.Never` and the camera's `Off` added to the switches that are off.
`Never` holds the effects a picture can't draw because their passes or targets are the window's alone, such as volumetric fog and planar reflections.
The fog's volume, the water the camera is under and the mirror are switched off by their own fields in the uniforms, which glass, particles and custom shaders read, so `PictureUniforms` clears those.
Decals, glass and particles are drawn by the stages the window uses, `OpaqueStage` and `BlendStage`, which share their pipelines between the views.
What depends on a view is kept for each: `DecalReads` holds the groups over its depth and normals, and `ViewBlend` holds the groups over its targets, the copy of its scene that glass looks through, and the frame's particles sorted for its own camera (`ParticleView`).
`OpaqueStage` and `BlendStage` keep the window's, and each picture has its own in its `PictureLayers`.
The simulated pools step after the window's opaque surfaces, which they collide with, so a picture, recorded earlier, draws them as the last frame left them and sorted for the window's camera.
The grade, finish and screen blocks of the uniforms are written by `GradeUniforms`, shared with the window, from the picture's own `PictureSettings` (`PictureUniforms.Settings`): the camera's `PictureFinish`, or else the window's finish without its vignette, grain and screen effects.
A picture's previous transforms come from the window's `MotionHistory`, which keeps them in world space for every draw of the frame, so its motion vectors and TAA work as the window's do.
A picture whose camera was skipped for a frame drops its history before it is next drawn.
Its light clusters span the depths the frame's lights and reflection probes reach in its view (`PictureClusters`).
The picture's stages draw into its own targets, and `FinishPass` then finishes its tonemapped picture (retro pixels, sharpening, vignette, grain, dither and screen effects) into its `Held` target, which is copied into the output texture, so a surface inside its own camera's view samples last frame's copy and never an image being drawn.
On the engine's side `PictureShots` turns `DrawsTo.Quality` into the camera's `Off` and builds its `PictureFinish` from the game's grade and `DrawsTo.Look`.
`PictureTurns` chooses which cameras draw each frame: it remembers, by picture, the frame each was drawn in and the asks (`world.Redraw`) that met, so a camera drawn `Every` few frames or `OnDemand` is left out of the frame's list until its turn, and the renderer keeps its output as it was.
A camera's first turn is backdated by its entity id, so cameras made together draw on different frames.
Past `Drawing.PictureCameras` it sorts the due ones by how long they waited.
A draw's `Layers` and a camera's (`FrameExtras.CameraLayers`, `PictureCamera.Layers`) go into each `DetailView`, and `DetailView.Draws` passes a draw when either is 0 or they share a bit, after `CanSee` and before the levels.
The sun's, the lamps' and the mirror's views have no layers, so layers never change shadows or reflections.
A draw marked `DrawMarks.PicturesOnly` (a `StudioSubject` entity) is moved behind the rest by `StudioSplit`, which keeps the order and returns the list untouched when none is marked, and `FrameDrawList` hands out the whole list and the scene's part before it.
Only the picture cameras pick from the whole list, and `DrawBalls` measures it whole but leaves the studio draws out of the casters, so they cast no shadow and the window, the bakes, the probes and the relight never see them.
A draw marked `AlwaysDrawn` gets an endless ball, so every view keeps it, but its caster ball is its real one, so the sun's cascades are fitted as before.
The stages mark the window's timed passes, so `GpuTimer` is paused while pictures record and reports them as one pass, "Picture cameras".
`DestroyTexture` frees a picture's state with its texture, after a device wait.
A [split screen](post-processing.md#split-screen)'s second camera is one more picture, kept by `SplitPicture`, with no texture: its finished picture goes into the window's `Held` target.
On the engine's side a picture is a texture item (`TextureItem.Picture`), uploaded by `ItemUploads` through `CreatePicture`, and `PictureShots` turns the world's cameras with `DrawsTo` into the frame's `PictureCamera`s.
Its interface image shares the texture's index and generation, so the overlay finds the same GPU texture.
FSR only draws to the window, so its pass is `FrameTargets.Fsr`.
An inner renderer (`InnerRenderers.Create`) is a second `Renderer` on the first one's Vulkan device, for a scene that shares nothing with the first: an inner game's.
It has its own `SceneStores`, and so its own GPU layer (`VulkanGpu`), frame slots, meshes, bindless table, lights, stages and targets, over the outer renderer's `VulkanContext`, which it doesn't own (`VulkanParts.OwnsContext`) and so doesn't dispose or mark as closing.
The two share the device, its queue, its allocator and its pipeline cache.
Its surface is a `TextureSurface`: a texture the outer renderer made as a sampled render target and holds in its bindless table, whose image the inner layer adopts as a held view.
Each inner frame moves the image from `ShaderReadOnlyOptimal` to an attachment and back, and is submitted with no semaphores, since nothing hands it an image and nothing presents it.
Both renderers submit on the one queue from one thread, the inner one first, so the outer frame samples the picture the inner frame just drew, with no other synchronization.
A capture copies the texture as a window's does.
A frame of another size goes the way a resized window's does: `FrameTargets` configures the `TextureSurface`, which waits for the device and has the outer renderer put a new texture in the same bindless slot (`BindlessSlots.Replace`), so the picture's handle, its materials and the overlay's quads stay right.
The inner renderer is disposed before the outer one, and the texture is then freed as any other of the outer renderer's.
It needs Vulkan: the other backends have no layer-over-a-shared-device to make one from, and `InnerRenderers.Create` throws `NotSupportedException` there.
On the engine's side the picture is a texture item (`TextureItem.Inner`): `InnerScenes.Upload` makes the inner renderer with it, wraps it in a `SceneRenderer` and hands that to the `InnerGame`, and `InnerScenes.Draw` draws each inner game that isn't hidden before the window's frame.
`FrameParts` hands these four to each step of a frame. `FrameDrawer` runs a frame: it keeps the
targets, takes the effects and the bakes, plans the probes, has `FrameUniformWriter` write the uniforms,
`FrameCameras` move the camera on, `FrameDrawPicker` pick the draws, `FrameRecorder` record the command buffer and
`FramePresenter` acquire, submit and present. The command buffers, pools and fences the frames record into and
wait on belong to the GPU layer's `VulkanFrames` on Vulkan, and `D3D12Queue` and `D3D12Lists` on Direct3D 12, behind `GpuDevice.Queue`'s `WaitFrame`, `BeginFrame` and `SubmitFrame`,
since on WebGPU a frame is only a command list handed to
`queue.submit`; `FrameSlots` keeps the rest of a slot, its bind group and ring buffers. `FrameRecorder` records the frame on
the command list `BeginFrame` hands it.
The lists the draws are picked into, the camera's, each sun cascade's and the mirror's, are kept and grow by doubling, so a scene that gains draws each frame doesn't make them again each frame.
Only the cascades a frame uses grow, and none while no sun casts a shadow.
A few things still record into a Vulkan command buffer, such as FSR, the ray tracing structures and the GPU work counter.
They ask `VulkanFrames.Native(list)` for it, which `gpu.Native(list)` shortens.
That plays what the list holds so far into the frame's command buffer and empties the list, so the Vulkan work lands at its place in the list.
It is called only between passes.
`Submit` plays what is left. The timed stages (opaque, occlusion, lighting, blend, post and finish) take the list, so
the timer's marks go on it in order, and the sky's redraws (its tables, cube faces and filtered mips), the grass, the sun's cascades, the light shadow tiles, the light clusters, the light probes and the reflection capture (their atlas barriers and id writes go through `Native`), the planar reflection, the clouds, the volumetric fog, the G-buffer and its decals, the sky's light for relit chunks, glass, particles and the probe debug spheres, the occlusion, lighting and overlay passes, the anti-aliasing and FSR's motion and exposure inputs and every post pass (depth of field, bloom, exposure, grading, lens flare, paint, tonemap and finish) record straight onto it. A `SceneList` records into the frame's list through `Begin(list)`. `RendererAssets`, `RendererBaking`, `RendererReflections` and
`RendererStats` are the public groups `Renderer.Assets`, `Baking`, `Reflections` and `Stats`.

```
ShadowPass    scene geometry   -> depth from the key light (1024, 2048 or 4096 square, up to 4 cascades)
              scene geometry   -> point and spot light shadows, tiles of one atlas, up to 4096 x 4096
cluster.comp  compute          -> the point and spot lights reaching each of 16 x 9 x 24 clusters, and the
                                  reflection probes whose box touches it
volumetric_inject.comp compute -> with volumetric fog, each froxel's extinction and in-scattered light from the height fog,
                                  the fog volumes' buffer, the probe atlases or the sky, the shadow maps and the
                                  clusters (under water, the water and its shafts), blended with last frame's
volumetric_integrate.comp compute -> the same summed front to back along each column, which the lighting pass,
                                  glass and particles read as the fog in front of each pixel
OverheadStage scene geometry   -> with a capture from above, the marked opaque surfaces straight down through their own
                                  surface shaders into targets of its own (`OverheadTargets`), then lit by
                                  overhead_light.frag: colour sent up and height, which game compute reads next frame
PlanarStage   scene geometry   -> with a mirror plane, the scene from the mirrored camera at half size: lit colour and
                                  height over the plane, halved into mips; see [Planar reflections](lighting.md#planar-reflections)
GBufferPass   scene geometry   -> albedo+metallic, normal+roughness+AO, emissive+clearcoat, motion, baked light, shadow mask, depth
DecalPass     decal boxes      -> colour, normal and roughness laid over the G-buffer, reading a copy of its normals; colour alone when no decal has more
GBufferPass   no-decal draws   -> the same targets, loaded: skinned draws and NoDecals materials, only when decals and they are both in the frame
AoPass        fullscreen       -> GTAO from depth and normals: bent normal (view space, octahedral) and visibility, RGBA8;
                                  and the screen bounce from last frame's history, B10G11R11
AoSteadyPass  fullscreen       -> both averaged with last frame's averages, into the other of two pairs of targets
AoBlurPass    fullscreen x 2   -> both with what grain is left blurred away along the surface, across and then down
LightingPass  fullscreen       -> HDR colour (Cook-Torrance GGX PBR, traced reflections, probes), subsurface diffuse apart
SssBlurPass   fullscreen x 2   -> subsurface diffuse spread across, then down and added to HDR colour
TransparentPass  glass and particles -> blended over HDR colour together, back to front;
                                  glass forward shaded, seeing a mipped copy of HDR
FogScatterPass fullscreen      -> with fog that scatters, HDR blurred by the fog in front of each pixel, at half size and
                                  smaller, and blended back; see [Fog scattering](lighting.md#fog-scattering)
TaaPass       fullscreen       -> this frame blended with history, then copied to history
  or FsrPass  fullscreen x 2, FSR -> with Upscaler.Fsr, motion and exposure for FSR, then FSR's own
                                  compute passes rebuild the frame at the window's size; see [Upscaling](post-processing.md#upscaling)
DepthOfFieldPass fullscreen x 3 -> with an open aperture, circles and near and far layers at half size, blended over the frame
MotionBlurPass fullscreen x 4  -> the longest streak per 8x8 block, then per tile, gathered along the motion and copied back
BloomPass     fullscreen x 9   -> glow, by shrinking and regrowing the image
exposure_*.comp compute x 2     -> with auto exposure, a histogram of the lit frame, then the adapted exposure in a buffer
TonemapPass   fullscreen       -> display colour (white balance, colour grade, AgX or ACES)
FinishPass    fullscreen       -> swapchain, with sharpening, a transition, vignette, grain and dither; skipped when it
                                  would only copy, and TonemapPass writes the swapchain too
GridOverlayPass 36 x overlays -> grid lines and filled cells laid on the scene over the swapchain; see "Grid overlays"
LinePass      6 x lines        -> debug lines over the swapchain, faint where the scene hides them; see "Debug lines"
```

Everything before `FinishPass` draws at the scene size, and the finish pass, the overlay and
the capture draw at the window size. `SceneScale.Size` gives the scene size from the
window and `RenderScale` (0.5 to 2). At 1 it is the window size exactly, odd sizes included.
At any other scale
both sides are rounded to the nearest even number, at least 2, so half a scene pixel never
lands on a window pixel's edge. The G-buffer and the images inside it (HDR, AO, TAA
history), bloom's chain, the exposure histogram, the light clusters' tiles (`frame.screen`),
the TAA jitter and the pixel size that picks a mesh's LOD all follow the G-buffer's extent,
so they follow the scene size with no code of their own. When the scale changes, the next
frame waits for the device to go idle once and rebuilds the targets (`FrameTargets.Rebuild`), the
same way a window resize does, and history starts again. Probes have their own small
G-buffers, and `RenderScale` isn't part of `FrameView`, so it never changes the lighting
hash or photographs a probe again.

The anti-aliased picture, the history, the traced reflections, the ambient occlusion's targets
(the screen bounce's with them), bloom's chain, the lens flare and the decals' copy of the normals are full size only when the frame's effects read them (`TargetUse.Of`), and one pixel otherwise, so the passes can still bind them.
An effect that comes on or goes off rebuilds the targets once, as a new scale does, and history starts again, so a game shouldn't toggle one every few frames.
The finished and held pictures move to the new targets, so a running transition keeps its picture.
The soft blur reads bloom's chain, and menus switch it on and off, so once a frame has drawn it the chain stays.
The sun's shadow maps have as many layers as `RenderSettings.MaxShadowCascades`, but at least two, and are one texel with `SunShadows` off and before the first frame.
The other cameras' pictures always make their targets full size.

`EmptyScene` finds frames that draw nothing in the world, such as a menu's or a loading screen's.
They leave out ambient occlusion, the screen bounce and reflections, and over a background of one colour with no lights also anti-aliasing and motion blur, since none of them would change a pixel.
The light probes aren't made until a frame has something for them to light, and stay once they are made.
`FrameSwitches.Needless` holds what was left out this way, and the lighting pass ignores it: with those parts cut it would be another pipeline, built for the menu and again for the scene after it.
A target made for an effect left out this way is kept, as the next scene reads it again.

Each `GBuffer` keeps what its own images hold
(`HistoryReady`, `HeldReady` and `LdrReady` on its `PictureTargets`, `HistoryReady` on its
`OcclusionTargets`), and a new one starts with none of them. A probe's
history image is never drawn, but the lighting pass still binds it, so each face moves that
image out of `Undefined` before it is read. The screen's flags are untouched while a probe's
targets stand in, so a `finally` only has to put the screen's targets back.

When the scene and window sizes differ, the renderer sets `TransitionConstants.Style.z` to
1, and `finish.frag` reads its centre sample with a Catmull-Rom filter (`catmullRom` in
`sampling.glsl`, five bilinear taps, the same function TAA uses for history) instead of one
bilinear tap. That keeps edges sharp when the scene is stretched up from 0.5. When it is
shrunk from 2, each window pixel's centre falls between four scene pixels, and the filter
comes out close to an average of those two by two, a little sharpened by its negative lobes.
A wider filter would average more of the 2x scene, but two by two is enough to smooth the
edges. If a scene side would be longer than the device's `maxImageDimension2D`, `SceneScale.Size`
shrinks both sides by the same factor so the longest side fits, rounded down to even
numbers. `--screenshot` copies the swapchain, so it is always the window size.

G-buffer layout:

| Target | Format | Contents |
| --- | --- | --- |
| 0 | `R8G8B8A8_SRGB` | base colour, metallic |
| 1 | `R16G16B16A16_SFLOAT` | octahedral normal (xy), roughness, the material's occlusion (or `WATER_SIDE` for puddle water); see [Occlusion maps](surfaces.md#occlusion-maps) |
| 2 | `R16G16B16A16_SFLOAT` | emissive colour, clearcoat (or minus the translucency, for foliage, or 2 plus the material index, for subsurface) |
| 3 | `R16G16_SFLOAT` | motion since last frame, in scene pixels; see "Motion vectors" |
| 4 | `R16G16B16A16_SFLOAT` | baked diffuse light over pi, turned by the normal, and in alpha how much the lightmap counts: 1 for a lightmapped pixel, less in a chunk's edge band; cleared to 0. With alpha 0, rgb is how far from the pixel the surface asks to be lit, in world metres (`lightSurfaceAt`), 0 for where it is. See [Drawing a bake](bakes.md#drawing-a-bake) and "Edge bands" |
| 5 | `R8G8B8A8_UNORM` | the baked shadow mask, a channel per Mixed light; cleared to 1, read by the lighting for Mixed lights on lightmapped pixels. On a pixel that isn't lightmapped, red is the share of the suns' and the sky's light it takes and green the share of the suns' shadows (`takeDaylight`), and blue the share of the suns' light alone (`takeSunlight`) |
| depth | `D32_SFLOAT` | reversed-Z, position is reconstructed from it |

A fragment shader that can `discard` has to run before the GPU knows a pixel's depth, so
hidden pixels get shaded and thrown away. Most materials never discard. Every surface
shader, the standard one and each custom one, is therefore built into two pairs of G-buffer
pipelines from the same SPIR-V. The second pair sets the `CUT_OUTS` specialization constant
(`constant_id = 0` in `surface_cuts.glsl`) to false through `PipelineDescription.Solid`, which
compiles both discards in `materialSurface` away and lets the depth test run first.
`SceneDraws.Draw` picks the solid pair for a material with no cut-out texture and neither the
`Transparent` nor the `Dithered` flag, the same test that picks the shadow pass's depth-only
pipeline.

### Shader parts

A branch that a frame never takes still costs a shader its registers, so fewer pixels run at once.
A shader with large optional parts lists them in a `*_cuts.glsl` file, one `bool` specialization constant per part, and a uint flags enum in C# names the same parts bit by bit: constant_id i is the part at bit i, named the same in upper snake case.
`LightingParts` and `lighting_cuts.glsl` are the first pair (see [The lighting pass and its parts](lighting.md#the-lighting-pass-and-its-parts)).
Plain glass and particles reuse them for the parts of the lighting they have.
`SurfaceParts` and `surface_cuts.glsl` hold the G-buffer's `CUT_OUTS` and, beside it, the height maps' parallax, wear and dirt, and puddles, which go with their switches (`HeightMaps`, `WearAndDirt`, `Puddles`).
Its `BAKED_LIGHT` goes with `BakedLighting` too, and in every frame that names no baked area.
`SurfacePipelines` builds every surface shader's three pipelines for each mix, and a shader added later into every mix made so far; `FrameRecorder` picks the frame's mix with `GBufferPass.Use` before anything draws surfaces.
Measured on Crypt and Hamlet, cutting them didn't change G-buffer time beyond noise, so they matter only on GPUs that keep more pixels in flight with fewer registers.
`BAKED_LIGHT` is another matter: without it the vertex shader reads no lightmap rectangles and the driver drops the nine numbers it handed to every pixel for them.
A frame that names a baked area keeps it even while the bake isn't there, so a bake that arrives during play needs no new pipelines, and `SurfacePipelines` builds each mix both with it and without it, so neither does a level that brings the first baked area.
`OcclusionParts` and `ao_cuts.glsl` leave the screen bounce and the overhead occlusion out of the occlusion trace (see [Screen bounce](post-processing.md#screen-bounce)).
`TonemapParts` and `tonemap_cuts.glsl` leave the fringes, the speed blur and the soft blur out of the tonemap when their amounts are 0, and `FinishParts` and `finish_cuts.glsl` leave the split screen, the dissolve, wipe and iris, and the resize out of the finish when the frame has none (see [Cutting the unused effects](post-processing.md#cutting-the-unused-effects)).
`ShaderParts.Cut` drops a part from the kept set, and `ShaderParts.Constants` turns the kept set into the constants a pipeline is built with.
`PartPipelines` makes a pipeline for each mix of parts the first time a frame asks for it and keeps them all until the renderer goes.
Each constant is ANDed with the runtime check it guards, so the pipeline with every part kept is the shader as it was, and dropping a part never changes the picture.
A shader never writes `!PART` on its own: naga can't turn the `OpSpecConstantOp` that makes into WGSL.
`ShaderPartsTests` checks that every cuts file matches its enum and that no shader negates a part.

### Debug lines

Debug shapes ([debugging.md](../debugging.md)) reach the renderer as `FrameExtras.Lines`, a span
of 48-byte `LineDraw`s: two ends, a width in window pixels, a colour and how much shows behind
the scene. `DebugCanvas` breaks every shape into lines on the CPU, so a sphere is 96 of them,
and the renderer only ever draws lines. Labels never reach it: `UiWorld.Present` places
them with `Camera.Pixel` and draws them into the interface's own draw list, after the overlays.

`LinePass` draws them in the finish stage, after `FinishPass` and before the interface
overlay, so they are never graded, blurred, tonemapped or smeared by TAA, and they stay sharp
at any render scale. Each line is one instance of six vertices, read from a per-frame vertex
buffer that starts at 4,096 lines and doubles whenever a frame needs more. `line.vert`
projects both ends with the unjittered view-projection, clips the line against the near
plane, and widens it into a quad in pixel space, one pixel wider than asked for antialiasing,
with ends pushed out by half the width so corners meet. `line.frag` reads the scene's depth
itself rather than depth testing, because the depth buffer is at the scene size and the
window may not be. Where the scene is nearer, the line shows at its hidden share, 0.25, or
fully with `OnTop`. A little slack (0.4% of the depth with perspective, about 2 cm
orthographic) keeps a line drawn along a surface, and the half-pixel jitter TAA left in the
depth, from flickering behind it. Colours are sRGB as written and turned linear in the shader,
then blended premultiplied like the overlay.
The overlay, lines and grid overlays decode with the exact sRGB curve, the inverse of what the sRGB target writes, so a colour comes back as the same bytes; a 2.2 power would darken the darkest greys by several levels.

### Grid overlays

Grids drawn for the player ([grids.md](../grids.md)) reach the renderer as
`FrameExtras.GridOverlays`, a span of `GridOverlayDraw`s, and `FrameExtras.GridCells`, the
bits of the cells they cover. Each overlay names a window of cells, `Columns` by `Rows` from
its `First` cell, whose bits run row by row, 32 to a word, from word `Start`. A frame holds
at most 64 overlays (`GridOverlayBatch.MaxOverlays`) and 65,536 words, about two million
cells (`MaxCellWords`). Super's `ViewOverlays` builds both from the cells a game names, with
each window the smallest one round its cells, so a far-flung pair of cells costs the whole
rectangle between them.

`GridOverlayPass` draws them in the finish stage after `FinishPass`, under the debug lines,
so like them they skip grading, TAA and the tonemap, and they stay unlit. `GridOverlayBatch`
checks each overlay and works out a box on the grid round its window's cells, with a margin
for the lines on their outer edges, reaching `Depth` above and below the grid. Each overlay is
one instance of a 36-vertex cube stretched over that box, drawn with front faces culled, so
it still covers the screen when the camera is inside it. `grid_overlay.frag` reads the
scene's depth at its pixel, takes the point back onto the grid through `FromClip`, and
discards sky, points outside the box and anything beyond the depth. It finds the point's
cell and how far it lies in from each edge as `SquareGrid` and `HexGrid` do, with a hex
rounded in cube coordinates like `Hex.Round`, and reads the bits of the cell and of each
neighbour across an edge. Lines run along every edge of a covered cell; the fill fades in
over `Softness` from edges where the covered cells end, and the border runs inside those
edges. A square checks its four corners too, so lines meeting at a corner are capped and an
inside corner of the fill turns square.

The surface's facing and how much of the grid one pixel covers come from the depth of the
neighbouring pixels, not from screen derivatives, which mix in what lies behind at the edge
of something and leave a dotted rim. For each axis the shader takes the pixel before or the
one after, whichever side's next two pixels carry the depth on in a straight line: across a
flat surface the stored depth changes evenly on the screen, so that side is on the same
surface.
Taking the nearer neighbour instead goes wrong at a corner, such as a table's top meeting its edge, where the edge would seem to face up and the rim would come out dotted.

The scene's depth was drawn with TAA's shift of less than a pixel, a different one each
frame, and the overlays are drawn without it so they hold still. `FrameDrawer` hands the
frame camera's `Shift` to `GridOverlayPass.DepthShift`, and the shader reads the depth texel
nearest the shifted place, works out where that texel's ray really is, and carries its depth
to the pixel along the surface's slope from the neighbour chosen above. Steps to the next
window pixel come from the same slope, so they hold at any render scale.
Read straight, the depth would put every line on a slope up to half a pixel off, a different way each frame, and the lines would flicker.
Where the overlay's edge lies on the edge of a raised thing, such as a
table's top, the pixels along it still change from frame to frame, as which surface such a
pixel shows moves with the shift and the depth can't say where the edge really is. A surface facing more than 45
degrees from the grid's up fades the overlay out by 60, and the last fifth of the depth
fades too. A pixel's footprint softens every edge by one pixel, held to at most 16 times
the footprint on a surface facing the camera, so a surface seen almost edge on keeps its
lines. Colours are sRGB as written, made linear in the shader and blended premultiplied.

Because they read the scene's depth, overlays lie on anything in their box: the ground,
a raised deck, a character standing in it. They draw over glass and water, which write no
depth. The depth is at the scene size, so below render scale 1 their edges are as blocky
as the scene's, and the unantialiased edge of a raised thing leaves a one-pixel staircase.
The pass keeps per-frame buffers for the overlays and the cell words, each in its own bind
group. `SceneMarks` holds it with `LinePass` and points both at the scene's depth view.

### Motion vectors

The G-buffer pass writes how far each pixel's surface moved on screen since last frame
(`GBuffer.Motion`, `Passes/Motion.cs`). The vertex shader places each vertex twice: this
frame, and last frame, with last frame's model matrix, skin palette, swim
and wind time, seen by last frame's camera (`frame.previousViewProjection`). Both ends leave
out the anti-aliasing shift, so a still surface under a still camera writes exactly 0.

The encoding is two 16-bit floats in scene pixels, pointing from where the surface is now
back to where it was, with x to the right and y down the picture, as texture coordinates
run. Last frame's point is at `uv + motion / sceneSize`, so something moving right one
pixel a frame writes (-1, 0). Sky, where no draw writes, is cleared to (0, 0) and has a
depth of 0, so a reader works out the camera's motion there itself. A vertex that was
behind last frame's camera writes -60,000 (`MOTION_OFF_PICTURE` in `gbuffer_marks.glsl`), which
reads as off the picture. An upscaler such as FSR that wants camera motion in the sky has
to add it, since the target only holds what the draws wrote.

Last frame's placing comes from `MotionHistory`, keyed by `DrawItem.Key`, the game's name
for one thing it draws (Super passes the entity). Each frame it remembers each key's
mesh, matrix, swim and bone range, and gives a draw its last placing only when the key was drawn
last frame, every draw with that key this frame and last stands in one place (the parts of
one model do), the key's first draw has the same mesh as last frame (a model's parts share
one mesh, so a key reused for another model doesn't borrow the old one's placing).
A draw that had no bones last frame and has some now was in its rest shape, as one that starts to morph was.
Anything else, a draw with no key, one new
this frame, the first frame, the frame after a resize or render scale change, or after
anti-aliasing comes back on, has no history and moves with the camera alone.
Last frame's placing goes in a buffer beside the instance matrices,
set 0 binding 9, 96 bytes a copy (`PreviousInstance`), and last frame's skin matrices are
copied into the bone buffer right after this frame's, so the buffer holds twice
`Renderer.MaxBones`. Probe captures use no history. Glass and particles write no
motion.
A frame whose `ScreenTransition.Cut` is set forgets last frame's camera as well, so a camera cut reads as no motion rather than a jump.
[Motion blur](post-processing.md#motion-blur) streaks along the same vectors.

Games talk to the renderer with plain structs: `Renderer.Render(in FrameView,
ReadOnlySpan<DrawItem>)`. Meshes, textures and materials are created up front and
referenced by handles. A `DrawItem` is an index range of a mesh plus a material,
so one model shares a vertex buffer across its parts.

Models and meshes from `CreateModel` and `CreateDrawItem` also carry a bounding sphere
and up to four simpler versions, made while loading. Vertices that share a grid cell and
face the same way merge into one of them, so a simpler version is only another index
range, with no new vertices. Each frame, the camera and the shadow map each skip what
they can't see and pick the simplest version that strays by at most 1 pixel on screen
or 2 texels in the shadow map. `Renderer.Settings.MeshDetailScale` (`Graphics.Drawing.MeshDetail`) divides
both limits, so at 0.5 a version may stray twice as far. `DrawItem`s written by hand have neither, and always draw
in full.

A dynamic draw, from `CreateDynamicDrawItem`, is a mesh rewritten in place with `WriteDynamicDrawItem`, both extensions of `RendererAssets` in `RendererDynamicDraws`.
Its vertex and index buffers are made with room to spare and filled by the GPU layer's buffer writes, which land before the next frame draws.
The GPU layer puts a barrier between a write and the reads before it, so a frame still in flight draws the old triangles.
A write past the buffers' room makes new ones at least twice as big and lets the old ones go after the frames in flight.
The bytes go through the layer's pooled staging buffers, so a write the size of the last allocates nothing on the CPU or the GPU.
A write's indices must be whole triangles of the vertices it gives, so none reads what an earlier write left behind.
An empty write is allowed, and draws nothing.
It has no detail and no trace input, so it's never culled and always drawn in full.
`DrawItem.Revision` counts its writes, skipping 0 when it wraps, and is 0 for every other draw.
Shadow tiles key their casters by it, so a rewritten caster draws its tile again, and the trace scene leaves out any draw whose revision isn't 0, since a bottom-level structure is built once per mesh.
Super wraps it as `DynamicMesh`: `Write` copies into arrays it keeps, and `SceneRenderer` sends each unsent write after the frame's uploads and before its draws are made.
A dynamic mesh whose surface hasn't arrived isn't uploaded yet, so its write waits and goes with the upload.

### Fades

A distance fade and a swap between simpler versions are both dithered: a copy keeps a share
of its pixels, picked by a threshold from 0 to 1 per pixel, and the rest are discarded. The
share travels per copy in `GpuInstance.Swim.W` (`DrawItem.Dither`, read by `instanceFade()` in
`instances.glsl`), so it costs no new buffer and copies batched into one instanced call each
keep their own. 0 draws the copy whole. A share `f` above 0 keeps the pixels whose threshold
is below `f`, and one below 0 keeps those at or above `1 + f` (`fadeKeeps()` in
`material.glsl`). A swap gives the coarser version `+t` and the finer one `-(1 - t)`, so the two
keep complementary pixels and never both draw, or both miss, the same one. A distance fade
`k` scales both, `+t·k` and `-(1 - t)·k`.

Every view uses the same shares, worked out with the frame's `FadeRules` and measured
from the camera, so a shadow fades with what casts it. A draw's keep comes from
`DrawItem.Fade`, or else its material's (`MaterialTable.FadeOf`), at the middle of its bounds,
times `DrawItem.Opacity` (`FadeRules.Keep(rules, draw, center)`).
So an opacity is a fade that doesn't depend on distance.
With smooth fades off the opacity is a cut at 0.5.
A keep of 0 drops the draw before anything else is paid for it. With bounds, the coarsest
version that passes is found as usual, and when its error is within `CrossFade` (a quarter)
of the limit, the finer version is written too, just before it, so `selected` needs room for
twice the draws. The coarse version's share runs from 1 at the edge of that band to 0 at the
limit. The renderer's draw lists grow to twice the draws for this.

A dithered copy needs a pipeline that can discard, so `SceneDraws.HasHoles` counts any copy
with a share as having holes. That puts it on the cut-out pipeline (`CUT_OUTS`), keeps it out
of the depth-first pass, and splits it from solid copies of the same mesh in `SameLook` and
the number its look is mixed into. The G-buffer's threshold is interleaved gradient noise that moves each frame
(`frameNoise()` in `surface.glsl`), which TAA averages into a smooth blend. Shadow maps aren't
anti-aliased the same way, so `shadow.frag` uses the 4x4 ordered pattern it already uses for
glass, which the soft shadow filter blurs.
The pattern (`shadowDither` in `shadow_dither.glsl`, which a surface shader's shadow part reads too) is laid out from the world's origin in a sun's cascade, not from the map's corner: the map follows the camera in whole texels, so a pattern laid from its corner moved over the ground with it, and the shadow of glass or of a fading model flickered as the camera moved.
`frame.shadowSettings.w` carries the map's resolution for that.
A light's tile and the probes' sun map stay still, so their pattern is laid from their corner.
Glass doesn't dither: `transparent.frag` scales
its output by the share (`glassShown()`), the absolute value for either half of a swap, so
glass mid-swap shows each version by its share and isn't exact.

A soft edge is `GpuMaterial.SoftEdge`, at byte 276.
`glassShown()`
rebuilds the opaque scene's position behind the pixel from `sceneDepth`, as the refraction
does, and scales the glass by the distance to it over the soft edge, clamped to 1. The sky
(depth 0) is never near.

`Graphics.Drawing.Fades` is `RenderEffects.Fades` (bit 36). On the CPU, `FadeRules.Smooth` is off,
so a fade is a cut at its midpoint and no swap is cross-faded. The shaders learn of it
through bit 29 of `frame.off` (`OFF_FADES`), which is free in the uniform because
`DepthFirst`, the effect that owns bit 29, is only read on the CPU, so the renderer clears it
and sets bit 29 from `Fades` instead. `transparent.frag` reads it to drop the soft edge.
Probe captures draw the unselected list, so they never fade.

### Visibility ranges

A draw's own `VisibilityRange` (`DrawItem.Range`, from `Model.Range` or `ModelOptions.Range`) rides on the same shares as a fade.
`DrawBalls.Measure` works every draw's share out once a frame into `DrawKeeps`, and every view reads it from there, so a draw a range drops is dropped from the camera, the cascades, the light tiles, mirrors and pictures alike before any of them culls it.
`DrawKeeps` holds two shares a draw: one for views that see it, and one for shadow views (`DetailView.Shadow`), which is the first times `RangeRules.Shadowed`, the range's shadow fade.
`DrawSelection.Select` picks the array with `Keeps.For(view)`.

`RangeRules` travels in the frame's `FadeRules`, made by `FrameSwitches` from the camera's pixel scales.
`Sized` measures the draw's ball as size culling does, `2 * radius * (PixelsPerUnit + PixelsAtOneUnit / distance)` from the ball's nearest point, and keeps a share that runs from 0 at the draw's smallest size to 1 a quarter above it (`SizeBand`), so the draw dithers out instead of popping.
It is measured for the camera only, so a small draw leaves the shadow maps when it leaves the picture.
An endless ball or an `AlwaysDrawn` draw keeps 1.

`Swapped` is the swap with a merged stand-in.
A part with `GivesWay` keeps the fade's share `k`, and the stand-in with `StandsIn` over the same distances keeps `-(1 - k)` while it is partway in.
A share below 0 keeps the other end of the dither's thresholds, as the finer level of a detail swap does, so parts and stand-in keep complementary pixels.
Both measure from `VisibilityRange.SwapFrom` when it is set, in place of the draw's own middle, so the parts of a wide place and its stand-in get the same `k` on the same frame.
A stand-in partway in is written at one detail level, without the cross-fade between levels (`LevelChoice` takes `keep > 0`), since its share already uses the dither's other end.

A model's own levels (`ModelOptions.Levels`, a list of `ModelLevel`) ride on the same swap, with `LevelIn` and `LevelOut` in place of `StandsIn` and `GivesWay`.
`DressedDraws.Fill` measures each such draw from the eye to `ModelLevels.SwapFrom`, and dresses only the levels whose swaps reach that distance (`ModelLevels.Shows`): one, or two while it is inside a swap.
`ModelLevels.Level` gives each a copy of the draw with its own model, no mesh mask past the first, and a range whose `LevelIn` is the swap before it and `LevelOut` the swap after, both measured from the same `SwapFrom`.
`Swapped` keeps `-(1 - k)` for a level partway in and `k` for one partway out, as for a stand-in and its parts, so the GPU dither does the cross-fade and the levels the CPU left out never reach `DrawBalls`.
A middle level partway in keeps its in share and ignores its out fade, which `ModelOptions.Check` makes sure can't overlap.
`RenderEffects.SimplerModels` (bit 28) sets `RangeRules.LevelsOff` and makes `Fill` dress the model alone, so the first level keeps 1 and the rest 0 even for a draw made by hand with Rendition.
`SceneRenderer.CountModels` counts a draw as its `ModelLevels.Nearest` level, for `--profile`'s model list.

`RenderEffects.VisibilityRanges` (bit 61) sets `RangeRules.Off`, which makes `Sized` and `Shadowed` return 1.
`RenderEffects.MergedModels` (bit 62) sets `MergedOff`: a part keeps 1 and a stand-in 0.
With `Fades` off, a size is a cut at the smallest size and a swap a cut at the fade's midpoint, the same for both sides.

`DrawKeeps.Counts` counts the draws with a share of 0 by why (`RangeCounts`: too far, too small, no shadow), and `FrameDrawPicker` adds the camera's size-culled draws to the too-small count and its [occlusion-culled](#occlusion-culling) ones as hidden for `RendererStats.LeftOut`, which `--profile` prints.

### Occlusion culling

The window's view leaves out the draws hidden behind what its camera saw a few frames ago.
`OccluderCapture`, one of the `ViewStages`, records `occluders.comp` after the opaque stage: it shrinks the scene's depth to the 128 by 72 cells of `Occluders`, keeping the farthest depth of each cell (the smallest, as depth is reversed), into a storage buffer that is copied into one of four buffers the CPU reads.
`GpuDevice.Read` hands the bytes over without waiting, usually two or three frames later, so one buffer holds the newest depth that is back while the others are on their way, and a frame with every buffer on its way isn't captured.
The shader reads four pixels at a time with `textureGather`, and in an odd row or column the last read goes back over a pixel, so it never takes in the next cell's.
Each copy keeps the `OccluderCamera` (view-projection and eye) of the frame that drew it.

`FrameDrawer.WriteFrameData` calls `OccluderCapture.Hiding` before the draws are picked.
It takes the newest copy that is back and has `Occluders.Take` move it to the frame's camera in three steps.
`Land` unprojects each cell's middle with the old camera and projects it with the new one, several cells at a time with `Vector<float>`, and keeps the farthest distance of the cells that land together.
A cell isn't moved when the camera has gone more than a quarter of the way to what it saw (`Parallax`), since it may now be looking at the thing's back.
`Mend` fills a gap one cell wide between two neighbours at about the same distance (within `Similar`, 1.25 times), which is a surface whose cells spread as it came closer, and leaves a gap between a near thing and a far one, which is what the near thing was hiding.
`Spread` makes each cell as far as the farthest of the nine round it, a gap counting as endlessly far, because an edge isn't known closer than a cell.
A cell nothing landed in hides nothing, and so does the sky.

`FrameDrawPicker` puts the `Occluders` on the camera's `DetailView`, and `DrawSelection.Select` asks `Occluders.Hides` for each draw's ball after the view and size tests: the ball's rectangle of cells, and whether its nearest point is further than every one of them by `Bias` (2%).
A ball that crosses the camera's near plane or covers a gap is drawn.
A draw whose ball isn't hidden is tried again by its box, which `DrawBoxes.Box` gives: the `PartDetail.HalfSize` of the part round its centre, in the model's units, grown by what the ball was grown by for wind and swimming.
`Occluders.Hides` puts the box's eight corners on screen through the draw's transform and tests their rectangle of cells against the nearest corner, and draws a box with a corner behind the camera.
A part whose ball was grown for what bones do (`PartDetail.Grown`) has no box, and neither has a draw that is always drawn.
The hidden draws are counted in `RangeCounts.Hidden` for the profile.

Nothing is hidden in these cases:

- `RenderEffects.OcclusionCulling` (bit 63) or `Culling` is off (`FrameSwitches.HidesBehind`).
- The frame is a picture read back while waiting (`FrameCapture.Waited`, set by `Renderer.Capture`), so screenshots, recordings and the picture tests don't depend on earlier frames.
  The hidden debug view lifts this.
- No copy is back yet, or the newest is more than 8 frames old.
- The camera has no perspective (`OccluderCamera.HasPerspective`).
  `Hiding` then forgets every copy and the frame isn't captured, so a flat view pays nothing for occlusion culling.

A cut (`view.Picture.Transition.Cut`) or a frame that hides nothing forgets every copy, those on their way included, so a new shot never goes by the old one's depth.
Only the window's `ViewState` aims its capture; a picture camera's is made but never asked, so it records nothing.

`DebugView.Hidden` (`FrameSwitches.HiddenView`) outlines what was left out.
`ViewStages.Hidden` is the view's `HiddenMarks`, which `FrameDrawer` starts each frame and puts on the camera's `DetailView` only while the view is on and something can be hidden.
`DrawSelection` hands it each hidden draw, and it adds the twelve edges of the draw's box, or of a box round its ball, as `LineDraw`s with `Hidden` 1, so they show through what hides them.
`LinePass.Upload` copies them after the game's own debug lines, into one array only when a frame has both.
A picture read back while waiting hides things too while the view is on, so `--debug-view hidden --screenshot` shows the outlines.

The whole test costs about 0.1 ms of CPU a frame: about 0.07 ms for `Take` and the rest for the read and the balls.
In the Gallery example it hides 94 of 181 models from the overview (79 by the ball alone) and the camera's triangles fall from 34,720 to 6,994, with no change in frame time, as the scene is limited by its lighting.
The box test costs nothing that shows: Vista's 54,000 models take the same CPU time with it as without.
With 300 marble busts (4.3 million triangles) put in a room behind a wall, the G-buffer pass falls from 0.90 ms to 0.21 ms.
A lossless recording of a fast turn through the Gallery with the waiting rule lifted, up to 72 draws hidden a frame, is the same in every pixel as one with the switch off in 359 of 360 frames.
The one frame differs by a single level in a strip where a doorway seen edge-on leaves a gap a tenth of a pixel wide: the depth the map was made from missed the gap and that frame's anti-aliasing shift caught it.
Compare such recordings losslessly (`-qp 0` in `VideoFile`), as the usual encoding spreads one changed frame over the ones round it.

Not yet:

- It tests on the CPU against a copy that is frames old. GPU-driven drawing (issue #28) would test against this frame's depth in two passes and cull shadow casters too.
- A thing that stops hiding while the camera holds still isn't noticed until the next copy is back.

### The unlit and wireframe views

`DebugView.Unlit` (`FrameSwitches.Unlit` is `UnlitView.Filled`) shows the G-buffer's base colour in place of the lit scene.
The frame is drawn as usual up to the G-buffer, grass and decals included.
Then `FrameRecorder.RecordShown` runs `UnlitDebugPass` in place of the reflections, the lighting pass and everything `BlendStage` draws.
`unlit_debug.frag` writes the base colour into `Hdr`, or `(0.25, 0.35, 0.55)`, the trace view's miss colour, where the depth is 0.
It reads the two textures through the lighting pass's group, so it has no group of its own and works on every backend.
The colours reach the screen as the trace view's do: all three views set bit 30 of `frame.off` and leave out the same effects (see [The trace debug view](ray-tracing.md#the-trace-debug-view)).
The shadow maps and the probes are still updated, so the lit scene is right on the frame the view goes off.
`BlendStage.RecordPools` still steps the simulated particles, though none is drawn, so they have carried on by then too.

`DebugView.Wireframe` (`UnlitView.Lines`) is the unlit view with the G-buffer drawn as lines.
`RenderPipelineDescription.Lines` draws each triangle's edges: Vulkan's `PolygonMode.Line`, which needs the `fillModeNonSolid` device feature, and Direct3D 12's `FillMode.Wireframe`.
`GBufferPass` keeps a second `SurfacePipelines` made with it, built the first time a frame asks, and `Use` picks between the two each frame.
Only `Record`, the camera's own G-buffer, draws with it: `RecordBegun`, which the overhead capture draws through, stays filled, so what a game's compute reads doesn't change with the view.
So every surface shader, cull mode and kept part has a line pipeline too, made as it is first drawn.
The view also sets `RenderEffects.OcclusionCulling` and `DepthFirst` off for its frames, since a wall drawn as lines hides nothing and filled depth would hide the lines behind it.
It sets `Particles` off as well: particles that collide would fall through a floor whose depth is only lines, so the pools let go and start again with the lit scene.

`GpuInfo.NoWireframeReason` says why a device can't: `no fillModeNonSolid` on Vulkan without the feature, and always on WebGPU, which has no such mode.
`TakeDebugView` throws an `InvalidOperationException` that names it, as it does for the trace view.
Super asks `GameArguments.DebugViewError` before anything plays, so `--debug-view wireframe` exits with code 1 on such a desktop GPU, and `WindowFrames.RendererSettings` drops a game's `Graphics.DebugView = DebugView.Wireframe` to `None`.

Not yet:

- Lines for the passes that keep their own pipelines, such as grass and decals.
- Wireframe over the lit scene, which needs the lines drawn after lighting instead of into the G-buffer.

### Merged meshes

`ContentModels.Merged` adds a `MergedItem` to the content's items: the parts' sources (a cooked model's name or a `GeneratedMesh`), each with its world matrix and tint, plus the `MergeOptions`.
It checks the parts on the main thread, so a built-in shape, a dynamic mesh or an unloaded model fails where it was asked for.
`ItemReads.Prepare` turns it into a `GeneratedMesh` on the load thread with `MeshMerge.Merge`, and from there it uploads like any mesh made in code, with detail levels and a trace structure of its own.

`MeshMerge` reads each distinct source once into `Piece`s, triangles of one colour in model space.
A cooked model's piece takes its material's colour, times the average of its colour texture when it has one, and glass and cut-out materials give no piece.
Each piece is thinned with `MeshThinning.OnGrid`, which snaps vertices to a grid of `Divisions` cells along the piece's longest side and drops the triangles that collapse.
`MergeBuilder` then moves every piece to its place and gives its vertices one texel of a palette texture, a small square of the distinct tinted colours read with nearest filtering, so parts of many colours share one material and one draw.

Not yet:

- The palette holds colour only, so there is no atlas of the parts' textures.
- The merge isn't cooked or cached, so it runs on every load.

Model files often link only colour and normal maps. Each model's
`<file>.cook.json` sidecar connects the remaining textures and sets material
values. The surface texture holds metalness in red, roughness in green
and opacity in alpha.

A cut-out's opacity is the colour texture's alpha times the colour's alpha times the
surface texture's alpha. Asset packs and glTF keep leaf alpha in the colour texture, so
it works without a surface texture. The model cooker fails when a cutoff can't cut: no
pixel has alpha below it, or none has alpha above it. A `foliage` rule is for a tree's
leaves. It points the normals out of the crown, so the crown is lit as one shape and
not as a pile of separate cards (unless the rule says `"crown": false`, which keeps the
model's normals, for ivy and grass whose leaves aren't one shape), draws both sides, and keeps back faces from flipping
their normal. The lighting pass then lets sunlight through the leaves from behind, by the
material's own translucency. That rides in `GpuMaterial.Transmission` (`GpuMaterials.Transmission` picks it), which subsurface
uses for its own and foliage can share since the two exclude each other, and `writeSurface`
writes it negated into the clearcoat channel (`foliageChannel` in `gbuffer_marks.glsl`, never above `-1/1024` so 0
still reads as foliage). The lighting pass reads the size of a negative channel back as the
translucency.

Copies are drawn instanced. `SceneDraws.Batch` groups a pass's opaque and shadow draws
by mesh, part, material, tint and ghost, and each run of draws that match is one
`vkCmdDrawIndexed`. The order is safe because the depth test
decides what shows. Glass is sorted by `TransparentPlan` and drawn one at a time. Each copy's model
matrix and swim go into the frame's `InstanceBuffer` (set 0, binding 2, `GpuInstance`, 80 bytes,
`instances.glsl`), and the vertex shaders read them by `gl_InstanceIndex`. The swim is the
copy's because each fish of a shoal is at its own point in the stroke.
As a push constant it would make every fish its own draw, which costs a shoal several times the CPU time.
The buffer grows before a frame is recorded, sized from the selected draws. The
push constants hold only what copies share.

The draws themselves aren't sorted (`DrawOrder.Group`). Each draw's look is mixed into one
64-bit number, which finds the look in a small open-addressed table that lives for the call,
where the draw is compared with the look's first draw (`SameLook`) and counted. Only the
looks are sorted, by mesh, the part's first index, the mixed number and where the look first
came, and there are few of them: thousands of draws are often a few dozen looks.
Each draw then goes straight to its place in its look's run, in the order it came.
So a mesh is bound once and its parts are drawn in the order the mesh holds them.
The part's order matters: in mixed-up order the parts overdraw each other, and the G-buffer gets noticeably slower.
For a skinned character with no swim, `GpuInstance.Swim.Z` holds the first bone as an exact integer in a float.
The camera, mirror and shadow shaders read that offset when `firstBone` is -2 and supply a zero swim.
The instance stays 80 bytes and motion history still carries the previous offset separately.
A character that also swims needs all three swim values, so its first bone stays in the push constants and the grouping key.
Grouping this way is much cheaper than sorting every draw.
Coplanar surfaces can trade places in a depth tie, which changes a tiny share of pixels very slightly.

A shadow pass writes only each copy's `GpuInstance` (`InstanceBuffer.AddPlacings`), since
`shadow.vert` reads neither where a copy stood last frame (binding 9) nor its lightmap
(binding 10). Those slots keep whatever an earlier frame wrote, which nothing reads.

A frame has many views: the camera, the sun's cascades and every light's shadow tiles. What
a view needs of a draw before it looks at the draw itself doesn't depend on the view, so
`DrawBalls` measures it once a frame into arrays that stand side by side: the ball round the
draw, its radius without the wind's sway, how much its transform stretches it, and how much
of it the frame's fades keep. `DrawSelection.Select` walks the balls, so a view reads 16
bytes for a draw it can't see and never touches the draw's 176. `DetailView.CanSee` holds
its six planes as four `Vector256<float>` rows and tests a ball against all of them at once.
Measuring once instead of once per view roughly halves the cost of picking.
A draw a view keeps is still copied whole, which is most of what is left of the cost.

`DrawBalls.Measure` runs in a `SideWork` of its own while the render thread plans the light probes and the reflection capture (`DrawMeasurer`), when the frame has at least 2,048 draws.
Both only read the scene, and the uniforms, which need both, wait for it.

The camera's and the shadows' draws are picked at the same time, on up to three cores.
`FrameDrawPicker.Select` has `ShadowPicker` start one `SideWork` for the sun's cascades and one for the lights' tiles, and picks the camera's draws itself meanwhile, the occluders included.
Each writes only lists of its own and only reads the draws and `DrawBalls`, so the lists are the same as when one thread picks them one after another.
A `SideWork` is one thread pool item made once, so starting it allocates nothing.
When no other core has begun it by the time the camera's draws are picked, the render thread does it, so a busy machine is no slower than one thread.
In a browser, which has one thread, that is always so, and it is for shadows with fewer than 2,048 draws to try, which take less time than waking a core.

Not yet:

- The motion history runs on the render thread, after the probes' plan and the measuring.
- The lights' tiles are picked one after another, on one core.
- The command list is recorded on the render thread.

The G-buffer pass draws depth first where that pays (`DepthFirst` in `SceneDraws.cs`).
Without it, a big model with nothing culled makes the pass bound by its pixels, shading surfaces that later ones cover.
So `SceneDraws.Record` runs two rounds inside the one render scope. The
first draws the chosen batches with a pipeline that has no fragment shader and writes no
colour, only depth. The second draws every batch to be shaded, and the chosen ones use the
"shown" pipelines (`PipelineDescription.DepthDrawn`): depth compare `Equal`, no depth write,
so only the surface that shows runs its fragment shader. Each batch's copies go into the
`InstanceBuffer` once and both rounds read them. `gbuffer.vert` declares
`invariant gl_Position`, so the two pipelines land on the same depth to the bit.

The first round costs by the triangle and saves by the pixel, so a batch is chosen only when
its triangles are large on screen: `DrawSelection.PixelsCovered` gives the disc its bounding
ball shows as, capped at the picture's size, and it must reach `DepthFirst.PixelsPerTriangle`,
8 pixels for each triangle.
Drawing everything depth first speeds up a scene of large triangles but slows down one of millions of small ones; the threshold keeps the gain and avoids the loss.
A material with holes (`SceneDraws.HasHoles`: a cutoff, a dithered fade) is never chosen, since only its own fragment shader knows its depth.
It draws in one round, tested against the depth already there.
Two surfaces in the very same plane both pass `Equal`, so the later of the two shows. Probe and reflection captures and the shadow passes don't draw
depth first. A surface shader must not discard pixels of a material without a cutoff: it
never could in the solid pipelines' early depth test, and here it would leave a hole.

A draw's tint rides in its push constants and multiplies the material's colour in
`writeSurface()`, so every surface shader gets it, and copies of one textured model can
each have their own hue.

A ghost rides in the same push constants, as a colour and an opacity, with opacity 0
meaning no ghost. `writeSurface()` then keeps only the surface's normal and writes one
matte colour with a little of it as emission (`GHOST_GLOW` in `material.glsl`), so a
ghost reads the same over any material and in shadow. A ghost picks its pass by its own
opacity, not its material's: solid ghosts go to the G-buffer and see-through ones to
the glass pass, where `transparent.frag` does the same swap. `SceneDraws.Belongs`
decides this, and keeps ghosts out of the shadow maps. Glass that isn't a ghost casts a
shadow.

glTF files (`.glb`, `.gltf`) carry more of this themselves, so the model cooker reads their
embedded images, the link to their metal and roughness texture, and their colour,
metal and roughness values. glTF keeps metalness in blue, so the cooker moves it to
red. A rule in the sidecar still wins over the model file. The renderer has one
UV set, and the cooker keeps the first. That's fine for the adventurer model, whose four
sets are identical.

Shadows blur with distance from the object casting them: the lighting pass finds
how far away the blocker is, then widens its sampling to match, by the sun's size
(`ShadowSettings.LightAngle`, from `view.Lights.Shadows`' `sunSize`). The game says
which area the shadow map covers through `FrameView.Shadows`. A smaller area gives
sharper shadows, so the sample fits it to the model. A wide outdoor scene asks for up
to four cascades, each a ball three times the radius of the one before.
`Renderer.Settings.MaxShadowCascades` (`Graphics.Shadowing.ShadowCascades`) caps how many are drawn, keeping the
nearest, so a lower setting gives up the far shadows and keeps the near ones as sharp.
A radius of 0 draws no map, and `view.Lights.Shadows(0f)` asks for that: `FrameMaker.FrameShadows` keeps it 0, where an orthographic view widens any other radius to what it shows.
The blocker search spans a fifth of the sun's size across the map, and at most 0.75 metres across the ground (`MAX_SEARCH_METRES`), which also caps how wide a shadow's edge blurs.
Its sixteen taps are spread over the whole disc, so without the cap a large radius or a late cascade puts them further apart than a crate is wide, and they step over the blocker at some turns of the filter: its shadow came out speckled, or went missing.
A sun so small that the blocker search spans only two texels each way, as one of size 0 does, has the 6 × 6 texels its taps can reach read first, with nine gathers, and a point none of them blocks is lit without the search's sixteen taps.
Most of a sunlit picture has no blocker that near, so a hard sun's shadows cost less, and the picture is the same: the search would have found nothing either.
With `Graphics.Shadowing.SoftShadows` off (`RenderEffects.SoftShadows`) there is no search: four hardware-filtered compares half a texel each way, against the point lifted two texels and half a texel's slope, so every edge blurs over a texel or so. The lights' shadows take the same filter in `localShadow`.

`SunShadows.FitCascades` lays the balls along the view. `ShadowCascades.Spread` reads how far a
frustum corner leaves the view axis per metre of depth, and `ShadowCascades.FitSlice` finds the
deepest slice of the frustum, starting where the last one ended, whose corners still fit in
a ball of the cascade's radius. The ball's size never depends on the camera's angle, and
`CreateMatrix` snaps its centre to whole texels in the light's view, so edges don't crawl
as the camera turns or moves. An orthographic view, and a probe's capture, keep every ball
centred on the target instead. The light's depth range reaches past the ball towards the
sun at least as far as a ball round the target would, so a tall caster just out of view
still shadows the ground in front of the camera. It also reaches far enough to take in
every draw whose ball overlaps the column the map sees towards the sun
(`ShadowCascades.CasterReach`, over the balls `DrawBalls` measures each frame), so
a tree out of frame still dapples a wall in it. A caster can stretch the reach to no more
than 64 radii (`ShadowPass.MaxReach`).
A caster further up-sun than that casts no shadow into the cascade, so the limit is far: at six radii a tower or a hill under a low sun lost its shadow inside the near cascade and kept it in the next, a line that moved with the camera.
The map's depths are 32-bit floats and lose about a ten-millionth of the reach to rounding, which at 64 radii is still a fiftieth of the two texels a 4096 map lifts a point by.
A longer reach spreads depth thinner, and
`FrameUniforms.ShadowBlock.ShadowDepthScales` carries the ratio so the shaders scale their bias to match.

The lighting pass picks the first cascade a point falls inside. In the outer tenth of a map
(`ShadowPass.HandOver`) a point uses the next cascade with a chance that grows towards the
edge, so the seam turns into noise that temporal anti-aliasing smooths. Shadows fade out
with distance over the last 15% of the furthest slice (`ShadowPass.FadeShare`) and near the
edge of the last map. The shadow pass draws each cascade into its own layer of the same
depth image, with its own culling and detail choice. Anything outside the last cascade, in
depth as well as sideways, counts as lit.

The image is `ShadowPass.Resolution` texels square, 2048 unless `RendererOptions.ShadowResolution`
or `Renderer.Settings.ShadowResolution` (Super's `Graphics.Shadowing.ShadowResolution`) asks for 1024 or 4096.
A change takes effect at the start of the next `Render`: the renderer waits for the device to
go idle, `ShadowPass.Resize` replaces the image, and `FrameTargets.WriteDescriptors` points the AO,
lighting and particle sets at it. That rewrite also drops a held transition picture, as a
window resize does. The texel size feeds `CreateMatrix`'s snapping, the normal offset and the
shadow passes' detail choice.

Contact shadows (`contactShadow` in `sun_shadows.glsl`) cover the centimetres the maps can't.
For the sun with the shadow, the lighting pass walks 12 steps along the light over
`ShadowSettings.ContactLength` metres (`FrameUniforms.ShadowBlock.ShadowFade.w`), from a random offset
per pixel and frame that anti-aliasing averages. Each step is projected with the camera's
matrix and `depthGap` compares its linear depth with the depth buffer's. A step more than
0.02 m behind what the camera sees there is blocked, unless it's more than 0.15 m behind
(`CONTACT_DEPTH_LIMIT`). Contact shadows are only for the last centimetres, where the map is
too coarse. A surface further in front is a nearer object passing in front, not something
touching, and the maps' PCSS already shadows it. Counting it would draw a dark halo round
everything in front of a wall, and would let each leaf of a plant shadow the ones behind it
on screen. A fixed limit, rather than one that grows with the length, keeps both away
however long the ray is. Foliage (a negative shared G-buffer channel) gets no contact
shadows at all, because the depth buffer holds only its front leaf. A hit in the last
quarter of the ray fades, and the whole effect fades over the outer tenth of the first
cascade's map (the length of the point's x and y in its matrix) and stops past it. The
result multiplies the PCSS visibility. The length is 0, so the walk is skipped, when
`RenderEffects.ContactShadows` is left out and during probe captures
(`ShadowCascades.ContactLength`), and the sun's shadows left out skip it with the rest.

One sun casts the shadows: the one the game marks with `shadows: true`, or else the first
(`FrameMaker.ShadowSun`).

Point and spot lights are clustered. `LocalLights` culls the frame's lights against
the camera (the same `DetailView` planes as models, with a far plane at the furthest
reach), and the cluster shader splits the view into 16 x 9 tiles and 24 slices in depth,
spaced exponentially from the nearest any light or [reflection probe's box](lighting.md#reflections)
reaches (no nearer than the camera's near plane) to the furthest, or evenly for an
orthographic camera. One thread per cluster tests every light's sphere against a sphere
round the cluster's box, and a spot's cone too, and writes up to 256 indices, 16 bits
each, after a count and two words of reflection probe bits per cluster. The lighting pass,
glass and particles read only their pixel's cluster. Each light is an 80-byte
`GpuLocalLight`: position and range, radiance and its first shadow tile, direction and
the cosine of the outer angle (-2 for a point light), and the fade's scale, the
light's radius, its volumetric strength, and in one float whether it casts a shadow, tile or not,
and its [shadow mask](bakes.md#drawing-a-bake) channel (-1 for none), and last its drawn falloff and wrap. A light reaches a point as `(1 + r²) / (d² + r²)` times its windowed
falloff: plain inverse square far away, 1 at a metre whatever the radius, and no more
than about `1 / r²` close up, so a torch on a wall lights the room without blowing the
wall out.

A light with a `LightFalloff` dims by a drawn curve instead: `falloff.x` in `light_data.glsl` is its exponent, and 0 there means the physical falloff, so a light that sets nothing takes the path above unchanged.
`localLightReaching()` holds both, so the lighting pass, glass, particles, the probes and the volumetric fog agree; the baker has its own copy of the physical one and doesn't read the curve.
`Wrap` is `falloff.w`, and only the lighting pass reads it: `shade()` in `lighting_shade.glsl` takes it for the diffuse angle (`wrappedAngle()`), and a wrap of 0 gives the plain cosine.

A spot's `LightCookie` is kept as 128 x 128 bytes at the front of the frame slot's light buffer, ahead of the lights, in one of 16 slots (`COOKIE_SLOTS` in `light_data.glsl`).
A buffer rather than textures, so glass, particles, the probes and the fog read it through `localLightReaching()` with no new binding.
`LocalLights.Prepare` gives each different cookie the next slot, and `LocalLightShadows.WriteCookies` copies one only when that buffer's slot held another.
`GpuLocalLight.Cookie` holds the picture's right axis, scaled so the picture spans the outer angle, and one more than the slot, so 0 is no cookie.
The baker doesn't read cookies, and they aren't in a light's bake hash.

The frame's light limit and daylight fade are one vec4 at the end of the frame uniforms, `lightResponse`, all zero when the frame asks for neither (`LightResponse.Pack`).
At the end, so no other offset moved.
A limit that counts the surfaces' own light stores its most as a negative number, so the flag takes no room; the shaders read its size with `abs()`.
`lighting.frag` adds up the light that falls on the pixel, counted in times the base colour it shows: the soft light, each sun and each local light over π.
The fade reads the suns and the soft light before occlusion, ahead of the local lights' loop, and scales every local light by it.
The limit reads the whole sum after the loops and scales what the lights and the soft light added to the colour, leaving the reflections, glow and toon rim, which it takes from the colour first.
With both off no sum is kept and the colour is added up exactly as before.
Where the fade is complete the local lights' loop is skipped.

A surface shader's `lightSurfaceAt(position)` writes the offset to that place into the baked target's rgb, which is free on a pixel that isn't lightmapped.
`lighting.frag` adds it to the pixel's position for the suns' and the local lights' falloff and shadows only; everything else reads the pixel's own position.
The shadow filters turn by noise, so pixels lit at one place take their noise from that place (`sharedShadowNoise`) and get one shadow between them.
That noise holds still from frame to frame: the pixels of a block change together, which anti-aliasing can't average, so moving noise would make the block flicker.

A surface shader's `takeDaylight(share, shadows)` writes the two into the mask target's red and green, free on such a pixel as well, and `daylightTakenOf` in `light_data.glsl` reads them back as 1 for a lightmapped pixel.
Its `takeSunlight(share)` writes the mask's blue, which `daylightTakenOf` multiplies by the red into the share of the suns' light, so the soft light reads the red alone.
`lighting.frag` scales the suns' light and the soft light, the probes' as well as the sky's, by the share before the local lights' fade measures them, and the shadow map's and the contact shadow's shade by the other; `overhead_light.frag` does the same for the suns.
The mirror's and the probes' captures light with shaders of their own and don't read it.

A material with `MaterialFlags.NoLightShadows` is left out before the local lights' shadow tiles pick their draws (`NearDraws.Begin`), ahead of the tile cache, so it neither casts nor makes a tile redraw. The suns' shadows don't read the flag.
`MaterialFlags.NoShadows` is dropped from the tiles the same way, and from each of the sun's cascades as its draws are picked (`ShadowCasters.Keep`), so the cascades' triangle count leaves it out.
The cascades aren't fitted to it either: `DrawBalls.Casters` leaves it out.
`SceneDraws.Belongs` keeps it out of the probes' rasterized sun shadow too.
The traced scene doesn't read the flag, so traced probes, lightmap bakes and the baked shadow mask still count the material as a blocker.

Shadows share one depth atlas in tiles of 64 to 512 pixels. Each shadowed
light asks for a tile as wide as its reach looks on screen, rounded up to a power of
two. A light keeps last frame's size,
under its key, until it wants under 0.4 or over 1.2 times it, so a light near the line
doesn't flicker between sizes. When those sizes don't all fit, `ShadowTileSizes` caps
every light at the largest size at which they do, and raises the cap again only once
they fit at the next size in three quarters of the atlas, so a light at the edge of
fitting doesn't have every tile drawn again. Only when they don't fit at 64 either do
the lights smallest on screen get no shadow. A point light takes six tiles, one per cube face, and a spot
one. The tiles are laid out biggest first along a Z-order curve, which packs powers of
two with no gaps, and tiles of one size go in the order of their lights' keys, so a light
keeps its place from frame to frame.
The atlas starts 1024 texels across and grows to 2048 and 4096 when the tiles need it (`SceneLighting.GrowAtlas`), which waits for the GPU once each.
Tiles get their sizes as if it were 4096 already, so a smaller atlas never costs sharpness.
An unstable sort on size alone would shuffle lights of one size between frames, which redraws their kept shadows.
Each tile's projection is widened by three texels so the soft filter
doesn't read across its edge, and its depth is reversed with the light's range at 0. The
shadow pass draws the tiles in one render pass, a viewport each, with its own culling
and detail choice, and the shading is the sun's blocker search and filter scaled to a
light 0.8 times its radius wide (`SHADOW_WIDTH_PER_RADIUS`). Glass and particles take the lights without shadows.
A pixel takes 8 samples to search and 8 to filter while anti-aliasing averages its frames, and 12 and 16 with it off, where the grain would show.
Where every sample of the search is blocked the point is in full shadow, and where none is it is fully lit, so neither filters.
Keeping each atlas block's nearest depth to skip the search was tried too: it took 2% off the lighting pass and added 16% to the shadow pass and a third to the atlas.

The atlas keeps its depths from frame to frame, and a tile is only drawn again when what
it would draw changed. `ShadowTileCache` hashes each tile's matrix and place in the atlas
with what its casters show the light: mesh, index range, transform, swim, cross-fade
dither, and the material's `MaterialFacts.ShadowShape`, a hash of its opacity, cut-off, their
textures and its flags, so a material that only changes colour keeps its shadows. `LightShadowTiles` picks each
tile's draws and asks the cache, and records the tiles to draw.
`NearDraws` first leaves out the draws whose materials cast no such shadows, once a frame with any tiles, and then finds those in reach of each light, once for all its tiles, so a frame of many lamps doesn't try every draw for each of a lamp's six faces.
It runs on the core that picks the tiles, after the draws are measured, and only reads them.
A tile
matches the hash that its own place held last frame, and a place no tile used last frame
is drawn again, since another tile may have drawn over it. A tile with a skinned caster,
or one that sways in the wind, is drawn every frame, as those move on the GPU with nothing
in the draw changing.
So is a tile with a caster whose shader moves its vertices, unless the frame holds that shader still (`MovingShaders`, see [surfaces](surfaces.md)). Destroying a mesh, texture or material, or reloading shaders, bumps
a count (`ShadowWorld`, in `SceneStores`) that forgets every tile, as a handle may come back for something else. A drawn
tile is cleared over its own square by drawing the far plane across it (see [GPU layer](gpu-layer.md#gpu-layer)),
and the pass loads the rest.
When no tile needs drawing, the pass and its barriers are skipped.
The cache keeps one hasher, reset for each tile, and one array of the casters' keys, hashed in one go, so once that and its tile maps have grown, checking the tiles allocates nothing.
`--profile` prints the count as "Light shadow tiles".

Two frames can be in flight. Render targets are shared between frames, and
pipeline barriers order the access; per-frame state is limited to command
buffers, sync objects and the uniform buffer.

### Effects left out

`FrameView.Off` is a set of `RenderEffects` the frame skips, filled from Super's `Graphics`.
A skipped pass records nothing but still calls `GpuTimer.Mark`, since the timer's pass names
are fixed. Where the GPU has `pipelineStatisticsQuery`, the frame's timer also counts the
vertex, fragment and compute shaders each pass runs, with one pipeline statistics query a pass
begun and ended at the marks. Marks go only between render passes, since WebGPU writes
timestamps only there and a query can't begin or end inside one. `Renderer.Stats.GpuWork` hands them out beside `GpuTimes`. A skipped
pass counts exactly zero, while a pass that still runs counts every shader, even those that
return at once, so `EffectsOffGpuTests` checks each switch by its count, not its time. Every image a later pass binds must still be in a valid layout, so a skipped
pass moves its output from `Undefined` to `ShaderReadOnlyOptimal` instead (the sun's shadow
map, the blurred AO, bloom's result). The contents are then undefined, so the shaders that
bind them read the same set from `FrameUniforms.CountBlock.Off` (`frame.off` and `isOff()` in
`common.glsl`) and don't sample them: lighting takes AO as 1 and no traced reflection, and
tonemapping skips the bloom mix. The sun's shadows off sends no cascades, so lighting counts
every point as lit, and light shadows off hands out no atlas tiles, so every light's tile is -1.

Without anti-aliasing the camera isn't jittered, and bloom and tonemapping read the HDR image
in place of the resolved one. Those descriptor sets can't change while a frame is in
flight, so the switch waits for the device to go idle once and rewrites them. Traced
reflections still need last frame's picture, so the HDR image is copied to history instead
of the resolved one. With reflections off too, nothing is copied and history counts as
stale. Vsync switches by remaking the swapchain on the next frame, after waiting for the device
to go idle once. The scene's targets are kept when the window's size didn't change, so the
anti-aliasing history carries on and the picture is the same as it would have been with no switch.

`RenderEffects.Materials` skips no pass. It's read where surfaces are written: `writeSurface()`
in `surface.glsl` writes `PLAIN_COLOR` and `PLAIN_ROUGHNESS` from `common.glsl`, no metal, full
AO and the mesh's own normal, after the surface shader has run, so every custom material is
covered with no change of its own. Emissive and foliage translucency are kept, and a cut-out
still discards before it gets there. `transparent.frag` keeps the surface's alpha but takes the
plain colour and roughness, and samples the scene straight behind with no refraction or frost.
Ghosts are left as they are, since they're already a flat colour.

`RenderEffects.WearAndDirt` skips no pass either. `applyLayers()` returns before reading the
mask texture, so the surface keeps its own colour and roughness. It is bit 10, after
`LightProbes` and `MultiscatterSpecular`. Probe captures and traces draw no wear or dirt, so
it is in neither `Reflections.LightingHash` nor the light probes' lighting key, and flipping it
updates no probe.

Bits 19 to 28 skip no pass either; each is read where its effect is made:

- `HeightMaps` (bit 19, `OFF_HEIGHT_MAPS`): `parallaxUvIn` in `surface_parallax.glsl` returns the uv as
  it is, after taking the screen derivatives, so custom shaders that call `parallaxUv` are covered
  too. Puddles still read the height texture to sink into grooves.
- `Specular` (bit 20, `OFF_SPECULAR`): `lighting.frag` sets metallic, the clear coat and f0 to 0
  after the puddle water's f0, and skips the trace, the reflection lookup, `environmentBrdf` and
  the multiscatter compensation, so the environment's specular is 0 at no cost. With f0 at 0,
  `shade()` gives no highlight and the full diffuse with no change of its own. `transparent.frag`
  does the same with its f0, so glass has no reflectance and its coverage is its opacity.
- `EnvironmentLight` (bit 21, `OFF_ENVIRONMENT_LIGHT`): every read of the sky's irradiance and
  reflection cubes outside the probes goes through `skyIrradiance` and `skyReflection` in
  `common.glsl`, which return `frame.flatIrradiance` and `frame.flatReflection`. Those are the
  mean of each cube's six face centres at its coarsest mip, which `CubeCentres` copies into a
  host-visible buffer at the end of each update, in the same command buffer, so reading them
  waits for nothing and the switch costs no lookups at all. After an update recorded in a
  frame, they are the last finished update's. Working it out per pixel would take six lookups
  and make the lighting pass slower with the switch off than on. `probe_trace.comp` and
  `probe_fold.comp` still see the real sky, so the bounce keeps its colour.
- `Emissive` (bit 22, `OFF_EMISSIVE`): `writeSurface()` zeroes `surface.emissive` after the surface
  shader has run, and after ghosts have returned with their glow. `transparent.frag` zeroes the
  material's emissive before the ghost's is set, and `probeRadiance` in `probe_light.glsl` leaves
  it out, so neither captures nor traced probes see glows. Bakes keep theirs.
- `Vignette`, `Grain`, `Sharpening` and `ColorGrading` (bits 23 to 26), and `ColorLut` (bit 42), work
  on the CPU: `PostGrade.Without` sets the matching `PostSettings` to neutral before
  `FrameUniformWriter` packs them and `GradeLut.Take` keys the bake on them, and `finish.frag`
  already skips the sharpening work when its strength is 0.
- `ChromaticAberration`, `SpeedBlur`, `Flashes` and `ScreenEffects` (bits 43 to 46) work on the CPU
  too: `PostGrade.Without` zeroes the matching amounts of `PostSettings.Screen`, and `ScreenEffects`
  keeps only the fade. The shaders skip each effect at 0, so none needs a shader flag. See
  [Screen effects](post-processing.md#screen-effects).
- `LensFlare` (bit 47) skips the flare in `LensFlarePass.Take`, as an intensity of 0 or no light
  on screen does: neither the visibility nor the draw is recorded, and the flare's target is
  cleared once so the tonemap adds nothing. See [Lens flare](post-processing.md#lens-flare).
- `Paint` (bit 48) makes `PaintConstants.For` return null, as an amount of 0 or a debug view does,
  so `PaintPass.Record` records nothing. See [Paint](post-processing.md#paint).
- `PlanarReflections` (bit 53) makes `PlanarStage.Plane` null, so the frame has no mirror:
  `PlanarStage.Record` draws nothing and `frame.mirrorPlane.y` is 0, which the lighting reads as
  off. See [Planar reflections](lighting.md#planar-reflections).
- `Culling` (bit 27) makes `DetailView.CanSee` true for every ball, for the camera, the
  cascades and the light tiles alike. `SimplerModels` (bit 28) hands `DetailView` a `MaxError`
  of 0, which no simpler level meets, since every level's error is above 0.
- Size culling (`SizeCulling`, bit 58) leaves out a bounded draw whose ball is narrower on screen than `RenderSettings.SmallestPixels`, measured as `2 * radius * (PixelsPerUnit + PixelsAtOneUnit / distance)` from the ball's nearest point, as the levels measure size.
  `FrameSwitches.SmallestPixels` is 0 with the switch or `Culling` off, and every `DetailView` (camera, mirror, overhead, cascades, light tiles and pictures) takes it. A cascade or light tile measures in its own texels, so a caster leaves its shadow map when it would cover less than that there, whatever it covers on screen.
  An endless ball, an unbounded draw or an `AlwaysDrawn` one, is never too small.
- `VisibilityRanges` (bit 61) and `MergedModels` (bit 62) are read on the CPU only, into `RangeRules.Off` and `MergedOff`. See [Visibility ranges](#visibility-ranges).
- `OcclusionCulling` (bit 63, the last bit of the `long`) is read on the CPU only, as `FrameSwitches.HidesBehind`. See [Occlusion culling](#occlusion-culling).
- `DepthFirst` (bit 29) keeps the camera's `DetailView` from `GBufferPass.Record`, so
  `SceneDraws.Record` runs its shading round alone.

`Subsurface` (bit 31, `OFF_SUBSURFACE`) is the last bit the shaders can read. `RenderEffects` is a `long` with every bit from 0 to 63 now taken, so the next switch needs a second field. The
renderer passes only the low 32 bits on, as `frame.off` (`ShadedEffects` in `FrameUniformWriter.cs`). Bit 30 is the debug view bit,
so no effect uses it, and bit 31 fills the `int`: a switch the shaders must read after this needs a new uniform field,
or a bit the shaders don't otherwise read, as `Fades` (bit 36) borrows bit 29 (see [Fades](#fades)).
`writeSurface()` in `surface.glsl` marks a subsurface surface plain, so the lighting shades it as matte and writes no
scatter. `Particles` (bit 32), `LocalLights` (33), `Haze` (34) and `Underwater` (35) have no shader flag; the renderer
tests them on the CPU. With `LocalLights` off, `DrawnLocalLights` gives the frame no local lights, though bakes still read
the view's. With `Haze` off the fade is sent as 0 to 0. With `Underwater` off, `Underwater()` is false and the water
uniforms stay zero. With `Particles` off, nothing is uploaded.
With `ParticleCollision` (bit 59) off, `BlendStage` hands the simulated pools a collide flag of 0, so `particleScene` in `particle_step.comp` returns before it reads the scene.

`EnvironmentLight` and `Emissive` change what a reflection probe photographs, so they are in
`Reflections.LightingHash`, and `Emissive` is in the light probes' lighting key too. `Specular`
and `HeightMaps` aren't, since captures draw no shine and no height. `Underwater` is in both,
since the water changes the sunlight a probe sees.

The frame limit lives in Super's window loop, not the renderer (`FrameLimiter`). Each frame
gets a slot one period after the last, so a long frame is made up by a shorter wait. A frame
more than a period past its slot starts the count again instead of rushing to catch up. It
sleeps in 1 ms steps, with the Windows timer set to 1 ms while a limit is on, and spins the
last 2 ms.
Super's window can also draw only when something changed; `CatchingUp` and `SettleSeconds` tell it what the renderer still has to show. See [Drawing on demand](engine.md#drawing-on-demand).

## Verification without a window

`--check`, `--screenshot` and `--record` create the GLFW window hidden, so they never
take focus.
The backend still renders and presents to it. `Renderer.Capture` copies the finished
frame into a CPU-readable buffer made for that frame, so `Render` pays nothing but a
null check for the feature; see [Presenting](gpu-layer.md#presenting) under "GPU layer".

Videos are built from those same frames. `GameCapture` pipes them as raw RGBA to an
ffmpeg process.
With `--record` the game steps a fixed `1 / fps` per frame, so the output doesn't depend on how fast the machine is.
`--record` and screenshots wait on the GPU for each frame they capture.
A recording in live play doesn't, and the game keeps its own frame rate: `VideoPace` says how many times the video needs each frame, by the ticks played.
It asks for those frames with `Renderer.RequestCapture` and takes the pictures a couple of frames later (`PendingPictures`).
The time play waits for ffmpeg is left out of the game's step (`GameCapture.TakeWaited`), or a longer frame would need more pictures, which would wait longer still.
In both, `FrameWriter` hands the frames to ffmpeg from a thread of its own.

`--validate` doesn't check synchronization, which is slow. To check it too, set
`VK_LAYER_ENABLES=VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT` for the run.
Hazards to watch for are a pass reading an image before its change of layout has landed, such as the decals loading the normals, and presenting before the swapchain image's change to the present layout, which happens when the frame signals it is done after colour output only.

On a Mac the GPU tests make no window: macOS only lets the main thread open one, and xunit makes
fixtures on a pool thread, where GLFW waits forever. `ITestSurface` gives them `RendererSurface.Headless`
instead, a surface from `VK_EXT_headless_surface` whose swapchain takes the size asked for and
shows nothing.

## macOS

A Mac has no Vulkan driver, so the renderer runs on MoltenVK, which turns Vulkan into Metal.
`Portability` asks for `VK_KHR_portability_enumeration` on the instance, since the loader only
lists a driver that isn't fully conformant to an instance that asks, and turns on
`VK_KHR_portability_subset` and its features on the device.

`MoltenVkSettings` turns MoltenVK's synchronous queue submits off through `VK_EXT_layer_settings` on the instance, where the driver lists it.
MoltenVK turns a frame's commands into Metal when they're submitted, and by default it does that on the thread that submits, the game's.
Asynchronous, it does it on a thread of its own, which took 31% off the game thread's CPU time summed over six examples on an M4, with the same pictures and GPU time.
A player who sets `MVK_CONFIG_SYNCHRONOUS_QUEUE_SUBMITS` keeps their own value.

`VulkanLibrary` picks what to load, once. Elsewhere it's the system's loader, found by name. On a
Mac it's `libvulkan.1.dylib` from `$VULKAN_SDK/lib`, `/opt/homebrew/lib` or `/usr/local/lib`, since
only a loader brings the validation layer, and otherwise the `libMoltenVK.dylib` that
`Rendition.csproj` copies beside the game from `Silk.NET.MoltenVK.Native` (the package's iOS and
tvOS libraries, about 70 MB, are left out). None of those folders is one macOS searches, so the
library is loaded by its full path, and GLFW is pointed at it with `glfwInitVulkanLoader` before
`glfwInit`. A loader installed that way doesn't look for layers beside itself, and Homebrew's layer
manifest names its library with no folder, which macOS only finds with `DYLD_LIBRARY_PATH`. So
`LayerManifests` writes copies with full paths to a temp folder and adds it to `VK_ADD_LAYER_PATH`
with libc's `setenv`, since .NET's own doesn't reach native code on Unix.

MoltenVK's ordinary descriptor limits are low: 16 samplers a stage and 1212 descriptors a set. The
texture table and the lighting group, which with the frame group's five samples 24 textures, are made
update-after-bind (`Descriptors.CreateSetLayout` with `updateAfterBind`, and the layer's layouts of more than 16 images), which counts them against
the far higher update-after-bind limits, so the device needs
`descriptorBindingSampledImageUpdateAfterBind`. The table sizes itself from `maxPerSetDescriptors`
(`ResourceTable.TexturesFor`): 4096 textures where it fits, 955 on MoltenVK.

A hidden window asks GLFW for no Retina framebuffer, so a picture has the pixels asked for, and in
a shown one `Game` multiplies the interface scale by `GameWindow.PixelsPerPoint`.
GLFW still reports the hidden window's framebuffer at the screen's Retina size, while its Metal layer draws at one pixel a point.
`OsWindow.FramebufferSize` gives the window's size for it instead, so the swapchain isn't rebuilt every frame to match, and `PixelsPerPoint` is 1.

## Known simplifications to revisit

- The grade's table is 64 cells a side, so a grade that bends sharply between cells, such as
  a hard posterise in an artist's table, is softened. An artist's table sees only colours from
  0 to 1, and the vignette, grain and sharpening come after it. Tables can't be freed before
  the renderer is, and there is one table, so two views with different grades in a frame would
  bake twice. The tones and split toning use a 2.2 power for display colour, not the sRGB curve.
- Textures made in code, such as a `GeneratedTexture`, aren't block-compressed.
- The table holds at most 4096 textures (955 on MoltenVK), 2040 materials and 256 texture arrays.
- On Direct3D 12 the table holds 1024 textures, since each slot has a sampler of its own and the sampler heap holds 2048.
- Only the occlusion texture can pick its UV set; the detail mask, in the surface texture's
  blue, is read through the first set. An occlusion texture on a second set the cook makes
  again is left out, where it could be baked across onto the new set. glTF's occlusion
  `strength` is ignored, and the transparent pass ignores occlusion. A vertex holds two UV
  sets and stays 64 bytes; more per-vertex numbers go in a generated mesh's channels, a second
  vertex stream that only surface shaders including `channels.glsl` read.
- Toon shading lives in the lighting pass, so the transparent pass, reflection probes and the
  light probes' captures still shade toon materials the physically based way, and a bake's
  lightmaps hold physically based soft light. Outlines are drawn only on the outlined surface,
  inside its silhouette, so a line is as thick as the setting at most and thins where the
  surface itself is thinner; a line outside the silhouette would need its own pass after
  lighting. Outlines and toon both turn off with `--no-materials`.
- Glass is sorted by the middle of each draw, not per triangle, so two panes that cross
  or a pane inside a bigger one can blend in the wrong order. There's no way to set a
  draw's order by hand. Bending is one refraction at the near side, followed at most
  half a metre, not traced through the glass, and a frame makes at most four copies
  of the scene for glass to see. Glass shadows are the same grey for any colour.
- Particles cast no shadow, don't show in probes or reflections, and give no motion
  vectors, so fast puffs can smear slightly under temporal anti-aliasing. Underwater
  they fade with distance but miss the shafts of light. Glass in the same place as dust
  is sorted against the whole puff run by its middle, so a big pane reaching through a
  cloud can't be partly in front and partly behind.
- Motion blur streaks each point in a straight line along its motion vector, so a fast
  swing streaks along the chord of its arc, not the curve. Glass and particles write no
  motion, so they take the streaks of what's behind them, and no model can opt out. A
  streak stops at two tiles, 8% of the picture's width end to end.
- The car's surface map channels are an educated guess, because the model has no
  documentation. The paint's metalness is set to 0.2 by eye. Its normal maps were
  measured: they use the green direction the renderer expects.
- The adventurer model doesn't use its normal map. The map creases the skin, most
  visibly on the face, whichever way up it's read, and adds almost nothing to the
  clothing, so its sidecar sets `noNormalMap`.
- The model cooker reads glTF's `MASK` cut-outs, but not its emissive maps, glass or
  two-sided flags yet. Set those in the sidecar.
- Height maps move the UV only. The depth buffer stays flat (writing `gl_FragDepth`
  would turn off early depth testing for every G-buffer draw), the grooves cast no
  shadow of their own, and the surface's outline and its shadow map stay flat.
  Transparent materials and the shadow pass ignore height and detail maps.
- `uvPerMetre` in `surface_parallax.glsl` assumes UVs stretch the same both ways. On a texture
  stretched more one way, the depth is right along one axis only.
- `DetailMask` reads the surface texture's blue channel, which glTF conversion leaves
  holding the metalness. A glTF model that wants a detail mask needs a surface texture
  made for it.
- The distance where height maps fade out, 15 to 25 metres, is fixed in `surface.glsl`.
- Foliage, clearcoat and subsurface exclude one another, since they share a G-buffer
  channel, and a foliage translucency of 0 is written as 1/1024 so the pixel still reads as
  foliage.
- Wind bends a part from its lowest point, so a plant has to be its own part in the model,
  standing on its own foot. Ivy or a crown that is one part with its wall or trunk bends from
  the lowest point of the whole part, so it gets a small share instead. Normals don't bend
  with the sway. Motion vectors follow the sway, but normals and lighting don't, so a fast
  flutter can still soften a little.
- Wind measures height up the world's y from a foot found through the copy's matrix, so a
  copy that is tipped over, rather than only turned about the vertical, sways from the wrong
  height: its foot is no longer below it.
- Subsurface blurs the lit diffuse light, colour included, so a skin texture softens a
  little along with the light. Transmission uses the shadow map like foliage does, not
  the real thickness, and under water the light isn't spread.
- Clips are sampled at 30 frames a second when cooked and blended linearly between
  frames. Root motion turns only the clips named as turning, and only about the up axis.
- The adventurer model has 929,000 triangles, which suits a showcase more than a game. A
  game character would need a reduced version and levels of detail.
- A caster can stretch a shadow cascade's reach towards the sun to at most six of its
  radii. Very long shadows from far-off things, like a distant ridge in a low sun, can be
  missing in front of the camera. Draws without bounds don't stretch it at all.
- Cascades split three times wider each, with no setting to blend between linear and
  logarithmic spacing.
- Contact shadows only see the screen: a blocker out of frame or behind another object
  casts none, and a ray passing behind something thicker than 0.15 m counts it as in front.
  Thin cut-out leaves that aren't marked as foliage can still shadow each other on screen.
  Only the sun with the shadow has them, not point or spot lights.
- Only one sun casts shadows, so the others shine through objects, held back only
  by ambient occlusion. Point and spot lights without shadows are the same.
- The clear sky's sun disc takes `LightAngle` as its diameter, but the soft shadows use it as
  the filter's radius (`penumbra = d * lightAngle`), so their penumbrae are twice as wide as
  that disc would cast.
- Glass and particles get no shadows from point and spot lights. A light's cluster list holds 256, so a spot
  reached by more drops the rest.
- Point light shadows are six tiles of the atlas, not a cube map, so a filter near a
  face's edge can't see past it. The tiles are widened by three texels to hide it.
- The environment is treated as infinitely far away, and ambient occlusion is all
  that blocks it.
- Ambient occlusion has one radius for the whole frame, so a radius that suits a room
  is too small for the space under a far-off bridge.
- Motion vectors need a `DrawItem.Key`. A draw without one, or two draws that share a key
  but stand in different places, move with the camera alone and rely on the colour clamp.
  The motion target stores what draws wrote, so the sky holds 0, not the camera's motion.
  Custom shaders that move vertices, if they come, would need to move them for last frame
  too.
- Screen-space reflections only know what is on screen, and read last frame's image.
  Glass reflects probes and the studio, not traced rays.
- Reflection probes are captured one a frame, so a probe added or changed shows a frame or more
  late, and when every probe changes at once the last waits as many frames as there are probes.
  `OnChange` follows a light appearing or going, not one moving or dimming, and nothing follows
  moving things but `Always`. A capture has diffuse light only: no shine, no surface shaders,
  decals, glass, particles, fog or skinned things, nothing past 100 m, one-sided surfaces from the
  front only, and the sun's shadow only within twice its box's half-diagonal. A frame gets at most
  64 probes, and growing the array past 8, 16 or 32 waits for the GPU once. A pixel blends at most four, and a cluster marks a probe when its box touches the box round
  the cluster's piece of the view, so a cluster at a slant can try a probe it misses.
- Where the GPU traces, light probes update 256, 512 or 1,024 a frame, so the two finest
  cascades settle within a few dozen frames at High and every probe is redone every 64 frames
  for the first 12 refreshes after a change, then every 256. Each update adds one more bounce,
  so in the white test room the light bounced between walls gets to half in about 4 seconds at
  60 fps and to 80% in about 12, inside that window. The rest comes in at the quarter budget,
  and changes within the noise move a probe only a quarter of the way, so 90% takes about a
  minute and the last few percent close to two: a lamp turned on in a white room is mostly lit
  within seconds and keeps brightening slightly for a minute or two.
- Where it doesn't, light probes are rasterized a few a frame (8, 16 or 32), so after a load, a
  teleport or a change of sun they take a while to settle: about a thousand frames for the two
  finest cascades at High. Courtyard takes longer than a screenshot's 2,048-frame wait to settle
  at High, so its shots can still be filling in. A rasterized capture takes a point or spot
  light's shadow from its shadow tile, and only lights that reach the view get tiles, so a lamp
  out of view, or left out of a full atlas, lights the probes through walls. In a test room a
  light behind a closed wall reached 92% of the floor's open-room reading. Giving every shadow
  caster near the frame's probes a tile would draw up to six more shadow faces a light a frame,
  and leaving those lights out of the probes would drop their bounce whenever the camera looks
  away, which is worse in an open scene, so the leak stays on GPUs that can't trace.
- On either path, moving things don't mark probes dirty; the oldest probes are redone in turn, so
  a moved object's bounce catches up within about probes ÷ budget frames. A sun that turns every
  frame keeps every probe dirty, and so does a light that changes every frame, like a flickering
  lantern, for the probes in its range. Dirty probes go nearest first, ahead of clean ones, so
  while such a light flickers near the camera, dirty probes further off and the clean probes'
  refreshes wait for it.
- The traced and rasterized probes agree only where a rasterized capture gets the same light. In
  the test's white room lit by one point light they read within 1% of each other, at 80 traced
  rounds and at 400, and the test allows 5%. Where a light's shadow tile is missing they part, as
  the rasterized capture then lights through walls (above). The capture's near plane is 1 mm,
  since probes can sit a few centimetres from a wall, and a farther near plane would let them see
  through it into the sky.
- Volumetric fog is a froxel grid of one cell per 8×8 scene pixels by default
  (`VolumetricFogCellSize`, 4 to 32, and `VolumetricFogSlices`, 16 to 128), so light bleeds a
  cell across silhouettes, a shaft narrower than a cell blurs, and its history smears a
  moving light or a fast camera for a few frames. Past `VolumetricDistance` (under water,
  `ShaftDistance`) the fog is the plain height fog again, and fog volumes are cut off there.
  The soft light in the fog comes from the live probes where they reach and the sky where they
  don't, with no blend between, and it is found once for each 2×2 cells. Baked probes don't
  light the fog.
- Decals that overlap don't stack their normals and roughness, only their colours, and a
  decal can't make a surface metal or make it glow. See [Decals](surfaces.md#decals).
- Puddles have one flat level per view. Water doesn't run, rise in one hollow and not
  another, ripple under rain or bend what lies under it, and with materials off the clay
  is wet at its mesh's height, since there is no height map to sink it.
- Wear and dirt masks are baked once, when the model cooks, from its own meshes: a crate
  moved against a wall in the game doesn't gather dirt where it now stands, and a graph
  can't read the masks. They share each material's lightmap UV set, and transparent materials
  ignore them.
- Keeping alpha coverage in the mips scales only alpha, so a far cut-out keeps its
  outline but its colour is the plain filtered average, and it is done only for materials
  with an `alphaCutoff`.
- Custom shaders replace only the G-buffer fragment shader. Shadows still use the
  material's standard cut-out, so a shader that discards extra pixels leaves the full
  shadow. Glass can't use one, and vertices can't be moved by one yet.
