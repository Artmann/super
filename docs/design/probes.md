# Light probe design

Rendition's light probes.

## Light probes

Light probes give bounced diffuse light, in the way of DDGI (Majercik et al., 2019), updated
by tracing rays where the GPU can and by rasterising where it can't. The renderer keeps four cascades of probes round
the camera (`ProbeCascades`, below) with no setup, and `FrameView.LightProbes` can add a box
and a spacing of its own, a fixed grid that `ProbeGrid` lays out, x fastest, and that wins where
it reaches. `ProbeVolume` owns two
atlases of octahedral tiles (`ProbeVolumeAtlases`, with the staging slots), the faces a batch is drawn
into (`ProbeFaces`) and the fold, blend and invalidate passes (`ProbeVolumePasses`). The irradiance atlas (RGBA16F) has an 8×8 tile per probe and the
depth atlas (RG16F, RGBA16F on the web, see [Bind groups on the web](gpu-layer.md#bind-groups-on-the-web)) a 16×16 one, each with a one-texel border copied from across the
octahedral map's edges, so bilinear filtering wraps round. Both stay in the `General` layout,
written by compute and read by the lighting pass, and start black.

Each atlas is a 2D array of five layers: layers 0 to 3 hold the four `ProbeCascades` cascades,
finest first, and layer 4 holds the fixed grid. A probe's slot is its tile in its layer, row by
row. A layer is as many tiles square as fit the larger of a cascade (counts x × y × z) and 4,096
fixed-grid probes: 64 × 64 tiles at `ProbeQuality.Low`, 84 × 83 at `Medium` and 128 × 128 at
`High`. Both atlases and all five layers take about
43 MB at Low, 73 MB at Medium and 172 MB at High, against 8.6 MB for the single fixed-grid atlas
before. `EnsureStorage(quality)` makes them on the first frame with the probes on, and again,
cleared, after `Renderer.Settings.ProbeQuality` (High by default, set from `Graphics.Lighting.ProbeQuality`) changes; `Release()` frees them when
`RenderEffects.LightProbes` is switched off. Each of the three waits for the device once, in
`SceneLighting.KeepProbeStorage` (through `LightProbes.Ensure` and `Release`, `src/Rendition/LightProbes.cs`) before the frame's fence. With the switch off nothing else is allocated
and nothing is recorded, and switching it back on starts every probe uncaptured.

A probe's irradiance alpha is its valid flag: 1 once it has been captured, 0 while it is still
cleared. The lookup multiplies each probe's trilinear weight by it, so a probe never captured
counts for nothing rather than for black, and `ProbeGrid.Weight` takes the same `captured`.

An update draws a probe's six faces at 16² with `ProbeCapturePass`, into the probe's slot of
`ProbeVolume.Faces` (a `ProbeFaces`), through the GPU layer's `CubeCapture`. Where the device has
multiview, one pass a probe draws all six faces at once, with view mask `0x3F` and
`probe_capture.vert`, `gl_ViewIndex` picking the face. Without it, as in the browser, every face
of the frame's batch is drawn in one pass into `ProbeFaces.Atlas`, a texture with a row of six
faces a slot, each face its own viewport, with `probe_capture_face.vert`, the probe constant's w
picking the face. After the pass `ProbeFaces.CopyFromAtlas` copies each face into its layer, so
the fold reads the same layers either way. A pass a face was 192 passes a frame at High's 32
probes, and their beginning and ending cost the browser about 3 ms. Both vertex shaders share
`probe_capture.glsl`. Each face is a 90° reversed-Z
projection with no far plane and a near plane of 1 mm (`CAPTURE_NEAR`), so a probe a few
centimetres from a wall still sees the wall rather than through it; the depth is 32-bit float,
which keeps the same relative precision whatever the near plane. It is forward shading in one pass,
`probe_capture.vert` and `probe_capture.frag`, with no G-buffer. Each surface sends on the light
`probeRadiance` in `probe_light.glsl` gives it: `albedo * (direct / π + bounce) + emissive`, where
direct is the suns plus every point and spot light of the frame in range (cone included), and
bounce is `probeIrradiance` at the surface, the light the probes already hold, which gives the
second and later bounces over successive updates. The shadow-casting sun's visibility comes from
`ProbeSunShadow`, and a local light's from its own tile in the frame's shadow atlas when it has
one, so the update is recorded after the tile atlas; a light without a tile is unblocked. Alpha
holds the distance to the probe. Every draw is two-sided, and a back face writes black at a
negative distance; where nothing is drawn the clear colour marks the sky. No reflections, coat,
fog, occlusion or transparency are drawn, as probes keep only soft diffuse light. Under water a
sun's light is dimmed by `waterAbsorbed` over its way down from the surface, as in the lighting
pass, from `water_absorption.glsl`, which a compute shader can include where `water.glsl` can't;
the moving caustics are left out, since a probe takes many frames to fill in.

`ProbeCapturePass.Prepare` picks each probe's draws on the CPU: a draw whose bounds are more than
16 spacings of the probe's cascade away is left out, and so are ghosts, skinned and swimming
draws, empty draws and anything see-through, since they move on their own or would spoil the
alpha. Wind is drawn at rest. A draw with no bounds (no `Detail`) is never culled. Each draw is
drawn at the simplest of its versions that strays by at most `CubeCapture.DetailError` (1)
texel of a 16² face from the probe, divided by `MeshDetailScale` like the camera's limit, and
`LevelPick` picks it from the distance to the draw's ball. `CubeCapture.Gather` lists every
capturable draw and its versions once a frame, and `Keep` picks per probe. Most of a probe's
view is far away, so most draws fall to their simplest version. The instances
go into the frame's instance buffer, which is sized for them first. It takes the batch's probes in
order until their draws reach `MaxTrianglesPerFrame` (8 million, counted once per probe, not per
face) or `MaxDrawsPerFrame` (6,000 instanced draws, as `CubeCapture.Batches` groups them,
where a draw into one face without multiview counts six times; the first probe is always taken), and the renderer cuts the batch there, so the rest stay
as they were in the scheduler for a later frame. Thirty-two probes round Courtyard's 830,000
triangles lost the device without the first. Without the second, Archer's 32 probes made 120,000
draws a frame in the browser, which spent 8.7 s of .NET time on them under the interpreter.

`ProbeSunShadow` is one parallel 2048² map of the shadow-casting sun, centred on the camera and
wide enough for the coarsest cascade, since the frame's own cascades are fitted to the view and
miss probes behind the camera. It is drawn through the shadow pass's pipelines only when the
sun turns, when the camera has moved an eighth of its width, or every 240 frames, so moved
things show up; each costs one shadow draw in that frame, the same work as the main shadow pass.
Like the capture it leaves out ghosts and skinned and swimming draws, as `TraceScene.Collect`
does, and draws what sways in the wind at rest (`Still` in the `SceneDrawOptions` it hands `ShadowPass.RecordInto`), so a probe
updated long ago never keeps the shadow of a pose that has gone. It leaves out see-through draws
too (`ProbeSunShadow.Casts`), as traced shadow rays pass glass, so neither path's probes see a
pane's shadow from the sun.

`probe_fold.comp` then reduces each face 2×2 into shared memory and
works out both tiles in one dispatch: irradiance is the cosine-weighted mean of the radiance
over the hemisphere, the same E/π as the environment's irradiance cube, and depth is the
mean and the mean square of the distance around each direction, gathered with a cos⁵⁰ lobe
so a wall's edge stays sharp. Distances are clamped to twice the spacing. Where the probe saw
nothing the fold puts in the environment times its intensity (the clear sky above the horizon
when there is one), never the sun's disc, since the sun reaches surfaces directly. It does so
even when the view shows a plain background there instead. Without probes, `softLight` lights
a surface from the environment's irradiance cube times that intensity, so a probe in the open
has to see the same environment to read the same. It used to see the background radiance, and
in Super a scene with no sky has a dark grey background of 0.15 but a studio environment of
0.25 at the floor to 0.6 overhead at intensity 0.8, so its shade came out darker with probes
than without. The background now only colours the pixels where nothing is drawn. The maths
lives in `probe_fold.glsl`, which has no bindings of its own, so a traced capture can fold the
same way. The direction each cube face texel looks in comes from `cube_faces.glsl`
(`cubeDirection`, `cubeWorldDirection`), which the bake's probes share; see [Baking probes](lightmaps.md#baking-probes).

The fold runs one workgroup per probe, each folding its faces into its own slot, and a frame folds
its batch in one dispatch for each run of probes in the same cascade, as the spacing that clamps the
distances is the cascade's. It used to dispatch once per probe, and as the GPU layer puts a barrier
between passes that write the same buffer, the 32 folds of a High frame ran one after another: about
16 ms in Chrome, which froze the browser (see "How fast it is" in web.md).

The fold doesn't write the atlases. It writes a slot of the staging buffer
(`ProbeVolumeAtlases.Staging`, one bordered tile pair of 4,192 bytes per slot, as many slots as the
traced budget: about 4.3 MB at High), and `RecordBlend(list, frame, ids, alpha, snap)` then moves staging
slot i into probe `ids[i]` with `probe_blend.comp`, one workgroup per probe. A probe not yet captured
takes the new tile whole; one that was moves towards it by alpha, so its light settles over a few
updates instead of flickering. The inside mark in the depth tile's first texel is never blended:
when the old or the new tile has it, the new texel is copied. Rasterised updates blend with
alpha 0.5 (`Renderer.RasterBlend`), and traced updates with 0.25 (`Renderer.TracedBlend`). Traced
updates also pass `snap`, 0.05 (`Renderer.TracedSnap`): the blend compares the mean of the whole new
tile with the mean of the old one, and a probe whose light changed by a share s of the brighter
of the two moves `clamp(s / snap, alpha, 1)` of the way, so a change of 5% or more is taken whole
and smaller ones, such as noise, still move a quarter. This is DDGI's lowered hysteresis for big
changes, measured on the tile's mean because single texels of 128 rays are too noisy to tell a
change from noise. In the white room test it gets 80% of the bounce in about 10 refreshes instead
of about 40, and the readings after convergence flicker no more than before; a snap of 0.025 made a
dim probe flicker about half as much again. Rasterised updates don't snap, as they weren't
measured.

A change only snaps when it is bigger than the update's own noise could make it. Where a small
bright thing is seen by only a few rays, those few rays move the tile's mean by far more than 5%
from one update to the next. In a dark room lit only by an emissive square covering about 3% of
the probe's sphere (about four of its 128 rays), the probe wandered by 10.7% (standard deviation
over mean, 20 updates after convergence) against 0.1% in the white room. So `probe_trace.comp`
measures each update's noise: it splits the rays into eight groups of 16 (ray i in group i mod 8,
each still spread over the sphere), and the spread of the groups' mean luminance gives the standard
error of the mean of all 128, as a share of it. It passes this in the staged tile's texel 0 alpha,
which the blend never writes to the atlas. Treating the rays as independent would overstate the
noise many times over in a smoothly lit room, because the spiral spreads them far more evenly than
chance, and would stop the white room from snapping at all. The blend takes `alpha` whenever the
change is no more than three standard errors (`NOISE_ERRORS`), and the ramp above otherwise.
Rasterised captures leave the noise at 0. With this, the emitter's probe wanders by 2.8% and the
white room's by 0.2%. The white room gets 79% of its bounce in 12 refreshes, where it got 85%
before (the test asks for 70%). A change made by a small light turning on is noisy in the same way,
so it fills in at a quarter an update rather than snapping. The test
`A_traced_probe_lit_by_a_small_bright_emitter_holds_as_steady_as_one_in_a_lit_room` measures both
rooms and fails without the check. All of this is recorded into the frame's command buffer with
barriers and no waits.

