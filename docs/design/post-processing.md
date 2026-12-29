# Post-processing design

This page explains how Rendition turns the lit scene into the final picture: ambient occlusion, bloom, tonemapping and grading, screen effects, anti-aliasing, depth of field, and upscaling with TAA or FSR.
It's for people working on the renderer.

## Post-processing

### Ambient occlusion

Ambient occlusion darkens soft light in creases and under things.
Rendition uses ground-truth ambient occlusion (GTAO, Jimenez et al., "Practical Real-Time Strategies for Accurate Indirect Occlusion", 2016).

Each pixel cuts the hemisphere above it into two slices, turned by interleaved gradient noise that changes every frame so anti-aliasing averages the grain.
The slices turn about the pixel's own ray, taken from the projection: every ray runs through the projection's depth axis unprojected, which is the eye under perspective and, with w at 0, the rays' direction under an orthographic view. A sheared view's rays don't run the way the camera faces, so the view's own origin would give the wrong axis.
Along each slice it walks 8 steps each way across the depth buffer, within `view.Indirect.AmbientOcclusion`'s radius, to find the highest horizon on either side.
Surfaces fade out of the search over the last 40% of the radius.
The visible arc between the horizons is integrated against the cosine of the projected normal, which gives the share of the soft light that reaches the point.
The same arcs give the bent normal, the average direction in which the point still sees the sky.
The pass writes both to an RGBA8 target: the bent normal in view space, octahedral, in x and y, and the visibility in z.
Two slices a pixel leave grain, which is taken away in two steps: an average over time, then a narrow blur.

At `OcclusionResolution.Full` with the average over time running, each pixel walks one slice a frame instead of two, pushed to the shader as `slices` with the scale (`AoSlices` in `OcclusionStage.cs`).
The noise turns the slice every frame, so the average of 8 frames still sees 8 directions, and the result is hard to tell from two slices at a much lower cost.
At `Half` each pixel already stands for four, and with the history off nothing gathers the turning slices, so both keep two.

![The Crypt at Full occlusion: left, two slices a frame; right, one](../media/crypt-ao-one-slice.webp)

#### The average over time

