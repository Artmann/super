# Light probe design

How Rendition's light probes give bounced diffuse light, and how they stay up to date without stalling a frame.

## Light probes

Light probes give bounced diffuse light, in the way of DDGI (Majercik et al., 2019).
They are updated by tracing rays where the GPU can, and by rasterising where it can't.
The renderer keeps four cascades of probes round the camera (`ProbeCascades`, below) with no setup.
`FrameView.LightProbes` can add a box and a spacing of its own: a fixed grid that `ProbeGrid` lays out, x fastest, and that wins where it reaches.

### Storage

`ProbeVolume` owns:

- Two atlases of octahedral tiles (`ProbeVolumeAtlases`, with the staging slots).
- The faces a batch is drawn into (`ProbeFaces`).
- The fold, blend and invalidate passes (`ProbeVolumePasses`).

The irradiance atlas (RGBA16F) has an 8×8 tile per probe.
The depth atlas (RG16F, or RGBA16F on the web; see [Bind groups on the web](gpu-layer.md#bind-groups-on-the-web)) has a 16×16 one.
Each tile has a one-texel border copied from across the octahedral map's edges, so bilinear filtering wraps round.
Both atlases stay in the `General` layout, written by compute and read by the lighting pass, and start black.

Each atlas is a 2D array of five layers.
Layers 0 to 3 hold the four cascades, finest first, and layer 4 holds the fixed grid.
A probe's slot is its tile in its layer, row by row.
A layer is as many tiles square as fit the larger of a cascade (counts x × y × z) and 4,096 fixed-grid probes: 64 × 64 tiles at `ProbeQuality.Low`, 84 × 83 at `Medium` and 128 × 128 at `High`.
Both atlases and all five layers take about 43 MB at Low, 73 MB at Medium and 172 MB at High.

`EnsureStorage(quality)` makes them on the first frame with the probes on.
It makes them again, cleared, after `Renderer.Settings.ProbeQuality` changes (High by default, set from `Graphics.Lighting.ProbeQuality`).
`Release()` frees them when `RenderEffects.LightProbes` is switched off.
Each of the three waits for the device once, in `SceneLighting.KeepProbeStorage` (through `LightProbes.Ensure` and `Release` in `src/Rendition/LightProbes.cs`), before the frame's fence.
With the switch off nothing else is allocated and nothing is recorded, and switching it back on starts every probe uncaptured.

Without `GpuAbilities.HalfFloatPairs`, a format compute can write two half floats in, the probes are off.

A probe's irradiance alpha is its valid flag: 1 once it has been captured, 0 while it is still cleared.
The lookup multiplies each probe's trilinear weight by it, so a probe never captured counts for nothing rather than for black.
`ProbeGrid.Weight` takes the same `captured`.

### Rasterised capture

An update draws a probe's six faces at 16² with `ProbeCapturePass`, into the probe's slot of `ProbeVolume.Faces` (a `ProbeFaces`), through the GPU layer's `CubeCapture`.
Where the device has multiview, a probe draws its faces two at a time (`CubeViews.MultiviewFaces`), three passes or viewports a probe, with view mask `0x3` and `probe_capture.vert`, where `gl_ViewIndex` plus the probe constant's w picks the face.
All six at once lost the device on an NVIDIA GeForce RTX 4060 Ti once a probe drew about 50 batches (issue #341), and so did five; three at once lit the probes a few percent differently from a face a pass there, while two match it exactly.
A batch of up to `ProbeCapturePass.MaxStripTriangles` (1.5 million, counted once per probe) is drawn in one pass into `ProbeFaces.Strip`: two layers, with the slots side by side along them, each probe in three 16-texel columns of its own through a viewport each, faces 0 and 1 in the first.
The fold reads that batch's faces from the strip, through a second bind group and its `strip` constant.
A heavier batch draws three passes a probe into the probe's own six layers instead.
On an M4 at High a pass a probe took 1.2 ms of Troupe's 1.4 ms of captures, but in one shared pass each triangle costs more: Reef's 3 million triangles took 1.4 ms longer than in 32 passes.
Without multiview, as in the browser, every face of the frame's batch is drawn in one pass into `ProbeFaces.Atlas`.
That texture has a row of six faces a slot, each face its own viewport, drawn with `probe_capture_face.vert`, where the probe constant's w picks the face.
After the pass, `ProbeFaces.CopyFromAtlas` copies each face into its layer, so the fold reads the same layers as after a pass a probe.
One pass for the whole batch avoids the cost of beginning and ending a pass per face, which is high in the browser.
The first face writes each batch's copies into the instance buffer and the other five draw those same copies, so a capture takes the room the frame counted for it once, not six times.
Both vertex shaders share `probe_capture.glsl`.

Each face is a 90° reversed-Z projection with no far plane and a near plane of 1 mm (`CAPTURE_NEAR`).
So a probe a few centimetres from a wall still sees the wall rather than through it.
The depth is 32-bit float, which keeps the same relative precision whatever the near plane.

It is forward shading in one pass, `probe_capture.vert` and `probe_capture.frag`, with no G-buffer.
Materials without holes (an alpha cutoff of 0) are drawn with a second pipeline whose `CUT_OUTS` constant is off, so the shader never discards, and the GPU can skip a hidden pixel before shading it, as the G-buffer's solid pipelines do.
In Crypt at High on an M4, that took the probes from 5.0 to 4.6 ms a frame.
Each surface sends on the light `probeRadiance` in `probe_light.glsl` gives it: `albedo * (direct / π + bounce) + emissive`.
Direct is the suns plus every point and spot light of the frame in range (cone included).
Bounce is `probeIrradiance` at the surface, the light the probes already hold, which gives the second and later bounces over successive updates.
The shadow-casting sun's visibility comes from `ProbeSunShadow`.
A local light's comes from its own tile in the frame's shadow atlas when it has one, so the update is recorded after the tile atlas; a light without a tile is unblocked.
Alpha holds the distance to the probe.
Every draw is two-sided, and a back face writes black at a negative distance; where nothing is drawn, the clear colour marks the sky.

Probes keep only soft diffuse light, so no reflections, coat, fog, occlusion or transparency are drawn.
Under water a sun's light is dimmed by `waterAbsorbed` over its way down from the surface, as in the lighting pass.
That comes from `water_absorption.glsl`, which a compute shader can include where `water.glsl` can't.
The moving caustics are left out, since a probe takes many frames to fill in.

`ProbeCapturePass.Prepare` picks each probe's draws on the CPU.
It leaves out a draw whose bounds are more than 16 spacings of the probe's cascade away.
It also leaves out ghosts, skinned and swimming draws, empty draws and anything see-through, since they move on their own or would spoil the alpha.
Wind is drawn at rest, and a draw with no bounds (no `Detail`) is never culled.

Each draw is drawn at the simplest of its versions that strays by at most `CubeCapture.DetailError` (1) texel of a 16² face from the probe, divided by `MeshDetailScale` like the camera's limit.
`LevelPick` picks it from the distance to the draw's ball.
`CubeCapture.Gather` lists every capturable draw and its versions once a frame, and `Keep` picks per probe.
Most of a probe's view is far away, so most draws fall to their simplest version.
The instances go into the frame's instance buffer, which is sized for them first.

The batch takes probes in order until their draws reach one of two limits:

- `MaxTrianglesPerFrame`, 8 million, counted once per probe, not per face. Too many triangles in one frame can lose the device.
- `MaxDrawsPerFrame`, 6,000 instanced draws as `CubeCapture.Batches` groups them, where a draw counts three times with multiview and six times without. Too many draws stall the CPU, above all in the browser.

The first probe is always taken.
The renderer cuts the batch there, and the rest stay in the scheduler for a later frame.

### The probes' sun shadow

`ProbeSunShadow` is one parallel 2048² map of the shadow-casting sun, centred on the camera and wide enough for the coarsest cascade.
The frame's own cascades are fitted to the view and miss probes behind the camera, which is why the probes need their own.
It is drawn through the shadow pass's pipelines only when the sun turns, when the camera has moved an eighth of its width, or every 240 frames, so moved things show up.
Each draw costs about one main shadow pass in that frame.

Like the capture, it leaves out ghosts and skinned and swimming draws, as `TraceScene.Collect` does.
It draws what sways in the wind at rest (`Still` in the `SceneDrawOptions` it hands `ShadowPass.RecordInto`), so a probe updated long ago never keeps the shadow of a pose that has gone.
It leaves out see-through draws too (`ProbeSunShadow.Casts`), since traced shadow rays pass glass, so neither path's probes see a pane's shadow from the sun.

### Folding faces into tiles

`probe_fold.comp` reduces each face 2×2 into shared memory and works out both tiles in one dispatch.
Irradiance is the cosine-weighted mean of the radiance over the hemisphere, the same E/π as the environment's irradiance cube.
Depth is the mean and the mean square of the distance round each direction, gathered with a cos⁵⁰ lobe so a wall's edge stays sharp.
Distances are clamped to twice the spacing.

Where the probe saw nothing, the fold puts in the environment times its intensity (the clear sky above the horizon when there is one), never the sun's disc, since the sun reaches surfaces directly.
It does so even when the view shows a plain background there instead.
Without probes, `softLight` lights a surface from the environment's irradiance cube times that intensity, so a probe in the open has to see the same environment to read the same.
The background only colours the pixels where nothing is drawn.

The maths lives in `probe_fold.glsl`, which has no bindings of its own, so a traced capture folds the same way.
The direction each cube face texel looks in comes from `cube_faces.glsl` (`cubeDirection`, `cubeWorldDirection`), which the bake's probes share; see [Baking probes](lightmaps.md#baking-probes).

The fold runs four workgroups of 128 invocations per probe, each folding into the probe's own slot.
Each loads all the probe's samples into shared memory; the first then sums the irradiance tile and the other three the depth tile, a texel an invocation.
Only the first looks up the sky where the probe saw nothing, since depth reads only the distance.
A frame folds 8 to 32 probes, and one workgroup per probe, each invocation summing an irradiance texel and two depth texels in one walk, left most of the GPU idle while those long walks ran.
Splitting them took the light probes from 1.18 to 0.87 ms at Low in Hamlet, and from 3.4 to 2.6 ms at High in Banners, on an M4.
Each texel still adds the samples in the same order, so the tiles are the same.
A frame folds its batch in one dispatch for each run of probes in the same cascade, as the spacing that clamps the distances is the cascade's.
One dispatch per probe would make the GPU layer put a barrier between each, since they write the same buffer, and the folds would run one after another.

### Blending updates in

The fold doesn't write the atlases.
It writes a slot of the staging buffer (`ProbeVolumeAtlases.Staging`, one bordered tile pair of 4,192 bytes per slot, as many slots as the traced budget: about 4.3 MB at High).
`RecordBlend(list, frame, ids, alpha, snap)` then moves staging slot i into probe `ids[i]` in two dispatches, one workgroup per probe.
`probe_blend.comp` reads the atlases through a sampler, blends, and writes the blended tile back into the slot.
`probe_store.comp` writes the slots into the atlases.
The blend is split because WebGPU reads and writes no `rgba16float` storage in one shader without `texture-formats-tier2`, which many browsers lack.
A probe not yet captured takes the new tile whole.
One that was moves towards it by alpha, so its light settles over a few updates instead of flickering.
The inside mark in the depth tile's first texel is never blended: when the old or the new tile has it, the new texel is copied.

`LightProbes.Record` blends rasterised updates with alpha 0.5, or 1 when the window [draws on demand](#frames-that-stop), and `RecordTraced` blends traced updates with 0.25 and a `snap` of 0.05.
The snap is DDGI's lowered hysteresis for big changes.
The blend compares the mean of the whole new tile with the mean of the old one.
A probe whose light changed by a share s of the brighter of the two moves `clamp(s / snap, alpha, 1)` of the way.
So a change of 5% or more is taken whole, and smaller ones, such as noise, still move a quarter.
It is measured on the tile's mean because single texels of 128 rays are too noisy to tell a change from noise.
Rasterised updates don't snap.

A change only snaps when it is bigger than the update's own noise could make it.
Where a small bright thing is seen by only a few rays, those few rays move the tile's mean by far more than 5% from one update to the next.
So `probe_trace.comp` measures each update's noise.
It splits the rays into eight groups of 16 (ray i in group i mod 8, each still spread over the sphere), and the spread of the groups' mean luminance gives the standard error of the mean of all 128, as a share of it.
It passes this in the staged tile's texel 0 alpha, which the blend never writes to the atlas.
Treating the rays as independent would overstate the noise many times over in a smoothly lit room, because the spiral spreads them far more evenly than chance.
The blend takes `alpha` whenever the change is no more than three standard errors (`NOISE_ERRORS`), and the ramp above otherwise.
Rasterised captures leave the noise at 0.
A change made by a small light turning on is noisy in the same way, so it fills in at a quarter an update rather than snapping.
`A_traced_probe_lit_by_a_small_bright_emitter_wanders_by_under_5_percent` checks this, and fails without the noise check.

All of this is recorded into the frame's command buffer with barriers and no waits.

### Traced capture

Where the GPU can trace (`SceneStores.Tracing` is set), `ProbeTracePass` replaces the capture, the sun map and the fold.
`probe_trace.comp` runs one workgroup of 128 invocations per probe of the batch, one ray each.
The directions are a spherical Fibonacci set turned by a random rotation (Shoemake's), seeded by hashing the scheduler's `Frame` with the probe's cascade and slot.
So each update of a probe looks along new directions and the blend averages them.

A ray starts at the probe and reaches 10⁴ m, so it finds whatever it faces.
A miss gives the same sky the fold puts in, at a distance of twice the spacing.
A hit on the back of a one-sided surface gives black at minus the distance and counts towards the inside mark, as a rasterised back face does.
Any other hit is shaded with `probeRadiance`, the same `probe_light.glsl` the capture uses, with its visibility from shadow rays (`traceVisible`) instead of shadow maps.
There is one shadow ray towards the shadow-casting sun, and one towards each point or spot light in range that casts shadows, stopping 2 cm short of it.
Every shadow ray starts 5 cm off the surface.

A light needs no shadow tile for this, so one out of view, or left out of a full atlas, still doesn't light the probes through a wall.
`GpuLocalLight.Fade.w` marks the lights that cast shadows, since a light without a tile has -1 for its tile either way.
The rasterised capture can only read tiles, so there such a light still shines through walls.

Then the workgroup sums its 128 samples into the probe's two tiles in its staging slot, with the same cosine and cos⁵⁰ weights as `probe_fold.comp` and distances clamped to twice the spacing, and `RecordBlend` blends them in.

Glass, water and anything else `Transparent` is skipped by every probe ray, shadow rays included, though the top-level structure keeps it, so the trace debug view still shows it.
The rasterised capture and its sun map leave see-through draws out, so both paths agree on what the probes see and on the sun's shadow.
A pane that stopped rays would shut the light out of a glasshouse, and one tinted by its colour would paint the whole room.
The paths differ in one place.
The rasterised capture reads a local light's shadow from that light's tile in the frame's atlas, which it shares with the main view, where glass casts a shadow.
So there a pane still shades the probes from a point or spot light, while the traced probes' shadow rays pass it.
Cut-outs are still tested, so light passes through the holes in leaves.

A traced batch is `ProbeBudget.Traced` probes (256, 512 or 1,024 by `ProbeQuality`), with no triangle budget, since a ray's cost hardly depends on the scene's size.
The pass's descriptor sets are written once the probes' storage exists.
The probes buffer holds the batch's positions, spacings and ids, one per frame in flight.
Its time shows as the "Light probes" pass in the GPU timer, after "Shadows"; a rasterised update is timed there too.

Traced probes settle within a few dozen frames, long before the light bounced between walls has built up.
Each update adds one more bounce, so the bounce builds over many updates of each probe, and the last few percent change too little to snap.

### Looking probes up

Depth is stored because irradiance alone leaks.
A probe on the far side of a wall sees bright sky, and blending it in would light the room.
Each of the eight probes round a point is weighted by three things:

- Trilinear distance.
- A wrapped cosine that favours probes in front of the surface.
- Chebyshev's inequality on the depth moments. If the point is further from the probe than the mean distance it saw that way, the probe probably can't see it, and its weight falls as the variance allows (cubed, to cut it harder).

The point is first moved 0.2 spacings off the surface, three-quarters along the normal and a quarter towards the viewer, so a probe's view of the surface itself doesn't shadow it.
`ProbeGrid.Weight` does the same sums in C# for the tests, with what the probe saw towards the point in a `ProbeSight`.
A probe that saw more than half back faces sits inside something; the fold writes -1 into its depth tile's first border texel and the lookup skips it.
`probeTileCorner` finds a probe's tile row in float, `floor((probe + 0.5) / columns)`, since a GPU divides integers in many steps.
It's exact: slot numbers are far below 2^24, and the half keeps the quotient at least `0.5 / columns` from a whole number.
That took about 0.1 ms off the lighting in Hamlet, and 2% off Crypt's and Banners' frames at High, whose probe captures look probes up too.

`probeIrradiance` in `probes.glsl` tries the layers in order:

1. The fixed grid. Wherever its eight probes give a total weight of at least 0.001, which is inside the box and up to a spacing round it, the grid answers.
2. The finest cascade that holds the point by the `Finest` rule. Origins and spacings come from the frame's `probeCascadeOrigin[4]`, and counts from `probeCascadeCounts` (w is 1 once a cascade layer has been written). Over the cascade's outermost held cell the answer fades into the next coarser cascade, so the edge between them doesn't show.
3. The next coarser cascade, when the cascade's probes round the point give a total under 0.001 because they aren't captured yet or can't see the point.

When nothing answers, the lookup returns -1 and `softLight` uses the sky.

The lookup uses the bent normal from ambient occlusion, and replaces only the sky's diffuse light.
Specular still comes from screen-space reflections, reflection probes and the sky.
Soft light is worked out in absolute units in `softLight()`: the sky cube times the environment intensity, or the probe value as captured.

### Each frame's update

The probes update a few a frame inside `Renderer.Render`, with no waits.
`SceneLighting.KeepProbeStorage` runs before the frame's fence, as above.
`LightProbes.Plan` runs before the frame's uniforms are written.
Its `ProbeBatch` (`src/Rendition/ProbeBatch.cs`) moves the cascades to the camera and hands the `ScrollResult` to the scheduler.
It queues a `probe_invalidate.comp` dispatch for each cascade that scrolled, which clears the tiles of the slots it handed to new probes, so they read as uncaptured instead of as the probes that left.
When `FrameView.LightProbes` changes, it sets or clears the scheduler's fixed grid and clears layer 4 the same way.

`ProbeLightingKey` hashes what lights every probe:

- The suns' directions, colours and shadow flags.
- The environment (a version bumped by `SetEnvironment`) and its intensity.
- The sky's turbidity.
- Whether the sun's shadow is on.
- The sun-shadow, light-shadow, plain-materials and underwater switches.

Wear and dirt aren't in it, since neither path draws them into a probe, and neither are geometry and the camera.
When the key changes, `EverythingChanged` marks every probe dirty.

`ProbeLightTracker.Follow` compares the frame's point and spot lights with last frame's by `Key`.
A light that appeared, moved, turned, changed colour, range or cookie, or went away calls `LightChanged` for where it was and where it is.
The light is compared with what its probes were last marked for, not with last frame.
A colour counts as changed once any channel is more than `ColorDrift`, a third, of the brighter colour's brightest channel away.
So a torch flickering by a tenth each frame stays within it, and a light going out never does.

Then `Next` picks the batch.
Where the GPU traces, that is `ProbeBudget.Traced` probes and nothing more.
Otherwise it is `ProbeBudget.Raster` probes (8, 16 or 32 by `ProbeQuality`), and `ProbeCapturePass.Prepare` culls their draws and cuts the batch at the triangle and draw limits.
Updates are counted in frames, never seconds.

`LightProbes.Record` runs after the shadow tile atlas: the invalidations, the probes' sun map when it is due, the captures, the fold and the blend.
Then `Updated` tells the scheduler which probes are clean.
`LightProbes.UpdatesLastFrame` says how many were updated.
The public `ProbesSettled` is the scheduler's `Settled`; it is false while the probes are switched off and true on a GPU that can't run them.
While they fill in, `RendererCatchUp.CatchingUp` keeps a window that [draws on demand](engine.md#drawing-on-demand) drawing.
Where the GPU traces, that lasts until the scheduler is `FilledIn`: settled, and every probe has had its 12 bounce refreshes.
Without rays it lasts until `Settled` only, since those refreshes would take some 12,000 frames at High, so light that bounces more than once isn't fully built up at rest.

### Frames that stop

With the setting off, a rasterised update may go only halfway, because clean probes are refreshed for good and finish the change.
A window that rests has no such frames, so `RendererCatchUp.DrawOnDemand`, which `WindowPlay` calls with the game's setting before each frame, changes two things where the GPU doesn't trace:

- Each update is taken whole.
- `ProbeScheduler.Updated` is asked for 3 updates per change, so each near probe that a light change made dirty is updated three times before `Settled`.
  The first update still sees what its neighbours kept of the old light, and the next ones replace that.

`ProbeFollowUps` keeps the probes that need more.
They're made dirty again together, once every near probe is clean, so they take turns and each round gathers what the last one bounced.
Another change to the light on a probe starts its count over.

In a test room whose only lamp goes out, a probe beside a red wall kept 64% of its light at rest with one halfway update, 28% with one whole update, 26% with three halfway ones and 1% with three whole ones.
Traced updates need neither, as the snap takes big changes whole and `FilledIn` waits for 12 refreshes.

Moved, added and removed geometry marks no probe dirty, so at rest the probes near it may still hold the old light.
Waiting for every probe to be refreshed after each `Redraw` would cost hundreds to thousands of frames for a change as small as a selection outline.

### Screenshots wait for the probes

Super's `WindowFrames.Screenshot` renders on after its 48 settle frames until `ProbesSettled`, at most `ScreenshotProbeFrames` (2,048) more, through `ExtraSettleFrames`.
`--probe-frames` gives another cap for the run, which `Screenshot` takes as `probeFrames`.
It prints how many frames it took or that it hit the cap.
With `Graphics.Lighting.LightProbes` off it doesn't wait, nor while no frame has had anything in its scene, as there are no probes yet.
Recordings don't wait.

A whole screenshot run renders without vsync, through `RendererSettings(…, takingShot: true)`, because nobody sees its frames and the count of frames, not the time, decides what the shot shows.
The setting is applied once a frame, since flipping vsync remakes the swapchain and waits for the device.
Recordings and profiles keep vsync.

### The cascades

`ProbeCascades` is the layout of the live probes round the camera.
The renderer moves its own copy to the camera each frame and passes the origins to the shaders.
It keeps four cascades at 0.5, 1, 2 and 4 m spacing.
Each is a box of cells: 32 × 16 × 32 at `ProbeQuality.High`, 24 × 12 × 24 at `Medium` and 16 × 8 × 16 at `Low`.

A cell's index is `floor(position / spacing)`, and a probe sits at the cell index times the spacing, so probes keep their world positions however the box moves.
`Move` snaps each cascade so the camera's cell is the one at index count / 2 from the origin, so the camera has to cross a whole spacing before that cascade moves.
Slots are toroidal: a cell's slot is its index modulo the box size on each axis, taken positive, with x fastest.
A move of n cells along one axis replaces only the n slices that fell off the far side, and those are the slots `ScrollResult.NewSlots` lists, to be captured again.
A move of a whole box width or more along any axis, and the first move, makes the whole cascade new (`Teleported`).

`Finest(p)` picks the first cascade where, on every axis, `(Origin + 1) * spacing <= p < (Origin + count - 1) * spacing`, so the lookup's eight probes are always inside the box; -1 means none holds the point.
The shader repeats this rule and the slot maths.

### The scheduler

`ProbeScheduler` picks which probes a frame updates.
It keeps each probe's state in `ProbeStates`, which also holds the probes that aren't clean in a `ProbeWaitList` and every capture in a `ProbeCaptureQueue`.
`ProbeBatchPicker` builds each frame's batch from them, and `ProbeGridPlacement` says where the fixed grid's probes are.

A probe is `ProbeId(cascade, slot)`, where cascade 4 is the fixed grid; the grid's positions are given with `SetFixedGrid`.
Each probe is never captured, dirty or clean:

- `Scrolled` makes the `ScrollResult`'s new slots never captured.
- `LightChanged(center, range)` makes the clean probes in range dirty.
- `EverythingChanged` (sun, sky or environment) makes all of them dirty.

A dirty probe keeps its old light in use until it is updated, so a change fades in over the frames it takes to reach every probe rather than flashing.

`Next(budget, camera, forward)` returns at most `budget` distinct probes, in this order:

1. Dirty probes in cascades 0 and 1 and the fixed grid, less `Math.Min(waiting, budget / 4)` kept for never-captured probes, where `waiting` counts the never-captured probes of any group that made the list.
2. Never-captured probes.
3. The other dirty probes.
4. Clean probes, in order of the frames since their last update.

So a light moved near the camera is picked up within a few frames even while cascades 2 and 3 are still filling in.
The quarter kept for never-captured probes means a light that changes every frame, like a flickering lantern, can't keep the coarse cascades empty.
Under a budget of 4 that quarter is 0 and nothing is kept; the shipped budgets are 8 or more.

Among dirty and never-captured probes the nearer probe goes first.
Finer cascades win at equal distance (squared distance is scaled by `(1 + cascade / 2)²`), and probes in front of the camera count as nearer (×0.75).
Among clean probes the oldest goes first and distance only breaks ties.
So no probe waits longer than about probes ÷ budget frames, or probes ÷ `refreshBudget` once settled and past the bounce window below.
Ties end in the lowest cascade and slot, so the same calls always give the same batches.
`Frame` counts the calls to `Next`, and ages are in frames.

`Next` doesn't scan every probe.
The probes that aren't clean are kept in a list, added to as `Scrolled`, `LightChanged` and `EverythingChanged` change them, and dropped from once they are captured.
`ProbeWaitList` holds what choosing needs side by side, in three arrays: which probe, where it is, and its tier.
A per-cascade array of places says where each slot is listed, so a captured probe leaves at once by the last one taking its place.
`Next` reads those arrays from end to end and turns each probe into one 64-bit number (`ProbeKeys`): from the top, its tier, the bits of its scaled distance, its cascade and its slot.
The lower number is the better probe, and the number is also the probe's id.
`BringLowestForward` then splits the numbers round one of them and goes on with the side the budget ends in, which brings the best `budget` to the front in a few passes, and only those are sorted.
That beats a heap here, because a scrolled cascade lists its probes farthest first, which would cost a heap a sift for nearly every probe.
Most frames don't split all of them.
While numbering, `ProbeBatchPicker` also copies the numbers no higher than a cut into a short list with room for 64 budgets, and the cut is set so about 16 budgets of numbers pass it.
When at least a budget passed and the list held them all, the best are all in it, so choosing from it alone gives the same batch.
Otherwise the frame splits every number as before and sets the cut again; as probes are captured and the camera moves, fewer pass, and in the examples that happens once in 20 to 60 frames.
In Crypt, with some 63,000 probes waiting, that took choosing from about 0.3 ms a frame to almost nothing.

Clean probes are found through a queue of captures in the order `Updated` made them, so the oldest are at its front.
`Next` reads whole frames of captures from the front until it has enough to fill what is left of the budget, sorts those, and takes the best.
A capture whose probe has been captured again since, or is no longer clean, is skipped, and the queue is packed down when it fills.
So a settled frame looks at about a budget of probes, not all of them.

`Settled` means cascades 0 and 1 and the fixed grid are all captured and clean, with no [follow-up updates](#frames-that-stop) left.
It reads a count of probes that aren't clean, kept per cascade as probes change state, so reading it every frame scans nothing.
`LightChanged` doesn't scan every probe either.
Per axis it works out the cells of each cascade's box, and of the fixed grid, that the light's sphere overlaps, and checks only those probes' distance.
A light in range of a few cells costs a few probes, and a light outside a box costs nothing there.
This matters because a flickering torch calls it twice a frame, for its old light and its new one.
A grid whose positions were never set falls back to checking each of its probes.

### Refresh budget

The `ProbeBudget` is 8 raster and 256 traced probes a frame at Low, 16 and 512 at Medium, and 32 and 1,024 at High.
Once `Settled` is true and the bounce has had time to build, the traced path refreshes clean probes for their age at only a quarter of its budget (`TracedRefresh`: 64, 128 and 256), which `Next` takes as `refreshBudget`.
Never-captured and dirty probes always get the whole budget.

Each refresh adds one more bounce, so `Next` counts the clean refreshes it hands out since the last frame that had a never-captured or dirty probe in any group.
It keeps the whole budget until that count reaches `BounceRefreshes` (12) refreshes of every probe: 768 frames at High, about 13 seconds at 60 fps.
A light change, a scroll that brings in new probes or a new grid starts the count again.
It is a count of refreshes, not a GPU reading, so it is the same on every run.
Refreshing at the whole budget for good would keep the probe pass busy in a settled scene for little gain, and dropping to the quarter at once would slow how fast the bounce builds.

The rasterised path does the same with `RasterRefresh` (2, 4 and 8 probes), after `RasterBounceRefreshes` (6) refreshes of every probe, since each of its refreshes goes halfway to the new light and a traced one a quarter of the way.
But it takes about 2,000 frames at High to refresh every probe once at the whole budget, so a model that moved would show in the probes' light far later at a quarter of it.
So `ProbeSceneWatch` also has to find the scene still.
Every 16 frames, while it counts refreshes, it hashes what a capture draws and nothing marks probes dirty for:

- Each captured draw's place, mesh, material, tint and revision, and how many times its material was written. Skinned and swimming draws aren't captured, so those may move.
- Each point and spot light's colour, whose drift of up to a third marks no probe.
- The camera's view, when a light casts a shadow, since only lamps that light the view have a shadow the probes see.

A new hash starts the count of refreshes (`ProbeBounce`) again, so the next frame has the whole budget and keeps it for six rounds.
A scene where something the probes see always moves keeps the whole budget for good.
A still one drops to the quarter after about 14,000 frames at High, 2,000 to capture every probe and 12,000 for the six rounds.

Scenes whose near probes never settle, such as one with a swinging lantern or a moving camera, keep the whole budget on both paths.

### Allocations

Once warm, the probe path allocates nothing on the CPU, whether or not the camera crosses a cell.
`Next` sorts the probes it chose in place, the numbers as numbers and the clean candidates by `IComparable`, since a sort given a comparer would make a delegate.
It refills one list it hands back each call.
`Move` hands back one cached `ScrollResult` when no cascade moved, and on a crossing refills arrays and per-cascade slot lists the cascades own, which `NewSlots` hands back.
The renderer copies the batch into a list of its own and cuts it there.
On the traced path, `TraceScene.Collect` reuses one instance list and one part array for the frame's top-level structure.
`RayTracing.TopLevel` reuses its array of bottom-level addresses and the one recycler each top-level target hands to the frame's release list.

Tests measure `GC.GetAllocatedBytesForCurrentThread` round these calls and expect 0 bytes:

- Scheduler frames with a light changing every frame.
- The camera alternating across cells of every cascade (`Move`, `NewSlots`, `Scrolled`, `Next` and `Updated`).
- Collecting the same 60 draws 100 times.

A GPU test renders a settled traced scene for 60 frames with the probes on and again with them off, and expects no more bytes with them on.

### The probe debug view

`ProbeDebugPass` draws `DebugView.Probes`.
A frame's `BlendStage.Record` runs it after the transparent pass, and only while the probe view is on and the probes are in use (`probes.InUse`).
So with the probes off it records nothing and no atlases are made.

It needs no buffers.
`probe_debug.vert` builds a 12 × 8 UV sphere (576 vertices) from `gl_VertexIndex` and finds its probe from `gl_InstanceIndex`.
The first instances are cascade 0's cells, placed and slotted with the same origin and wrap maths as `probes.glsl`; the rest are the fixed grid's probes, layer 4.
Cascades 1 to 3 aren't drawn.
A cascade probe inside the fixed grid's box is moved behind the near plane, since the grid's probes light that space.
The radius is 0.15 × spacing.

`probe_debug.frag` reads the atlases through the lighting set (bindings 11 and 12), so it works on either update path.
It shows the texel of the probe's own irradiance tile for the sphere's normal, not `probeIrradiance` at its centre, so each sphere is what that one probe holds, unblended with its neighbours or coarser cascades.
An uncaptured probe (`probeCaptured` is 0) is drawn as a screen-space-thin grey wireframe of 8 longitudes and 6 latitudes, and an inside probe (`probeInside`) is discarded.
Depth goes from read-only to attachment for the draw and back, so the spheres hide each other and the scene behind them.
The view leaves tone mapping and every effect on; unlike the trace view, it sets no debug bit.