Where the GPU can trace (`SceneStores.Tracing` is set), `ProbeTracePass` replaces the capture, the
sun map and the fold. `probe_trace.comp` runs one workgroup of 128 invocations per probe of the
batch, one ray each. The directions are a spherical Fibonacci set turned by a random rotation
(Shoemake's) seeded by hashing the scheduler's `Frame` with the probe's cascade and slot, so each
update of a probe looks along new directions and the blend averages them. A ray starts at the
probe and reaches 10⁴ m, so it finds whatever it faces. A miss gives the same sky the fold puts
in, at a distance of twice the spacing. A hit on the back of a one-sided surface gives black at
minus the distance and counts towards the inside mark, as a rasterised back face does. Any other
hit is shaded with `probeRadiance`, the same `probe_light.glsl` the capture uses, with its
visibility from shadow rays (`traceVisible`) instead of shadow maps: one towards the shadow-casting
sun, and one towards each point or spot light in range that casts shadows, stopping 2 cm short
of it. A light needs no shadow tile for this, so one out of view, or left out of a full atlas,
still doesn't light the probes through a wall; `GpuLocalLight.Fade.w` marks the lights that cast
shadows, since a light without a tile has -1 for its tile either way. The rasterized capture
can only read tiles, so there such a light still shines through walls (see the limitations). Every shadow ray starts 5 cm off the surface. Then the workgroup sums its 128 samples
into the probe's two tiles in its staging slot, with the same cosine and cos⁵⁰ weights as
`probe_fold.comp`, distances clamped to twice the spacing, and `RecordBlend` blends them in.

Glass, water and anything else `Transparent` is skipped by every probe ray, shadow rays
included, though the top-level structure keeps it, so the trace debug view still shows it.
The rasterised capture and its sun map leave see-through draws out, so for what the probes see
and for the sun's shadow both paths agree; a pane that stopped rays would shut the light out of
a glasshouse, and one tinted by its colour would paint the whole room. They differ in one place:
the rasterised capture reads a local light's shadow from that light's tile in the frame's atlas,
which it shares with the main view, where glass casts a shadow, so there a pane still shades the
probes from a point or spot light, while the traced probes' shadow rays pass it. Cut-outs are still tested, so light passes through the holes in leaves.

A traced batch is `ProbeBudget.Traced` probes (256, 512 or 1,024 by `ProbeQuality`), with no
triangle budget, since a ray's cost hardly depends on the scene's size. The pass's descriptor
sets are written once the probes' storage exists; the probes buffer holds the batch's positions,
spacings and ids, one per frame in flight. Its time shows as the "Light probes" pass in the GPU
timer, after "Shadows"; a rasterised update is timed there too. Traced probes settle within a few
dozen frames, long before the light bounced between walls has built up: each update adds one
more bounce, so a white room has 80% of its bounce after about 10 updates of each probe and 95%
after about 30, as the last few percent change too little to snap.

Depth is stored because irradiance alone leaks. A probe on the far side of a wall sees
bright sky, and blending it in would light the room. Each of the eight probes round a point
is weighted by trilinear distance, by a wrapped cosine that favours probes in front of the
surface, and by Chebyshev's inequality on the depth moments: if the point is further from
the probe than the mean distance it saw that way, the probe probably can't see it, and its
weight falls as the variance allows (cubed, to cut it harder). The point is first moved
0.2 spacings off the surface, three-quarters along the normal and a quarter towards the
viewer, so a probe's view of the surface itself doesn't shadow it. `ProbeGrid.Weight` does
the same sums in C# for the tests, with what the probe saw towards the point in a `ProbeSight`. A probe that saw more than half back faces sits inside
something; the fold writes -1 into its depth tile's first border texel and the lookup
skips it.

`probeIrradiance` in `probes.glsl` tries the layers in order. First the fixed grid: wherever
its eight probes give a total weight of at least 0.001, which is inside the box and up to a
spacing round it, the grid answers. Then the finest cascade that holds the point by the
`Finest` rule, whose origins and spacings come from the frame's `probeCascadeOrigin[4]` and
whose counts come from `probeCascadeCounts` (w is 1 once a cascade layer has been written). Over
the cascade's outermost held cell the answer fades into the next coarser cascade, so the edge
between them doesn't show. When the cascade's probes round the point give a total under 0.001,
because they aren't captured yet or can't see the point, the next coarser cascade is asked
instead. When nothing answers the lookup returns -1, and `softLight` uses the sky.

The lookup uses the bent normal from ambient occlusion, and replaces only the sky's
diffuse light; specular still comes from screen-space reflections, reflection probes and
the sky. Soft light is now worked out in absolute units in `softLight()`: the sky cube times
the environment intensity, or the probe value as captured.

The probes update a few a frame inside `Renderer.Render`, with no waits. `SceneLighting.KeepProbeStorage`
runs before the frame's fence, as above. `LightProbes.Plan` runs before the frame's uniforms are
written. Its `ProbeBatch` (`src/Rendition/ProbeBatch.cs`) moves the cascades to the camera and hands the `ScrollResult` to the scheduler, and
queues a `probe_invalidate.comp` dispatch for each cascade that scrolled, which clears the tiles
of the slots it handed to new probes so they read as uncaptured instead of as the probes that
left. When `FrameView.LightProbes` changes it sets or clears the scheduler's fixed grid and
clears layer 4 the same way. `ProbeLightingKey` hashes the suns' directions, colours and shadow
flags, the environment (a version bumped by `SetEnvironment`), its intensity, the sky's
turbidity, whether the sun's shadow is on, and the sun-shadow, light-shadow, plain-materials and underwater
switches. Not wear and dirt, which neither path draws into a probe. When it changes, `EverythingChanged` marks every probe dirty.
Geometry and the camera are not in it.
`ProbeLightTracker.Follow` compares the frame's point and spot lights with last frame's by `Key`: a
light that appeared, moved, turned, changed colour or range, or went away calls `LightChanged`
for where it was and where it is. The light is compared with what its probes were last marked
for, not with last frame, and a colour counts as changed once any channel is more than
`ColorDrift`, a third, of the brighter colour's brightest channel away. A torch flickering by a
tenth each frame so stays within it, and a light going out never does. Then `Next` picks the batch: where the GPU traces,
`ProbeBudget.Traced` probes and nothing more; otherwise `ProbeBudget.Raster` probes (8, 16 or 32
by `ProbeQuality`), and `ProbeCapturePass.Prepare` culls their draws and cuts the batch at the
triangle budget. Updates are counted in frames, never seconds.

`LightProbes.Record` runs after the shadow tile atlas: the invalidations, the probes' sun map
when it is due, the captures, the fold and the blend, then `Updated` tells the scheduler which
probes are clean. `LightProbes.UpdatesLastFrame` says how many were updated, and `ProbesSettled`, which
is public, is the scheduler's `Settled`, false while the probes are switched off and true on a
GPU that can't run them. Super's `WindowFrames.Screenshot` renders on after its 48
settle frames until `ProbesSettled`, at most `ScreenshotProbeFrames` (2,048) more, through
`ExtraSettleFrames`, and prints how many it took or that it hit the cap; with `Graphics.Lighting.LightProbes`
off it doesn't wait. A whole screenshot run renders without vsync, through
`RendererSettings(…, takingShot: true)`, because nobody sees its frames and the count of frames, not
the time, decides what the shot shows. That covers the last 120 ticks, which are drawn as they play,
the 48 settle frames, the wait for the probes and the shot itself: 168 frames or more that each
waited for the display before. Recordings and profiles keep vsync. At first only the wait for the
probes ran without it, and that alone measured as follows. At 1280×720 on the development machine, Gallery with
`--no-trace` waits 1,534 frames, which took 20.5 s at about 13 ms a frame with vsync and now takes
8.9 s at about 5 ms, for a bit-identical shot. Courtyard with `--no-trace` hits the 2,048-frame cap
either way at about 16.6 ms a frame, as its GPU work is the limit, so it isn't faster. An earlier
attempt made Courtyard about four times slower because it set vsync off after `ApplyGraphics` had
set it on, so the setting flipped twice each frame and each flip remade the swapchain and the
targets, waiting for the device every frame. Setting it once a frame avoids that. The 250 ms
presents to a hidden window measured then didn't come back. Recordings don't wait. `Settled` counts only cascades 0 and 1 and the fixed grid.
Dirty probes in those go before never-captured probes in the coarse cascades, so a light moved
near the camera is picked up within a few frames even while cascades 2 and 3 are still filling
in. A quarter of each batch, rounded down, stays kept for never-captured probes in any cascade
or the fixed grid while any are left, so a light that changes every frame, like a flickering
lantern, can't keep the coarse cascades empty. Under a budget of 4 that quarter is 0 and nothing
is kept; the shipped budgets are 8 or more. A dirty probe keeps its old light in use until it is redone, so a change
fades in over the frames it takes to reach every probe rather than flashing. Without
`GpuAbilities.HalfFloatPairs`, a format compute can read and write two half floats in, the probes are off.
Without multiview they still update, a face a viewport of the atlas. The first face writes each batch's copies
into the instance buffer and the other five draw those same copies, so a capture takes the room
the frame counted for it once, not six times.

`ProbeCascades` is the layout of the live probes round the camera. The renderer moves its own
copy to the camera each frame and passes the origins to the shaders. It keeps four cascades at
0.5, 1, 2 and 4 m spacing. Each is a
box of cells, 32 × 16 × 32 at `ProbeQuality.High`, 24 × 12 × 24 at `Medium` and 16 × 8 × 16 at
`Low`. A cell's index is `floor(position / spacing)`, and a probe sits at the cell index times
the spacing, so probes keep their world positions however the box moves. `Move` snaps each
cascade so the camera's cell is the one at index count / 2 from the origin; the camera therefore
has to cross a whole spacing before that cascade moves. Slots are toroidal: a cell's slot is its
index modulo the box size on each axis, taken positive, with x fastest. A move of n cells along
one axis replaces only the n slices that fell off the far side, and those are the slots
`ScrollResult.NewSlots` lists, to be captured again. A move of a whole box width or more along
any axis, and the first move, makes the whole cascade new (`Teleported`). `Finest(p)` picks the
first cascade where, on every axis, `(Origin + 1) * spacing <= p < (Origin + count - 1) * spacing`,
so the lookup's eight probes are always inside the box; -1 means none holds the point. The shader
repeats this rule and the slot maths.

`ProbeScheduler` picks which probes a frame updates.
It keeps each probe's state in `ProbeStates`, which also holds the probes that aren't clean in a
`ProbeWaitList` and every capture in a `ProbeCaptureQueue`. `ProbeBatchPicker` builds each frame's
batch from them, and `ProbeGridPlacement` says where the fixed grid's probes are.
A probe is `ProbeId(cascade, slot)`, where cascade 4 is the fixed grid; the grid's positions are
given with `SetFixedGrid`. Each probe is never captured, dirty or clean. `Scrolled` makes the
`ScrollResult`'s new slots never captured, `LightChanged(center, range)` makes the clean probes in
range dirty, and `EverythingChanged` (sun, sky or environment) makes all of them dirty; a dirty
probe keeps its old value in use until it is updated. `Next(budget, camera, forward)` returns at
most `budget` distinct probes. Dirty probes in cascades 0 and 1 and the fixed grid come first,
less `Math.Min(waiting, budget / 4)` kept for never-captured probes, where `waiting` counts the
never-captured probes of any group that made the list. Then come
never-captured probes, then the other dirty probes, then clean probes in order of the frames
since their last update. Among dirty and never-captured probes the nearer probe goes first, finer
cascades win at equal distance (squared distance is scaled by `(1 + cascade / 2)²`) and probes in
front of the camera count as nearer (×0.75). Among clean probes the oldest goes first and
distance only breaks ties, so no probe waits longer than about probes ÷ budget frames, or
probes ÷ `refreshBudget` once settled and past the bounce window below. Ties end in the lowest cascade and slot, so the same calls
always give the same batches. `Frame` counts the
calls to `Next`, and ages are in frames, never seconds. `Next` doesn't scan every probe. The probes
that aren't clean are kept in a list, added to as `Scrolled`, `LightChanged` and `EverythingChanged`
change them and dropped from once they are captured. `ProbeWaitList` holds what choosing needs side
by side, in three arrays: which probe, where it is, and its tier. A per-cascade array of places says
where each slot is listed, so a captured probe leaves at once by the last one taking its place.
`Next` reads those arrays from end to end and turns each probe into one 64-bit number (`ProbeKeys`):
from the top its tier, the bits of its scaled distance, its cascade and its slot, so the lower number
is the better probe and the number is also the probe's id. `BringLowestForward` then splits the
numbers around one of them and goes on with the side the budget ends in, which brings the best
`budget` to the front in a few passes, and only those are sorted. A binary heap of candidates did
this before, and cost a sift for nearly every probe when they came farthest first, as a scrolled
cascade lists them: choosing 1,024 of 65,536 waiting probes took 0.90 ms, and takes 0.43 ms now.
Hamlet's CPU was busy 4.3 ms a frame and is busy 3.5 ms. Clean probes are found through a queue of captures in the order `Updated` made them, so
the oldest are at its front: `Next` reads whole frames of captures from the front until it has
enough to fill what is left of the budget, sorts those, and takes the best. A capture whose probe
has been captured again since, or is no longer clean, is skipped, and the queue is packed down when
it fills. A settled frame at High (65,536 probes) so looks at about a budget of probes, not all of
them.
`Settled` means cascades 0 and 1 and the fixed grid are all captured and clean. It reads a count of
probes that aren't clean, kept per cascade as probes change state, so reading it every frame scans
nothing. `LightChanged` doesn't scan every probe either: per axis it works out the cells of each
cascade's box, and of the fixed grid, that the light's sphere overlaps, and checks only those
probes' distance. A light in range of a few cells costs a few probes, and a light outside a box
costs nothing there. Scanning every probe for every changed light took 80% of Crypt's CPU samples
at High, where each flickering torch calls it twice a frame, for its old light and its new one:
its CPU was busy 15.6 ms a frame, and with the cells only it is busy 3.0 ms. A grid whose
positions were never set falls back to checking each of its probes.

Once warm, the probe path allocates nothing on the CPU, whether or not the camera crosses a cell.
`Next` sorts the probes it chose in place, the numbers as numbers and the clean candidates by
`IComparable` (a sort given a comparer would make a delegate), and
refills one list it hands back each call. `Move` hands back one cached `ScrollResult` when no
cascade moved, and on a crossing refills arrays and per-cascade slot lists the cascades own, which
`NewSlots` hands back. The renderer copies the batch into a list of its own and cuts it there. On
the traced path, `TraceScene.Collect` reuses one instance list and one part array for the frame's
top-level structure, and `RayTracing.TopLevel` reuses its array of bottom-level addresses and the
one recycler each top-level target hands to the frame's release list. Three tests measure
`GC.GetAllocatedBytesForCurrentThread` around these calls and expect 0 bytes: one runs scheduler
frames with a light changing every frame, one alternates the camera across cells of every cascade
(`Move`, `NewSlots`, `Scrolled`, `Next` and `Updated`), and one collects the same 60 draws 100
times. A GPU test renders a settled traced red-wall scene for 60 frames with the probes on and
again with them off, and expects no more bytes with them on (both are 73,920 bytes: the rest of
`Render` still allocates about 1.2 KB a frame in that scene). `Rendition.Sample --check` measures
a different scene, the sample's own, over 900 frames after a 240-frame warm-up: 676,800 bytes
(752 B a frame), the same at the commit that made the probe path allocation-free and today
(three runs of each). The two figures are not parts of one total. Neither is zero yet, so
`--check` still exits 1.

The ProbeBudget is 8 raster and 256 traced probes a frame at Low, 16 and 512 at Medium, and 32
and 1,024 at High. The traced path refreshes clean probes for their age at only a quarter of its
budget (`TracedRefresh`: 64, 128 and 256), which `Next` takes as `refreshBudget`, but only once
`Settled` is true and the bounce has had time to build. Each refresh adds one more bounce, so
`Next` counts the clean refreshes it hands out since the last frame that had a never-captured or
dirty probe in any group, and keeps the whole budget until that count reaches
`BounceRefreshes` (12) refreshes of every probe: 768 frames at High, about 13 seconds at 60 fps.
A light change, a scroll that brings in new probes or a new grid starts the count again. It is a
count of refreshes, not a GPU reading, so it is the same on every run. Never-captured and dirty
probes always get the whole budget. Refreshing the whole
budget kept the probe pass busy in a settled scene: at High and 1280 × 720, `--profile` measured
0.97 ms of GPU time a frame in Rooms and 0.62 ms in Bricks, and with the quarter it measures 0.27
and 0.22 ms once the window has passed. At 256 refreshes a frame a probe at High is refreshed
every 256 frames, against every 64 at the whole budget. In the white test room, traced at High,
the near probes settle in 37 frames, and the bounce reaches half its full reading after about
220 frames, 80% after about 740, 90% after about 3,900 and 95% after more than 6,000. Holding
the whole budget for good would reach 90% after about 1,600 and 95% after about 2,600, and
dropping to the quarter at once took about 540 frames for half and 2,100 for 80%. Scenes
whose near probes never settle keep the whole budget: Crypt's swinging lantern dirties probes
every frame (its flickering torches did too, until they had to drift by a third), and Gallery's camera tour keeps bringing in new ones (0.42 ms). On the
CPU, `Next` used to scan every probe each frame whatever the budget, which `--profile` put at about
1 ms a frame at High. Reading only the waiting probes and the oldest captures took the Courtyard's
CPU time from 1.6 to 0.7 ms a frame, and left `Next` under 1% of the game thread's samples.

`ProbeDebugPass` draws `DebugView.Probes`. A frame's `BlendStage.Record` runs it after the transparent pass and only while `_lightProbesInUse`, so with
the probes off it records nothing and no atlases are made. It needs no buffers: probe_debug.vert
builds a 12 × 8 UV sphere (576 vertices) from `gl_VertexIndex` and finds its probe from
`gl_InstanceIndex`. The first instances are cascade 0's cells, placed and slotted with the same
origin and wrap maths as probes.glsl; the rest are the fixed grid's probes, layer 4. Cascades 1
to 3 aren't drawn. A cascade
probe inside the fixed grid's box is moved behind the near plane, since the grid's probes light
that space. The radius is 0.15 × spacing. probe_debug.frag reads the atlases through the lighting
set (bindings 11 and 12), so it works on either update path. It shows the texel of the probe's
own irradiance tile for the sphere's normal, not `probeIrradiance` at its centre, so each sphere
is what that one probe holds, unblended with its neighbours or coarser cascades. An uncaptured
probe (`probeCaptured` is 0) is drawn as a screen-space-thin grey wireframe of 8 longitudes and 6
latitudes, and an inside probe (`probeInside`) is discarded. Depth goes from read-only to
attachment for the draw and back, so the spheres hide each other and the scene behind them.
The view leaves tone mapping and every effect on; unlike the trace view it sets no debug bit.