`ao_temporal.frag` (`_aoSteadyPass`) averages the occlusion and the bounce over the last frames.
It writes `OcclusionTargets.AoSteady` (the G-buffer's `Occlusion`) and `BounceSteady`, both RGBA16F at its `Extent`.
There are two of each.
A frame writes the pair `OcclusionTargets.Steady` names and reads the other as its history, so the next frame finds last frame's average without a copy.
The occlusion's alpha counts the frames in the average as a share of the most it averages, `occlusionFrames` in `screen_trace.glsl`, and the bounce's alpha holds the depth of the pixel it was traced for.
That is 8 frames, or 16 at `Quarter`: as many as `tracedPixel` takes to visit every pixel of a block. With 8 there, something smaller than a block, such as a crease seen from far off, was traced in only some of the frames averaged, and the average swung with which, so the occlusion flickered as the camera zoomed out.

Each pixel finds where its surface was last frame the way `taa.frag` does.
It uses the camera's reprojection, or the motion vector where that differs from the camera's own motion, with the anti-aliasing shift taken out so a still camera reads its own texel exactly.
It reads the four history texels round that spot and keeps each only if the depth stored with it puts it within a tolerance of the surface.
Below full resolution a texel stands for a block of pixels and traces a different one each frame, so where the block takes in the edge of something in front it traces two surfaces in turn. A history texel counts there while its surface is anywhere in the block, each of the block's pixels followed back the way the traced one was. The block is read only when one of the four texels isn't the traced pixel's own surface, four pixels at a time with `textureGather`. Dropped each time the traced pixel changed surface, as it once was, such a block never averaged, and where everything was small on screen nearly all the occlusion lay in such blocks and flickered with `tracedPixel`'s round. The block's occlusion then mixes its two surfaces, which reaches no further than the block.
That distance is measured along the view by `gapBehind` in `screen_trace.glsl`, which works for both projections.
The tolerance is 5% of the occlusion's radius plus twice what the surface's distance changes by from one occlusion pixel to the next.
That slope is the smaller of the changes to either side, so a pixel on an object's edge measures the object and not the drop behind it.
It's capped at 2% of the distance, so something a pixel thin doesn't accept the wall behind it.

A pixel with no texel left starts over with a count of 1.
Otherwise the new frame goes in with a share of one over the count, which grows to 8 and stays there.
The remembered visibility is first clamped to what the nine pixels round it traced this frame, give or take 0.1, so the floor a figure walked off lets go of its shade.
The history is never thrown out for disagreeing with the frame, since two rays say too little and it would start over on plain grain.
The bent normal is averaged as a direction and the bounce as it is, with no clamp.

A pixel that isn't a number would stay in this history, leak into its neighbours every frame, and bloom would ring it in white.
So the pass takes a traced occlusion or bounce that isn't finite as open and unlit, and skips a history texel that isn't finite as if it were another surface.
`ao.frag` counts a texel of last frame's picture that isn't a number as no light to bounce, and `bloom_down.frag` counts one as black.
`surfaceFrame` in `surface.glsl` falls back to any direction across the surface when the tangent, once the normal is taken out of it, has no length, so a heightfield's fixed +X on a sheer face lights as a number too.

The pass runs only for a frame, with the frame's `MotionHistory`.
A probe's faces are drawn once each, so theirs go straight to the blur.
`OcclusionTargets.HistoryReady` is false on new targets, and after a frame with the occlusion or `RenderEffects.OcclusionHistory` (bit 41, read on the CPU alone) off.
A resize or a change of render scale or `OcclusionResolution` rebuilds the targets, so it's false then too.
The pass is then pushed `historyValid` as 0.
Last frame's view-projection and the motion vectors are kept up while either this history or the picture's is ready, so the average works with anti-aliasing off.
The motion vectors are drawn with the G-buffer, before the occlusion.

#### The blur

`ao_blur.frag` then blurs along the surface.
A tap counts by how near it lies to the plane through the pixel, along the pixel's G-buffer normal.
The tolerance is `PLANE_TOLERANCE`, 5% of the radius, plus `PLANE_SLOPE` for each metre between the two, which forgives a normal map's tilt and a curve.
A tap also counts by how alike the two normals are (`NORMAL_POWER`).
With `RenderEffects.DetailedOcclusion` off (`Graphics.Lighting.DetailedOcclusion`) the blur skips that and reads no normals, and the trace takes four steps each way along a slice instead of eight (`AoConstants.Steps`), about a third cheaper between them.
Testing against the plane, rather than comparing depths, tells a stair's tread from its riser even when the stair is small on screen.

The blur decodes each tap's bent normal and sums the directions, since averaging the octahedral form itself gives a wrong direction where it folds.
It averages the visibility as it is.
It runs twice, across into `OcclusionTargets.AoAcross` and then down into `AoBlurred`, with the step pushed as a constant, and carries the frame count through in alpha.
It reaches 3 pixels each way while the count is below a quarter of the most (as it is with the history off), 2 below three quarters, and 1 after that.
A pixel with nothing drawn in it is written as fully visible without reading any taps.

#### Half resolution

At `OcclusionResolution.Half`, the default, the occlusion targets are `OcclusionTargets.Extent`, half the scene's size each way, rounded up.
The pass works the way the [traced reflections](lighting.md#reflections) do at half resolution.
Each texel works out the occlusion of one pixel of a 2 × 2 block, the one `tracedPixel` in `screen_trace.glsl` picks from the frame number, with that pixel's own depth and normal.
The pass is pushed the scale, 1, 2 or 4, and so are the average and the blur.
At `OcclusionResolution.Quarter` the targets are a quarter of the scene's size each way, rounded up, the scale is 4, and each texel works out one pixel of a 4 × 4 block.
`tracedPixel` then takes the scale: the frames go round the block's four quarters as they go round a 2 × 2 block, and each round takes the next pixel of every quarter, so any four frames in a row spread over the block and sixteen visit every pixel.
`OcclusionTargets.Scale` holds the scale, from `ScaleOf`.
Below `Full` the trace (`ao_small.frag`, which is `ao_trace.glsl` as `ao.frag` is, with `KEEPS_SURFACE`) also writes the depth and the octahedral normal of the pixel each texel was worked out for, into `OcclusionTargets.Surface`: R32F and RG16F, which hold both exactly as the G-buffer does.
The average and the blur read those instead of the full-size targets, where neighbours two or four pixels apart rarely share a cache line.
On a GTX 1650 at 1920 by 1080 that took the average and the blur from 0.42 to 0.31 ms at `Quarter`, and the trace cost no more.
At `Half` with the screen bounce, and with the block read only where it is needed as well, they went from 0.83 to 0.53 ms, and the trace from 2.8 to 3.0.
At `Full` there is no `Surface`, and they are bound to the scene's own depth and normals, which are the same thing.
The passes take the frame's set to know the frame number, which gives them the screen pixel each texel was worked out for.
At half resolution the blur always reads 3 texels across, since each is two pixels wide and the lighting spreads them once more; a wider blur took too much darkness out of corners.
At quarter resolution it reads the same 3 texels, which are four pixels wide each.
Its two neighbours fall to half weight as the history fills.

`screenOcclusionAt` in `screen_occlusion.glsl` reads its own texel at `Full`, which it tells by comparing the target's size with the depth buffer's.
At `Half` it blends the four texels round the pixel by how near each one's worked-out pixel is and how close its depth is (`OCCLUSION_DEPTH_FALLOFF`).
At `Quarter` it does the same with the scale 4, which it tells from the target being less than half the depth buffer's size along either axis.
It sums the bent normals as directions as the blur does, so occlusion doesn't spill across the edge of something in front.

A texel averaged over four frames or more has been worked out for every pixel of its block, so it belongs to the block's middle and not to this frame's pixel.
At `Quarter` a block takes sixteen frames to go round, and the count goes up to 16, so a texel belongs to the middle once the count is full.
`screenOcclusionAt` reads the frame count from the texture's alpha and slides where it takes the texels to sit from one to the other.
Without that, the shade of a crease would move by a pixel every frame.
A change of `Renderer.Settings.OcclusionResolution` rebuilds the targets as a change of render scale does.

#### Using the occlusion

The overhead occlusion reads the sun's first cascade to see what stands over a point, and takes 8 taps over its disc.
In a frame with no sun shadow (`shadowCascades` is 0) it reads none, since the map and its matrix still hold the last frame that drew one.
It is `overheadOcclusion` in `ao_overhead.glsl`, which `ao.frag` includes.
Taps scattered over a 4096 map rarely share a cache line, so each is costly, and more taps change the picture very little.
With the average over time running, a frame takes only some of the 8: 2 at `Full` and 4 below it, every fourth or every second point of the disc, starting at a different one each frame, pushed as `overheadTaps` (`AoOverheadTaps` in `OcclusionStage.cs`).
The average gathers the rest, as it does the slices.
The frame that starts the history (`HistoryReady` false) takes all 8, since it has nothing to gather them in.
A pixel whose history is dropped later, such as ground a figure has just walked off, has only that frame's taps until the average fills again.
The visible arcs are taken as a share of what the same slices would let through with nothing in the way, `cos(n) + n sin(n)` each for a normal at angle `n` in the slice, so open ground reads 1 on every frame whichever way its slices turned: a slice the normal leans along lets through more than 1 and one across it less, and two of them average to 1 only over many frames.
Each step reads the depth at its pixel's centre and stands there: read between centres, a slope seen at a slant comes out off its own plane, and flat ground shades itself by a few percent.
The shade, 1 less the visibility, is multiplied by `strength`, kept at 1 at most, and raised to the contrast from `frame.shadowSettings.z` (`Occlusion.Contrast`, 0.25 to 4, and 1 where the block holds 0).
At a strength up to 1 and a contrast of 1 that is the visibility mixed towards 1 by the strength.
The overhead term follows the surface's slope across the shadow map, worked out from two directions along the surface carried through the map's matrix: the map scales its depth and its width apart, so the normal itself can't be carried through.

Lighting reads the environment's irradiance along the bent normal, mixed towards the surface's own normal as far as the point is visible.
So open surfaces keep their normal map detail, which the blurred bent normal has lost.
Environment, probe and the untraced share of reflections are multiplied by Lagarde's specular occlusion, `saturate(pow(NoV + ao, exp2(-16 * roughness - 1)) - 1 + ao)`.
That dims the reflection most on rough surfaces and at grazing angles.
A traced reflection already sees what's in the way and isn't occluded again.
Visibility also stands in for the direct lights that have no shadow map of their own.

Screen-space occlusion only knows what the camera sees, so it can't tell that a car's underside hangs over the floor.
To cover that, the same pass searches a wide area of the shadow map for anything above an upward-facing point.
The result is a soft shadow under and around objects, with no extra render pass.
It works only inside the area the shadow map covers.

Occlusion on its own darkens a crease as if its walls were black.
Real walls pass some light on, so the lighting pass adds that bounced light back with the multi-bounce fit from Jimenez et al.'s GTAO paper.
It uses the surface's base colour, so a white crease darkens less and a red one takes on a red tint, while a dark crease keeps the plain result.
It applies to environment light only; the direct lights that use occlusion in place of a shadow map keep the plain value.

### Screen bounce

The multi-bounce fit only guesses at the walls' light from the point's own colour.
The screen bounce reads it from the screen.
It's screen-space indirect lighting with visibility bitmasks (Therrien et al., "Screen Space Indirect Lighting with Visibility Bitmask", 2023), found by `gatherBounce` in `ao_bounce.glsl`, which `ao.frag` includes, from the same slices as the occlusion.

Each slice's half circle above the point is cut into 32 sectors of a `uint`, spaced by `sin(angle) * 0.5 + 0.5` so each holds the same share of the cosine.
A surface the walk finds covers the sectors from its front to a back guessed 0.4 m behind it (`BOUNCE_THICKNESS`), since the depth buffer holds only fronts.
The sectors it covers that nothing nearer covered already are the ones it lights the point through.
Its light is the history texel it reprojects to with `previousViewProjection`, clamped to 16 so one glint can't flash, times the share of sectors, times how much it faces the point.
The walk goes near to far, so a near surface hides the one behind it, which the horizon search can't tell.
Slices are weighted by their projected length, as the occlusion's are.

The occlusion's 8 steps cover its own radius.
When the bounce's radius looks wider on screen, 4 more steps go on from one to the other, and they only gather light.
Surfaces fade out over the last 40% of the bounce's radius.
The pass writes the light, already times the strength, to a second target, `OcclusionTargets.Bounce`, B10G11R11 at its `Extent`.
The average and the blur take it through the same steps with the occlusion's weights, into `BounceSteady`, `BounceAcross` and `BounceBlurred`, and `screenOcclusionAt` blends it with the occlusion's weights.
Lighting adds `bounce * baseColor * (1 - metallic)` to the soft light, scaled down by the bake weight, since a lightmap holds its own bounce.
It isn't added on toon or water pixels.

`frame.occlusion` packs the occlusion's radius and strength in x and y, and the bounce's strength and radius in z and w.
`Occlusion.Pack` sets z to 0 when `ScreenBounce` or `AmbientOcclusion` is off, when there is no last frame to read, and when a probe is being photographed.
`ao.frag` then writes black, so the average doesn't read the traced bounce and the blur reads none of it; the lighting doesn't use what the blur writes.
With `ScreenBounce` off, `OcclusionStage` also traces with a pipeline that has the bounce compiled out, and with `SunShadows` off one without the overhead occlusion (`OcclusionCuts` and `ao_cuts.glsl`, see [Shader parts](rendition.md#shader-parts)).
All of them share one layout for the trace's images, so one bind group serves any.
`frame.shadowSettings.y` holds the direct share, `OcclusionSettings.Direct` kept within 0 to 1 by `Occlusion.Direct`, and 0 with `AmbientOcclusion` off.
`lighting.frag` turns it into `directAo`, `mix(1, screenAo, share)`, which multiplies the light of a sun or local light with a shadow map, and the baked mask's part of a lightmapped pixel's light.
A sun's takes it after the shadows' strength, which lightens the shade of the shadow map and of the baked mask and not the occlusion.
A light with neither takes `screenAo` whole.
A material with `MaterialFlags.NoOcclusion` writes its own occlusion in the normal target's alpha moved up past 1, from `OPEN_SIDE` to `OPEN_SIDE + OPEN_SPAN` (`waterSide` in `surface.glsl`), below puddle water's `WATER_SIDE`.
The lighting reads that as `screenAo` 1 (`openSide`) and takes the occlusion back out with `sideOcclusion`, both in `common.glsl`.
The occlusion pass doesn't read the mark, so such a surface still shades its neighbours.
The local lights' daylight fade sums the suns without any occlusion, and the light limit sums them with it.
Both shaders skip the bounce on 0.
The frame flags have no bit left, so the switch travels this way.

History is the lit picture: the anti-aliased frame when anti-aliasing is on, otherwise a copy of the HDR target, which is kept while reflections or the bounce want it.
The bounce reads the frame before glass and particles were blended, except where anti-aliasing has blended them in.
It reads specular light as if it were diffuse, which can carry a bright reflection onto a neighbour.

Its limits are those of the screen:

- A surface off screen or behind another gives nothing, so the bounce changes at the screen's edges and behind a thin pole that moves across.
- The thickness is a guess: a thin pole is taken as 0.4 m deep and hides more than it should.
- Light travels one hop a frame, so two facing walls build up the bounce between them over a few frames rather than at once. Nothing but the walls' colour, which is below 1, stops it growing past what one bounce would give.

### Limits of the history

- The history is checked by depth alone. After a cut to another scene, surfaces that happen to lie where the old ones did keep the old occlusion for up to 8 frames, 16 at `Quarter`, held near the new by the clamp.
- The bent normal is stored in view space with no previous view to turn it by, so it trails by a few frames while the camera turns fast.
- The bounce has no clamp, so a light that goes out leaves its bounce for about 8 frames.
- A 2 × 2 block that lies across the edge of something in front is traced for one surface in one frame and the other in the next. The depth check starts its history over each time, so it keeps one frame's grain.

### Bloom

Bloom has no brightness threshold.
Every pixel gives away a small share of its light, so only really bright things show a visible glow.
That's closer to how a lens scatters light, and nothing pops as a surface crosses a threshold.
`PostSettings.Bloom` adds to the share, which starts at 5%.

`BloomPass` spreads the light with a `BlurChain`, which halves an image several times and then grows it back.
[Fog scattering](lighting.md#fog-scattering) uses the same chain, with its weights in alpha, so `bloom_down.frag` and `bloom_up.frag` carry alpha along.

#### Lens dirt

The dirt on the lens is `LensSettings.Dirt`, a texture the tonemap multiplies by bloom's widest result and the dirt's `Strength`, and adds to the scene.
A cutscene's focus replaces the finish's lens, so `Director.Show` keeps the dirt as it keeps the motion blur.
It's added beside the lens flare, before exposure and outside the speed blur and the fringes, since it sits on the lens.
The tonemap already uses all four groups WebGPU allows, so the texture is binding 3 of the pass's own group, and the strength is `lensDirt.x` at the end of `FrameScreenBlock` rather than a push constant, which would need a fifth group on the web.
`TonemapParts.LensDirt` cuts the part out of the pipeline when there's no dirt, and the binding then holds the texture table's white texel.

`TonemapPass` keeps a bind group for each frame slot and makes it again when that slot's dirt changes, so changing the dirt never waits for the GPU.
It compares the texture objects, not their views, since a new texture's view can reuse the handle of one that was destroyed.
`PostStage.TakeLens` treats dirt whose texture is gone as a clean lens.
`PostGrade.Without` drops the dirt with `RenderEffects.Bloom`: without bloom there's nothing to light it.
`RenderEffects` has no bit left for a switch of its own, and nothing below the finish needs one.
So `GraphicsPicture.LensDirt` stays in Super: `UploadedItems.WithPostTextures` leaves the dirt out of every finish while it's off.

A picture camera without a finish of its own has a clean lens, as it has no vignette.

### Tonemapping

Tonemapping squeezes the scene's unbounded light into what a screen can show.
It uses AgX by default, Stephen Hill's fit of the ACES film transform when `PostSettings.Tonemapper` asks for `Aces`, and Khronos PBR Neutral for `Neutral`.

`PostGrade.Curve` fills `frame.curve` (after `colorMatrix`).
x is 0 for AgX, 1 for ACES and 2 for Neutral; y and z are the AgX look's power and saturation; w is how much of the artist's table shows.
The bake picks the curve with a branch that is the same for every cell, so there is no second pipeline and no `RenderEffects` bit.

AgX is Benjamin Wrensch's minimal form of Blender 4's.
An inset matrix pulls each colour a little towards white, then log2 encodes it between 2^-12.47 and 2^4.03 (about 10 stops below middle grey and 6.5 above), and a sixth-order polynomial fits the contrast curve.
The look then works on those display values: luma is taken first, each channel is raised to the power, and the result is pushed away from that luma by the saturation.
`AgxLook.Punchy`, the default, is Wrensch's 1.35 and 1.4; `AgxLook.Base` is 1 and 1, which leaves the curve alone.
Last, the outset matrix and a 2.2 power turn the result back into linear colour for the sRGB target.

Middle grey 0.18 comes out at about 0.21 through ACES and the base look, so swapping those needs no exposure change.
Punchy's power takes it to about 0.12, near 0.8 of a stop darker.
The ACES fit works in ACES's own colour space, so very bright colours fade towards white instead of shifting hue.
`ACES_EXPOSURE` in `tonemap.glsl` keeps the scene as bright as the lighting was balanced for.
PBR Neutral is written from the Khronos specification and keeps its Apache 2.0 notice.
Under a peak of 0.76 colours pass through with only a small offset in the darks, and above it the peak rolls off towards 1 while the colour eases towards white.

### White balance

White balance is a 3x3 matrix built on the CPU each frame by `PostGrade.WhiteBalance`.
`PostGrade.ColorMatrix` multiplies it with the channel mixer and the hue shift, in that order, into one matrix, `frame.colorMatrix` (a mat4, after `fog`).
The mixer is the identity plus `ColorGrade`'s `RedFrom`, `GreenFrom` and `BlueFrom` as its columns, for System.Numerics' row vector on the left.
The hue shift is Rodrigues' rotation about the grey axis, so grey stays grey and +120 degrees takes red to green.

`Temperature` picks a black-body white from 4000 K at -1 through 6500 K at 0 to 12000 K at 1, evenly in mireds, from Krystek's fit of the Planckian locus in CIE 1960 uv.
`Tint` moves it up to 0.02 off the locus, square to it, positive towards green.
The matrix adapts that white to the 6500 K one by Bradford cone scaling, wrapped in the Rec.709 to XYZ matrices, so it acts on linear Rec.709.
A camera balanced for bluer light than the scene's turns the picture warmer, so positive `Temperature` warms and positive `Tint` pulls towards magenta.
0 and 0 give the identity.
Neutral is the 6500 K black body, which sits a little off D65, so it isn't the sRGB white.

White balance is applied after exposure and before contrast, saturation and the curve.
`view.Effects.Finish` refuses values outside -1 to 1.
`WhiteBalance` itself clamps them and counts NaN as 0, so Rendition used alone never uploads a broken matrix.
Probe captures never reach the tonemap, so neither setting is in the lighting hashes.

### The grade's table

Everything between exposure and the finish is the same for every pixel.
So `grade_lut.comp` bakes it into a 64³ RGBA16F storage image, and `tonemap_pass.glsl` does one filtered read of it per pixel after it has applied the exposure and the bloom.
The bake runs, in order:

1. The colour matrix.
2. Contrast round middle grey.
3. Saturation.
4. The curve.
5. The gain and the lift.
6. The tones and split toning.
7. The artist's table.

Linear light is too wide for 64 cells, so each axis is log2 of the light plus 2^-10, from 2^-10, which is black, to 2^8 times white, past which the light is held.
`grade_lut.glsl` holds the shaper both shaders use.
AgX's own encoding spans about 16.5 stops, so 18 stops in 63 steps samples the curve's slope well.

`GradeLut.Take` packs what the bake reads into a `BakeKey`, from `PostGrade.Without`'s settings, with the artist table's image view and the number of live shader reloads.
It leaves out exposure, the vignette, grain, sharpening and bloom, which are worked out a pixel at a time.
`Record` compares the key's bytes with the last bake's and returns when they match, so a frame with an unchanged grade records nothing.
`Bakes` counts the bakes for the GPU tests.
The reload count has one added so a key of 0 matches no wanted bake, and a live shader reload bakes the table again.
Off Vulkan there is no live reload, and the count stays 0.

There is one table, not one per frame in flight.
The bake waits on the GPU for nothing.
It runs through the GPU layer, whose compute pass begins after everything recorded before it on the queue, last frame's tonemap among them, and whose barrier after the dispatch puts it before this frame's.

The tones and split toning work on display colour put through a 2.2 power, where the eye splits the picture into shadows, mid-tones and highlights.
The shadows fade out between luma 0.05 and 0.45, the highlights fade in between 0.55 and 0.95, and the mid-tones are what is left.
The tones scale each channel, so black stays black.
Split toning adds its colour with its own luma taken out, so it moves the hue and not the brightness, and `SplitBalance` moves the turn from 0.5 to between 0.1 and 0.9.
`frame.look.y` is 1 only when one of the five is set, so an ungraded picture skips them.

An artist's table is a `CellVolume`, a 3D RGBA16F image of its own cells, which the bake reads with a linear sampler over sRGB-encoded colour, as grading tools make them.
Only 0 to 1 goes through it: the part of the colour past either end is added back after, so a neutral table gives back what came in, which the GPU test checks within a step.
Without a table, or at a blend of 0, `Without` drops it and the bake reads a 2-cell neutral one, so the descriptor is never empty.
Each bake points its frame slot's set at the table it reads, which is free to change since that slot's last frame is done.

`ColorLuts` keeps the tables and the neutral one.
`Destroy` hands a table's volume to the retired slot of the last frame submitted, as other resources go, and puts its index on a free list the next `Create` takes from.
The grade forgets its last bake then, so a new table whose view reuses the old handle still bakes.
`RendererLuts.Create` waits for the upload, so a Super game makes them while content loads.
Super cooks `.cube` files and `.lut.png` strips with `LutCooker` into `ColorLutData`'s own small format: `RLUT` and a version, then the halves.

### Screen effects

Screen effects are the fringes, speed blur, soft blur, flash, fade, edge tints, loss of colour and paper texture laid over the finished picture.
`ScreenEffects` lives in `PostSettings.Screen` rather than in a pass or a setting of its own, and Super adds a component of the same type on top.
Keeping them in the finish means they blend with every other part of a look through `PostSettings.Lerp`, a level can carry a paper texture as part of its look, and Rendition used alone needs nothing new.
A pass of its own would need a target and a copy; these all fit into the two passes the picture already takes.

A game's hit flash and hurt edge change every frame and come from game code that doesn't own the level's look.
So the component (or `view.Effects.Screen`) is laid over the finish's own with `ScreenEffects.Over`: each effect that isn't zero there wins, and the rest keep the finish's.
`Newest` tracks the component, so the entity added or changed last wins, as with the other single-entity settings.

None of it reaches `GradeLut.Take`'s `BakeKey`, so changing the effects never bakes the table again, which the GPU test counts with `GradeLut.Bakes`.
`FrameUniformWriter` packs them with `PostGrade.Screen` into `FrameScreenBlock`, eight vec4s of the frame block.
They are `screenLens`, `screenFlash`, `screenFade`, `edgeTint`, `secondEdgeTint`, `screenCanvas`, the retro pixels' `screenRetro` and `lensDirt`, in `common.glsl`.
Every amount is clamped to 0 to 1, and a zero colour gives a white flash.
Field names across the `Frame*` blocks are unique, since the std140 offset test finds them by name.

#### Fringes and speed blur

The fringes and the speed blur are in `tonemap_pass.glsl`, on the scene's light before exposure and the grade's table, so a lamp's streak keeps its brightness.
`scene()` takes 16 taps from the pixel towards the blur's centre, a quarter of the way at 1.
The taps start at frame noise, so the steps come out as fine grain that the finish's dither hides (anti-aliasing runs before, so it doesn't see them).
Each tap goes through `fringed()`, which reads red and blue displaced by the distance from the middle cubed, and green in place, so both together cost up to 48 reads a pixel.
To read between pixels, the HDR and bloom targets are bound with the linear sampler; at a pixel's centre that reads the same as the nearest one would.
`glowing()` reads them with `textureLod` at level 0, since the noisy tap positions would make implicit derivatives pick a blurred level.
At 0 both skip their loops, so they cost nothing when unused.
`Picture.SpeedBlur` is the switch that turns the speed blur off.

#### Soft blur

The soft blur behind a pause menu, `ScreenEffects.Blur`, borrows bloom's work rather than blurring again.
Bloom's chain already ends in a wide blur of the scene's light.
So `softened()` in `tonemap_pass.glsl` reads that texture at the pixel, counted twice, and at eight points on a ring `SOFTEN_REACH` (3) of its texels away, and `glowing()` mixes the sharp scene towards it by the amount.

The amount rides in `screenRetro.w`, which the retro pixels leave free.
`PostGrade.Screen` clamps it there, and `FrameUniformWriter` keeps it when it writes the retro settings over the same vec4.
Since the blur needs bloom's texture, `PostStage` records bloom while the blur is above 0 even when `RenderEffects.Bloom` is off.
The tonemap still adds no glow or lens dirt then, because the bloom mix reads its own switch and `PostGrade.Without` drops the dirt.
`PostGrade.Without` clears the blur with the other screen effects under `RenderEffects.ScreenEffects`.

The interface asks for the blur without touching the world.
A `Backdrop` wraps its cover in a `BlurModifier`, which writes the largest amount laid out this frame into `UiWorld.Blur`, reset at the start of each `UiTree.Layout`.
`UiWorld.Present` then sets it on the view's look for the frame when it's above the finish's own `Screen.Blur`.
So taking the backdrop off the interface takes the blur away on the next frame, and a game's own blur is never lowered.

#### The finish pass

The rest is `screenEffects()` in `finish.frag`, after the vignette and before the dither and grain, on linear colour.
It applies the paper, the loss of colour (Rec. 709 luma), the two edge tints, the flash as a screen blend (`1 - (1 - c)(1 - flash)`, so it never passes white) and the fade as a mix.
The edge mask is a rounded square, `smoothstep(0.35, 1.1, r) * 1.5` of the fourth-power distance, clamped after the strength.
So strength 1 covers the edges, and a half strength still reaches three quarters at the corners.

The paper comes from the bindless table.
The finish pass binds `ResourceTable.GroupFor` as group 2 and reads `textures[slot]` at `gl_FragCoord / tile`, so it stays put on screen.
`screenCanvas.w` is the slot or -1, and `FrameUniformWriter` sends -1 when the texture is gone, so a destroyed paper never reads a freed slot.
Super names the paper by its content index (`TextureRef` turns into a `TextureHandle`), and `UploadedItems` swaps in the renderer's handle, as it does for the colour table.

#### Cutting the unused effects

Most frames have no fringes, speed blur, soft blur, split screen or dissolve, but a branch the frame never takes still costs its shader registers.
On an integrated GPU such as an M1, where the tonemap and the finish run at the window's size, that cost showed in their time.
So both passes keep a pipeline for each mix of their parts (see [Shader parts](rendition.md#shader-parts)).
`TonemapCuts.Kept` drops the fringes, the speed blur and the soft blur when their amount isn't above 0, and the lens dirt when there's none, after `PostGrade.Without` has cleared them for a switched-off effect.
`PostStage.TakeLens` picks the mix once a frame, and the bloom it records for the soft blur follows the same mix.
`FinishCuts.Kept` drops the split screen when there's none, the held picture's blend below a dissolve (cuts and fades read only the new picture), and the Catmull-Rom resize when the picture is already the window's size.
Compiled with every part cut, the tonemap goes from 35 texture reads to 5 and the finish from 33 to 7.
On a discrete GPU both passes took about the same time before and after.

#### Skipping the finish pass

With the dither off and none of its effects showing, the finish pass would only copy `Ldr` to the window.
`FinishCuts.OnlyCopies` finds those frames, and `FinishStage.WindowToFill` also asks for a picture of the window's size and a window in 8-bit sRGB, the format of `Ldr`, so the colours come out the same.
The tonemap then draws with `tonemap_window.frag`, which writes the same colour to `Ldr` and to the window's image, and the finish pass isn't drawn.
Both shaders are `tonemap_pass.glsl`, which `tonemap_window.frag` includes with `TONEMAP_WINDOW` defined.
`Ldr` is still written, since a transition that starts on the next frame holds it.
The window's image is readied (`GpuSurface.Begin`) before the tonemap in every frame.
The debug lines, the grids, the interface and a capture draw over or read the window's image after it, as they do after the finish pass.
Picture cameras always draw both passes.

### Lens flare

The lens flare (`Passes/LensFlarePass.cs`) is split in three: finding the lights on the CPU, measuring how much of each is seen on the GPU, and drawing.

`LensFlareFrame` works on the CPU before the frame is recorded, with nothing allocated.
It finds the lights that flare: the sun, when `SkyModel.SunIndex` gives one that isn't the moon and it lies in front of the camera, then the view's named lights while they fit, up to `LensFlareSettings.MaxSources` (4).
Each becomes a `FlareSource`: its uv from the top left, the depth something must lie beyond to leave it seen (0 for the sun, which only the sky leaves seen), how far round it to look, and its colour.
The colour is dimmed by the height fog from `Fog.Pack`, taking the sun as 10 km away, and faded to nothing over the last 8% of the screen towards each edge.
Then it writes one `FlareQuad` per element per light, at most 64, each placed on the line from the light through the middle and coloured by its light and the settings' intensity.

`LensFlareVisibility` works out how much of each light is seen, on the GPU, so nothing is read back.
`lens_flare_visibility.comp` runs one group per light.
Each of its 64 threads reads the depth at one point of a Vogel disc round the light, at least 3 pixels across and at most 0.05 screen heights in radius.
Points off screen count as covered.
The share seen goes into a ring of four frames in a small storage buffer, along with the value the flare is drawn with: the most of the four under TAA, or this frame's alone without it.
The ring starts afresh when there is no history, after a frame with no flare, when the number of lights changes, and when a light's uv moves more than 0.1 in a frame, as on a cut.

The set holds the buffer (which compute and vertex shaders read), the depth and the clouds' picture, and is a bind group the GPU layer makes, as is the exposure meter's.
Its binding 2 is the clouds' half-size picture (see [Clouds](lighting.md#clouds)).
For a light as far off as the sun, `skyTransmittance` counts each point of the disc that sees the sky as the picture's alpha there.
So the clouds dim the flare as they cover the light, and a thick one hides it.
Without clouds the stand-in texel lets everything through.

`LensFlareDraw` copies the quads into the ring slot's buffer and draws them as instanced quads into a half-size target in the HDR format, adding onto black.
`lens_flare.vert` reads the light's visibility from the buffer and folds a quad with none to a point.
A frame that skips the flare clears the target once, and later skipped frames leave it alone.
The tonemap reads the target at set 1, binding 2, and adds it to the scene and bloom before exposure.
It goes outside the speed blur and the fringes, since it's light in the lens and shouldn't move with the scene.
That set is laid out from `tonemap.frag` through the GPU layer (see [GPU layer](gpu-layer.md#gpu-layer)).
The flare is recorded inside bloom's `GpuTimer` span, so the stats panel counts it as bloom.
`PostStage` reads the exposure step from `ExposureClock.Step`.

In Super, `FrameMaker` copies `ViewLights.LensFlareSettings` into `FrameView.Picture.LensFlare`.
The API lives on `ViewLights` (`LensFlare` and `FlareLight`) through `ViewLensFlare`, which joins the named lights to the settings' own in one array, because `ViewEffects` is at Roe's member limit.
`WorldLights` reads the newest `LensFlareSettings` component.

### Paint

The oil-paint look (`Passes/PaintPass.cs`) is an anisotropic Kuwahara filter with polynomial sector weights, written from Kyprianidis, Kang and Döllner (2009) and Kyprianidis, Semmo, Kang and Döllner (2010).
A Kuwahara filter replaces each pixel with the mean of whichever neighbouring region varies least, which flattens areas into strokes while keeping edges.

It runs in `PostStage` after bloom, which reads the picture unpainted, and before the exposure meter and the tonemap.
It works in HDR on the picture the tonemap reads: the resolved image under anti-aliasing, or the HDR target without it.
It paints that picture in place, in two steps.

#### The filter

`paint_filter.comp`, which `Passes/PaintFilter.cs` dispatches, paints a half-size picture in `GBuffer.HdrFormat`.
That picture is made the first time a frame paints, so a game that never paints never holds it.

Each 16 x 16 group first asks whether any of its pixels will be painted, taking the farthest of the four scene pixels each covers, since paint only grows with distance.
A group with none writes the picture as it is, unfiltered, and skips the tile, since the composite won't show it there.
Otherwise it loads the half-size picture round it into shared memory once, with an apron of 11 pixels on every side (`REACH`, which must match `PaintConstants.MaxReach`).
Each half-size pixel is the mean of the four it covers, read with one linear tap.
Colours are exposed with this frame's exposure and squashed into 0 to 1 by dividing by one plus the largest channel, which keeps the hue, so the sun doesn't drown every sector's variance.
They're stored as halves.
A group whose steepest gradient is below `FLAT`, such as clear sky, writes the picture as it is.

The group then works out the structure tensor from Sobel gradients summed over the colour channels, and smooths it over 5 x 5.
From its eigenvalues it gives each pixel an ellipse along the edge it sits on: the radius times one plus the anisotropy along it, capped at the apron, and divided by the same across it.
So a clear edge gets a stroke up to twice as long and half as wide.
The ellipse is cut into eight overlapping sectors with the polynomial weights of the 2010 paper.
Each tap, on a grid over the unit disc, adds to the sectors it falls in.
A sector's mean colour is weighted by `1 / (1 + (hardness * variance)^4)`, so a flat sector counts far more than one across an edge.
The pixel is the weighted mean of the eight, unsquashed and divided back by the exposure.
`Hardness` is 200 at sharpness 0 and 30 times that at 1.

#### The composite

`paint_composite.frag` lays the half-size result over the full-size picture with premultiplied blending, as much as `paintMask` in `paint.glsl` gives each pixel.
That's the amount, or the amount times a smoothstep from near to far along the view, with depth 0, the sky, counting as far.
Below `PAINT_CUT` (0.02) it discards, so the pixel stays bit for bit as it was.
Bloom reads the picture before the paint, so the glow keeps its shape; the meter reads it after.

`PaintConstants.For` turns `PaintSettings` into the push constants on the CPU, with nothing allocated.
The brush is given in pixels of a picture 1080 tall and scaled by the display height, not the render size.
It's then halved for the half-size picture and capped at the 11 pixels the tile holds.
So past about 1485 pixels tall the largest brush is smaller than asked for, and strokes along an edge stop stretching sooner.
It clamps what Super would refuse, since Rendition used alone doesn't check: the amount to 1, and near to just short of far.
The filter and composite sets are written once with `Descriptors.ImageWrite`, and again when the source changes, and the half-size target is dropped on a resize.
`GpuTimer` reports the two steps as "Paint", between "Bloom" and "Tonemap".
Most of paint's cost goes to loading the tile and working out the tensor, not to the taps.
A frame that paints nothing costs nothing.

In Super, `ViewEffects.Paint` checks the settings with `PaintChecks` and keeps them in `ViewLook`, which holds the finish, the screen effects and the paint together, because `ViewEffects` is at Roe's member limit.
`WorldLights` reads the newest `PaintSettings` component, and `FrameMaker` copies `ViewLook.Paint` into `FrameView.Picture.Paint`.

### Auto exposure

Auto exposure meters the frame on the GPU and never reads it back.

Before the tonemap, `exposure_histogram.comp` reads the image the tonemap and bloom read (resolved, or HDR without anti-aliasing), so it sees the lit frame before bloom.
It puts each pixel's luminance into one of 64 bins spanning -8 to +16 EV.
A pixel adds a whole-number weight rather than 1, so the bins stay exact integers.
The weight is `1 + round(centre * 15 * (1 - 2|uv - 0.5|^2))`: 1 at the corners, 1 everywhere at a centre weight of 0, and up to 16 in the middle.
At 4K that is at most 133 million a bin, well inside a `uint`.
Each 16 x 16 group counts into shared memory first, then adds its bins to a storage buffer.
Black, negative and NaN pixels go to the first bin, and anything past the top, such as a sun disc of 30000, to the last, so nothing overflows or falls outside.

`exposure_adapt.comp` then runs as one group of 64.
It reads and empties the bins, takes the mean bin centre of the 40th to 95th percentile, and clamps it to `MeteringSettings.Darkest` and `Brightest`.
It moves the stored EV towards that by at most the rise or fall it's pushed.
Both passes read one push constant block (`Metering` in `exposure.glsl`, `MeteringConstants` in `ExposureMeter`), which each pass sets as it runs, since they are two compute passes on the GPU layer.

The tonemap reads the EV from the same buffer through the meter's own bind group (`ExposureMeter.Group`, laid out by `ExposureMeter.Layout`).
It multiplies by `0.18 * 2^-EV`, which puts the metered brightness at middle grey, on top of `PostSettings.Exposure`, which then works as compensation.
The buffer is the `ExposureState` block in `exposure.glsl`: the bins, the adapted EV and a pad, a layer buffer zeroed once at start by a `WriteBuffer`.
`Passes/Exposure.cs` does the same sums on the CPU for the tests.
The time the two passes take counts towards the tonemap's in `GpuTimer`.

The CPU only keeps time (`ExposureClock`).
`Exposure.Aim` turns the settings into an `ExposureAim`, and each frame's `ExposureStep` carries it with the change in `FrameView.Time` since the last metered frame.
The rise is `AdaptationSpeed` times that, and the fall `Metering.DarkSpeed` times it.
`Exposure.Speed` turns a speed of 0, and any speed that isn't finite and above 0, into the default (2 into the light, 1 into the dark), because a negative step would flip the shader's clamp.
`Aim` also holds the centre weight to 0 to 1, and drops a limit that isn't a number or a darkest past the brightest, which would make GLSL's `clamp` undefined; missing limits are `±float.MaxValue`.
`view.Effects.Finish` refuses all of those instead, in `FinishChecks.Metering`, so only Rendition used alone relies on the fallbacks.

The first metered frame snaps to the target.
So does the first after metering was off, and the first after time went backwards, such as a restart.
Super's screenshots and recordings step `Time` by a fixed tick and settle at a fixed moment, where the step is 0, so the same seed and ticks give the same bytes.
The interactive loop uses real time, so it adapts at the same speed whatever the frame rate.

Metering runs only when `PostSettings.AutoExposure` asks and `RenderEffects.AutoExposure` isn't in `Off`.
Otherwise `Renderer.Render` adds the bit to the shaders' `frame.off`, the passes aren't recorded, and the tonemap multiplies by the fixed exposure alone.
Probe captures never reach the tonemap, so exposure isn't in the lighting hashes.

### Anti-aliasing

Anti-aliasing is temporal (TAA).
The camera shifts by less than a pixel each frame, and each pixel blends with where that surface was last frame, so many samples build up per pixel.
It also smooths the grain from soft shadows, ambient occlusion and rough reflections.
Colours are blended in a squeezed range so bright pixels don't dominate, and history is pulled back into the range of nearby colours so old images don't trail behind.
It runs before bloom and tonemapping, on HDR colour.

History is found from depth and the camera, unless the motion vector disagrees.
`taa.frag` takes the nearest depth of the 3x3 around the pixel, works out the camera's motion at that texel, and compares it with the motion target there.
When they differ by more than 0.01 px plus 1/512 of the camera's motion (the target's 16-bit precision), the surface moved on its own, and history is read where its motion vector points.
Otherwise the camera path runs alone, so still scenes don't depend on the motion vectors at all.

### TAA upscaling

Below a render scale of 1, `Upscaler.Taa` blends at the window's size, as Unreal's TAAU does (`ViewState.TaaUpscaling`).
`FrameTargets.Rebuild` then makes `PictureTargets.Display` the window's size, as FSR does, and makes `History` that size too, so the history keeps the detail the jittered frames add.
Screen-space reflections and the screen bounce read the history by its UV, so its size doesn't matter to them.
`taa.frag` runs once per window pixel.
It finds where that pixel's middle falls in the jittered scene, `inUv * scene + jitter * scene / 2`, and reads the scene texel there with `texelFetch`, along with its 3x3 neighbours for the colour range and its depth and motion.
That sample counts for more the closer the texel's middle is to the window pixel's, by the same Gaussian TAA uses at a scale of 1, measured in window pixels.
The share a new frame gets is scaled down by how much of a window pixel a scene texel covers (the Gaussian's integral over the texel, `sideShare`), so a pixel only fills in as the jitter brings texels near it.
When there's no history, or reprojection fails, the pixel takes a Catmull-Rom sample of the scene instead, so it never shows the nearest texel's blocks.
At a scale of 1 the texel is the pixel and the shader gives what it did before.

The jitter cycle is the longer of TAA's 16 and FSR's ceil(8 / scale²), so at 0.67 it runs 18 frames and every window pixel gets a texel near it.
Textures are sampled with a mip bias of log2(scene / window) - 0.75, so the scene's texels carry the window's detail (`Upscale.MipBias`).
FSR uses -1 instead of -0.75, as AMD recommends.

`Upscaler.Stretch` keeps TAA at the scene's size, and the finish pass stretches it to the window with a sharp resample, as every render scale below 1 did before.
With anti-aliasing off neither runs: the post passes read the HDR target and the finish pass stretches it.

### Depth of field

Depth of field (`Passes/DepthOfFieldPass.cs`) blurs what's out of focus, the way a camera lens does.
It runs after anti-aliasing and before bloom, on the image bloom and the tonemap read: resolved, or HDR without anti-aliasing.
It comes after the copy to history, so TAA and screen-space reflections keep a sharp history.
It blends in place over that image, so bloom, the exposure meter and the tonemap need no new inputs.

The CPU works out one number per frame with `ThinLens`: the circle of confusion of a point at the horizon, (f/N) * f / (S1 - f) on a 36 mm sensor, in pixels of the scene's width (`DepthOfFieldConstants.For`).
So render scale changes it with no code of its own.
The shaders scale it by |d - S1| / d for each pixel's view distance d, signed so near is negative, and clamp it at 16 pixels in radius (32 across).

The work is in three passes:

- `dof_coc.frag` halves the frame, keeping the circle of the nearest of each four pixels so a blurred thing in front keeps its edge.
- `dof_blur.frag` gathers two premultiplied layers from a 48-tap golden-angle disc. The far layer is gathered over this pixel's own circle, from taps whose circles reach it, so sharp things in front never smear into the background. In the near layer, taps spread their colour over their own circle's area, so it covers past its edges and its alpha says how much.
- `dof_combine.frag` blends them back at full size: the far layer by the pixel's own full-size circle, so edges stay crisp, and the near layer by blending premultiplied colour and coverage across five taps. The centre contributes half and the four neighbours 2 pixels away contribute one eighth each. This avoids abrupt changes between equally covered taps along backlit edges. Circles under a quarter of a pixel blend nothing.

A tilt-shift (`LensSettings.TiltShift`) uses the same three passes with a different circle.
`DepthOfFieldConstants.Tilted` sends the band's middle as a texture row, its half height, and how many pixels of radius each unit of height beyond the band adds, `Blur * height / (0.5 - halfWidth)`, so the top and bottom reach `Blur * height` when the band is in the middle.
`circleRadius` in `dof.glsl` takes that branch first: a pixel's radius grows with its distance from the band's edge, negative below the band, so the lower half is the near layer and spreads over what's above it, as a real foreground would.
Depth plays no part, so the blur doesn't change with how far things are.
While the tilt-shift is on it replaces the lens's focus and aperture, and the same `RenderEffects.DepthOfField` switch turns it off.

The pass runs only when the tilt-shift is on and valid, or when `PostSettings.Lens.Aperture` is above 0 and the lens is valid, and `RenderEffects.DepthOfField` isn't in `Off`.
A lens `view.Effects.Finish` would refuse simply gives no blur in Rendition alone.
`ThinLens.IsValid` answers what `Check` would, without throwing, so the frame asks it every time.
Probe captures only record the scene, never this pass, and `PostSettings` isn't in the lighting hashes, so focusing never captures a probe again.
`GpuTimer` reports it as "Depth of field".

Its three half-size RGBA16F layers take 6 bytes per scene pixel, about 12 MB at 1920 x 1080.
So they're made the first time a frame draws depth of field, not at start.
A resize or render scale change frees them, and the next frame that draws it makes them again at the new size.

### Motion blur

Motion blur (`Passes/MotionBlurPass.cs`) streaks what moves along the [motion vectors](rendition.md#motion-vectors), after McGuire et al., "A Reconstruction Filter for Plausible Motion Blur" (2012), as Unity's HDRP and Unreal do.
It runs right after depth of field, on the same picture, so the history stays sharp and bloom, the meter and the tonemap read the streaked picture.
It is on unless `LensSettings.MotionBlur.Off` or `RenderEffects.MotionBlur` says otherwise, because film and most games' cameras blur, and a sharp 30 or 60 frame picture of a fast thing strobes.

A point's streak is its motion times the shutter's share of a frame, the shutter angle over 360, held to 2 tiles (`MotionBlurConstants.For`).
A tile is as many 8-pixel blocks as fit in 4% of the scene's width, so the longest streak grows with the picture and render scale changes it with no code of its own.
The sky writes no motion, so it takes the camera's motion at the horizon, worked out from last frame's camera as TAA does.
`ObjectsOnly` takes away the camera's motion at each point's depth, so only what moves by itself is left.
A vertex that was behind last frame's camera wrote the off-picture mark and streaks nowhere.

The work is in four passes:

- `motion_blur_reduce.frag` keeps the longest streak of each 8x8 block of the scene.
- `motion_blur_tiles.frag` keeps the longest of those under each tile.
- `motion_blur_gather.frag` runs at the picture's size and takes 16 samples along the longest streak among the 3x3 tiles round the pixel, with a little noise in where they fall. Each sample is weighed by whether it is in front of or behind this pixel, and whether its own streak, or this pixel's, reaches across the gap. So a fast thing smears over the still background beside it, and a still thing in front stays sharp over a moving one behind.
- `motion_blur_apply.frag` copies the result back over the picture, which can't be drawn into while it's read.

The streaks are worked out at the scene's size and read by texture coordinate, so the gather works the same at the picture's size after an upscaler.
The block and tile layers are two RG16F targets an eighth and a tile's size of the scene, and the gathered layer is RGBA16F at the picture's size, about 16 MB at 1920 x 1080.
They're made the first time a frame draws motion blur, and a resize frees them.
`GpuTimer` reports it as "Motion blur".

A camera cut has no motion to streak, but the motion vectors would point back to where the last shot's camera was.
`ScreenTransition.Cut` tells the renderer the camera cut this frame: `Transitions` sets it the frame after a cut, a fade's change or the start of a dissolve, wipe or iris, and the `Director` sets it between shots and when a cutscene ends.
`FrameCameras` then forgets last frame's camera, so motion is camera-free, and the anti-aliasing and occlusion histories start over, which also stops their ghosting across the cut.
A blend never sets it, since the camera moves smoothly.
`PictureCameras` forget their camera the same way when they skip frames.

A cutscene's `Shot.MotionBlur` puts its settings into the view's `LensSettings.MotionBlur` for as long as the shot is on screen, in the `Director`, after a focus has set the rest of the lens.

### The finish

`FrameView.Picture.Post` holds the look of the image.
Bloom, exposure, white balance, contrast and saturation, then lift and gain after the curve, happen in the tonemap pass.
Sharpening, vignette and film grain happen in the finish pass.
Grain and dither also hide the steps an 8-bit screen would show in slow gradients.

### Transitions

Transitions happen in the finish pass too, so they work on the display picture and not on HDR light.
`FrameView.Picture.Transition` carries a style, an amount from 0 to 1, a colour, a wipe direction, an iris centre, a softness and a hold number.
The pass gets all but the hold as 80 bytes of push constants (`TransitionConstants`), which also carry the split screen.

- A fade mixes towards the colour.
- A dissolve, wipe or iris mixes from the `Held` target, a copy of the last picture, to the new one.
- A wipe measures along its direction with the screen's aspect, so it crosses corner to corner.
- An iris measures the distance from its centre against the furthest corner.

Wipes and irises soften the edge with a smoothstep.
Vignette and dither come after the mix, so they don't move.

The Super side (`Transitions`) raises the hold number each time a transition that needs the old picture starts.
When the renderer sees a new number, it copies the LDR target, which still holds the last frame, into `Held` before drawing the new one.
`Held` is cleared to black when there is no last frame yet, such as on the first frame or after a resize.
WebGPU clears a texture only as a render pass begins, so that clear is a pass that draws nothing.
A camera blend never reaches the renderer: Super moves the camera between the last camera shown and the one `Draw` sets.

### Split screen

`FrameView.Picture.Split` (`SplitSettings`) holds a second camera's view, projection and position, where the line stands as a fraction of the width, and the line's width and colour.
The second camera is a picture camera of the renderer's own, so the split adds no frame, surface or submit of its own:

- `PictureCameras.Plan` takes it after the explicit picture cameras, as a `PictureCameraState` that `SplitPicture` keeps.
  The state is as big as the scene the window's camera draws (`GBuffer.Extent`, which FSR may upscale to the window), has no output texture, and is made when a frame first shows a split, again when that size changes, and freed once a frame shows none.
  Its `ExposureClock` is seeded from the window's and its meter's adapted EV copied from the window's (`PostStage.SeedExposure`, `ExposureMeter.CopyExposureFrom`) when it is made, so it carries on from the window's exposure instead of snapping.
- It is drawn each frame with a `ViewState` of its own, so anti-aliasing, the occlusion's history and exposure follow the second camera and nothing is dropped.
- It draws the scene's draws, as the window does, not those only pictures see, and the frame's `CameraLayers`.
- Its finish is the window's, without the vignette, grain, sharpening and screen effects, which the window's finish pass puts over both halves, and with the window's paint.
- Its finish draws straight into the window's `Held` target, scaling it when FSR made `Held` bigger than the scene, and `HeldPicture.TakeSecond` marks it taken.
  The finish pass reads the left half from `Ldr` as it is, since the frame's own `Projection` is shifted left by the caller to put its middle in the left part, and the right half from `Held`, shifted so the middle of its picture is the middle of its half, then paints the line over the seam.
  Both go through the same `sharpened` lookup at the same size.
  The sharpening, the vignette and the screen effects follow, so they treat the two halves as one picture.
- A dissolve, wipe or iris is skipped for the frame, since `Held` is the second camera's picture.
  `HeldPicture` doesn't copy `Ldr` into `Held` while a split shows, and a hold starts over after it.

The limits are those of any picture camera (`PictureUniforms.Never`, the sun's cascades round the window's camera, the light probes round the window's camera).
`SplitSettings.Shows` is false for an edge of 1 or more, which draws the frame as before and frees the second camera's targets.
The Super side (`SplitScreen`) works out the line's position from its progress and share each frame, and `FramePicture` builds the second camera's matrices for the whole picture's aspect ratio.
`View.Shown` is the game's camera with `Camera.Shift` moved left by `1 - Share * Progress` of a half screen (`SplitSums.Left`), and the frame's matrices, the world-anchored interface and `MouseInput.Ray` all read it, so they agree with the left picture.

### Looks

A look never reaches Rendition as such.
`ViewLook.Style` holds the `ArtLook` for one frame and is cleared with the rest of the view.
`ArtStyle` is a singleton `IDrawHook` that `HostServices` registers, and its `AfterDraw` sets the style after the game's own `Draw`.
So the game can still read it, but a look set by hand in `Draw` is overwritten while `ArtStyle` is in use.

A blend keeps three looks: the one it started from, the one it goes to and the one last shown.
`Use` makes the last one shown the new start, so a blend begun partway through another carries on from the picture on screen with no jump.
The blend's share is `view.SecondsSince(start) / seconds`, eased with a smoothstep.
`SecondsSince` counts real ticks plus the frame's blend between them, so slow motion doesn't stretch it and it moves smoothly between ticks.
`ArtLook.Lerp` mixes each number and switches the name and the colour table at the halfway mark.
Paint and retro pixels mix through `LookMix`, because their zeros mean none.
Paint mixed with none keeps the brush and grows only its amount, and retro pixels grow from 1 and thin from 256 shades, taking the dither of the side that has one.

`FrameMaker.Create` lays the look over what the game set for the frame with `LookLayer`.
Every number is added to the game's and held to its range, so `Looks.Natural`, whose numbers are all zero, is exactly the game's picture.
The finish adds to `PostSettings` field by field and keeps the game's tonemapper and lens.
Paint goes from the game's to the look's by the look's amount, through `LookMix.Paint`, so it eases from whatever the game painted and is the look's alone at an amount of 1.
A sun's colour is tinted towards warm or cold, divided by the tint's luminance so it keeps its brightness, then scaled by `2^Sun`.
The sky's brightness and the flare's intensity are scaled in stops, and the fog's density and the clouds' cover are added.
A sky with no clouds gets fair-weather clouds, whose cirrus grows with the cover up to fair weather's, so they ease in from a clear sky; a view without a sky gets nothing.
Since these only change `FrameView`, the graphics switches still win: a look can't turn on fog, clouds, paint or a flare the player has switched off.
Nothing here allocates; it copies structs.

A changed sun colour changes the bake's key.
So `AnimatedLights` lights the sun live while a blend moves it, and goes back to the bake once it has held still for a second.
A held look with a different sun keeps the sun live, and the bake's bounce keeps the game's colour.

### Retro pixels

Retro pixels cost a few instructions in `finish.frag` and no pass of their own.
`RetroSettings.Pack` puts them in `screenRetro` in the frame's screen block:

- x is a pixel's height as a share of the picture's, from a size given for a picture 1080 tall and capped at `MaxPixelSize` (32).
- y is the number of steps between black and white (levels minus one).
- z is the dither.

It packs zero, which the shader reads as none, when `RenderEffects.Retro` is off.

The shader snaps the UV to the centre of a square block before it samples, so the sharpening, the transition's fade and the vignette all see the block's colour.
A dissolve's held picture is read unsnapped.
After grain is added in display (square root) space, each channel snaps to `floor(display * steps + threshold) / steps`.
The threshold is 0.5 without dither, and a 4 x 4 Bayer value per block with it, so the blocks, not the screen's pixels, carry the pattern.
Doing it after grain lets the grain choose between neighbouring steps, which softens banding in VHS.
A debug view skips both.
The interface is drawn after the finish pass, so it stays sharp.

## Upscaling

Below a render scale of 1 the default, `Upscaler.Taa`, upscales too; see [TAA upscaling](#taa-upscaling).
`Upscaler.Fsr` hands the job to AMD FSR 3.1 instead.

FSR takes over both anti-aliasing and upscaling (`Passes/FsrPass.cs`, `Vulkan/Fsr.cs`).
FSR draws the scene at a lower resolution and rebuilds a sharp picture at the window's size.

FSR comes as AMD's prebuilt FidelityFX SDK 1.1.4 library, `amd_fidelityfx_vk.dll`, kept in `third_party/fidelityfx` with its licence and copied next to every game.
`Fsr` reaches it through P/Invoke on the four calls of the FidelityFX API (`ffxCreateContext`, `ffxDestroyContext`, `ffxDispatch`, `ffxQuery`), with its chained descriptor structs written out by hand.
The library is looked for once.
When it can't be loaded, `Upscale.Choose` falls back to TAA and says so once on the error stream, and when the context can't be made, `FrameTargets.Rebuild` does the same.
The library reports the provider it picked, and `Renderer.Stats.UpscalerVersion` returns it, such as "3.1.4".

### Targets

FSR draws only while anti-aliasing is on and the render scale is 1 or less.
It then owns both TAA's job and the finish pass's stretch.
The G-buffer, HDR and depth stay at the scene size.
`PictureTargets.Display` (the G-buffer's `Picture`), the window's size, sizes `Resolved`, the LDR target and `Held`.
So depth of field, bloom, the exposure meter, the tonemap and the finish pass all run at the window's size, and the finish pass reads one window pixel per pixel.
`Resolved` is always made with storage use, since FSR writes it from compute.
Starting or stopping FSR, a resize or a render scale change rebuilds the targets, which makes a new FSR context for the new sizes.
The first frame after has `Reset` set, as does any frame after the history was lost.

### Jitter

Each frame the camera is shifted by `Upscale.Jitter`, the Halton (2, 3) point FSR's own query would give, in scene pixels with y down.
It comes from a cycle of ceil(8 / scale²) frames (`Upscale.JitterPhaseCount`): 8 at a render scale of 1 and 18 at 0.67.
TAA uses the longer of this and its own 16.
FSR gets the same shift, with the same sign: a shift of +x moves the picture right and +y moves it down, as FSR's samples do.
Flipping the sign blurs the picture.

### Inputs

Two fragment passes get FSR's inputs ready.
`fsr_motion.frag` copies the motion target and fills in the sky, which no draw writes, with the camera's own motion, worked out as `taa.frag` does, since FSR would smear a turning sky it was told stood still.
The motion is already in scene pixels from now back to then, which is what FSR reads, so the motion scale is (1, 1).
`fsr_exposure.frag` writes the tonemap's exposure into a 1 x 1 R32F image.
The meter runs after FSR, so this is last frame's adapted exposure, which moves too slowly for the difference to show.

FSR is told the picture is HDR and the depth reversed and infinite.
Its depth maths takes the smaller and the larger of `CameraNear` and `CameraFar` and picks the transform from those flags, so their order doesn't change the picture, and only the smaller, the camera's near plane, is used.
`CameraNear` is the largest float and `CameraFar` the camera's near plane only because FSR's debug checker, with inverted, infinite depth, warns unless `CameraNear` is the largest float and no smaller than `CameraFar`.
The near plane comes from the projection's M43.
An orthographic view has no near plane or field of view, so it gets stand-ins of 0.1 and 60 degrees.

The HDR image is copied to the reflection history every FSR frame, since FSR keeps its own history at the window's size and screen-space reflections read the lit scene.

### Device features

FSR's Vulkan backend chooses its shaders from what the GPU supports, not from what the device turned on.
So `VulkanDevice.Create` turns on, where the GPU has them, 16-bit floats and ints in shaders and storage, non-uniform indexing of storage buffers, and subgroup size control with full subgroups.
FSR's backend also looks up `vkGetBufferMemoryRequirements2KHR` by its KHR name whenever the GPU offers dedicated allocations, and calls it without checking.
So the device turns on `VK_KHR_get_memory_requirements2` where it exists; without it, making the context crashes.

`VulkanDevice.Create` also turns on ray queries when `RayTracingSupport.Missing` finds nothing missing.
That means the three extensions in `RayTracingSupport.Extensions`, and the `bufferDeviceAddress`, `accelerationStructure` and `rayQuery` features, checked on the same `GetPhysicalDeviceFeatures2` chain as the others.
The last two feature structs belong to their extensions, so `RayTracingSupport.CanAskForFeatures` puts them on the chain only where the GPU lists both `VK_KHR_acceleration_structure` and `VK_KHR_ray_query`; elsewhere they read as false.
`DeviceAbilities.CanTrace` says whether they are on, and `DeviceAbilities.NoTraceReason` says what was missing, such as `no VK_KHR_ray_query`, or `turned off with --no-trace` for `RendererOptions.DisableRayTracing`.
When anything is missing, the device is made without any of it, so a GPU without ray queries loses nothing.

### The luma history warning

AMD's prebuilt shaders declare FSR's luma history storage image as Rgba8, though FSR makes that image RGBA16F.
The validation layer reports it on every FSR dispatch, and it's a real bug in AMD's shader, not a harmless message.
Vulkan says a storage image's declared format must match the view's, and when it doesn't, what the shader reads and writes there is undefined.
The luma history is FSR's own record of how bright each pixel was over the last frames, which it uses to tell a steady thin detail from flicker.
So on a driver that takes the declared format at its word, FSR could misjudge those pixels and shimmer or smear them.

`VulkanValidation.IsFsrLumaHistoryFormat` matches that one message, by the variable and both formats, and prints a note once instead of counting it.
Any other message, from FSR or anything else, still counts, so a screenshot run can still demand 0 messages.

The bug is inside `amd_fidelityfx_vk.dll`, in an image FSR makes and only FSR touches, so it can't be fixed short of rebuilding AMD's shaders.
The pictures checked so far show nothing wrong, and TAA, the default, never runs it.
If FSR shimmers or smears on some GPU and TAA doesn't, suspect this first.
A newer FidelityFX release that fixes the declaration should replace the DLL and the matcher.

### Not supported

- DLSS. It runs only on NVIDIA's RTX cards and would need NVIDIA's own library beside AMD's, while FSR runs on every GPU.
