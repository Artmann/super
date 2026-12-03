# Post-processing design

Rendition's post-processing and upscaling.

## Post-processing

Ambient occlusion is ground-truth ambient occlusion (GTAO, Jimenez et al., "Practical
Real-Time Strategies for Accurate Indirect Occlusion", 2016). Each pixel cuts the
hemisphere above it into two slices, turned by interleaved gradient noise that changes
every frame so anti-aliasing averages the grain. Along each slice it walks 8 steps each
way across the depth buffer, within `view.Indirect.AmbientOcclusion`'s radius, to find the highest
horizon on either side; surfaces fade out of the search over the last 40% of the
radius. The visible arc between the horizons is integrated against the cosine of the
projected normal, which gives the share of the soft light that reaches the point. The same
arcs give the bent normal, the average direction the point still sees the sky in. The
pass writes both to an RGBA8 target: the bent normal in view space, octahedral, in x and
y, and the visibility in z. Two slices a pixel leave grain, which is taken away in two
steps: an average over time, and then a narrow blur.

At `OcclusionResolution.Full` with the average over time running, each pixel walks one
slice a frame instead of two, pushed to the shader as `slices` with the scale (`AoSlices`
in `OcclusionStage.cs`). The noise turns the slice every frame, so the average of 8 frames still
sees 8 directions, as it saw 16, and the Crypt shot with one slice is hard to tell from the
one with two (45 dB PSNR, no edge stands out in the difference). That made the occlusion
pass about 28% cheaper in the Crypt at 1600 by 900. At `Half` each pixel already stands for
four, and with the history off nothing gathers the turning slices, so both keep two.

![The Crypt at Full occlusion: left, two slices a frame; right, one](../media/crypt-ao-one-slice.webp)

`ao_temporal.frag` (`_aoSteadyPass`) averages the occlusion and the bounce over the last
frames. It writes `OcclusionTargets.AoSteady` (the G-buffer's `Occlusion`) and
`BounceSteady`, both RGBA16F at its `Extent`, which are copied to `AoHistory` and
`BounceHistory` for the next frame to read. The occlusion's alpha counts the frames in
the average as a share of `MAX_FRAMES`, 8, and the bounce's alpha holds the depth of the
pixel it was traced for. Each pixel finds where its surface was last frame as `taa.frag`
does: by the camera's reprojection, or by the motion vector where that differs from the
camera's own motion, and with the anti-aliasing shift taken out so a still camera reads
its own texel exactly. It reads the four history texels round that spot and keeps each
only if the depth stored with it puts it within a tolerance of the surface, measured along
the view by `gapBehind` in `screen_trace.glsl`, which works for both projections. The
tolerance is 5% of the occlusion's radius plus twice what the surface's distance changes
by from one occlusion pixel to the next. That slope is the smaller of the changes to
either side, so a pixel on an object's edge measures the object and not the drop behind
it, and it is capped at 2% of the distance, so something a pixel thin doesn't accept the
wall behind it. A pixel with no texel left starts over with a count of 1. Otherwise the
new frame goes in with a share of one over the count, which grows to 8 and stays there.
The remembered visibility is first clamped to what the nine pixels round it traced this
frame, give or take 0.1, so the floor a figure walked off lets go of its shade. The
history is never thrown out for disagreeing with the frame, since two rays say too little:
a first version did that, and it started over on plain grain. The bent normal is averaged
as a direction and the bounce as it is, with no clamp.

A pixel that isn't a number would stay in this history and leak into its neighbours every
frame, and bloom would ring it in white. So the pass takes a traced occlusion or bounce that
isn't finite as open and unlit, and skips a history texel that isn't finite as if it were
another surface. `ao.frag` counts a texel of last frame's picture that isn't a number as no
light to bounce, and `bloom_down.frag` counts one as black. `surfaceFrame` in `surface.glsl`
falls back to any direction across the surface when the tangent, once the normal is taken out
of it, has no length, so a heightfield's fixed +X on a sheer face lights as a number too.

The pass runs for a frame only, with the frame's `MotionHistory`. A probe's faces are
drawn once each, so theirs go straight to the blur. `OcclusionTargets.HistoryReady` is
false on new targets, after a frame with the occlusion or `RenderEffects.OcclusionHistory`
(bit 41, read on the CPU alone) off, and after a resize or a change of render scale or
`OcclusionResolution`, which all rebuild the targets, and the pass is then pushed
`historyValid` as 0. Last frame's view-projection and the motion vectors are kept up
while either this history or the picture's is ready, so the average works with
anti-aliasing off. The motion vectors are drawn with the G-buffer, before the occlusion.

`ao_blur.frag` then blurs along the surface. A tap counts by how near it lies to the plane
through the pixel, along the pixel's G-buffer normal (`PLANE_TOLERANCE`, 5% of the
radius, plus `PLANE_SLOPE` for each metre between the two, which forgives a normal map's
tilt and a curve), and by how alike the two normals are (`NORMAL_POWER`). The depth
comparison it replaced couldn't tell a stair's tread from its riser once the stair was
small on screen, which is what smeared the shade across small models. It decodes each
tap's bent normal and sums the directions, since averaging the octahedral form itself gives
a wrong direction where it folds, and averages the visibility as it is. The blur runs
twice, across into `OcclusionTargets.AoAcross` and then down into `AoBlurred`, with the step pushed
as a constant, and carries the frame count through in alpha. It reaches 3 pixels each way
while the count is below a quarter of `MAX_FRAMES`, as it does with the history off, 2
below three quarters and 1 after that. A pixel with nothing drawn in it is written as fully
visible without reading any taps.

In the Crypt at 1600 by 900 on an RTX 4060 Ti, the average and the blur together take
0.19 ms at `OcclusionResolution.Half` where the blur alone took 0.11, and about 1.2 ms at
`Full` where it took 0.32. The four extra targets are RGBA16F at `AoExtent`.

The history is checked by depth alone. After a cut to another scene, surfaces that happen
to lie where the old ones did keep the old occlusion for up to 8 frames, held near the new
by the clamp. The bent normal is stored in view space with no previous view to turn it by,
so it trails by a few frames while the camera turns fast. The bounce has no clamp, so a
light that goes out leaves its bounce for about 8 frames.

At `OcclusionResolution.Half`, the default, the three occlusion targets are
`OcclusionTargets.Extent`, half the scene's size each way, rounded up, and the pass works the
way the [traced reflections](lighting.md#reflections) do at half resolution: each texel works out
the occlusion of one pixel of a 2 × 2 block, the one `tracedPixel` in `screen_trace.glsl`
picks from the frame number, with that pixel's own depth and normal. The pass is pushed
the scale, 1 or 2, and so are the average and the blur, which take the frame's set to
know the frame number and read the depth and normal of the pixels their texels were
worked out for. At half resolution the blur always reads 3 texels across, since each is
two pixels wide and the lighting spreads them once more: 7 there took a fifth of the
darkness out of a corner. Its two neighbours fall to half weight as the history fills.
`screenOcclusionAt` in `lighting.frag` reads its own texel at `Full`, which it
tells by comparing the target's size with the depth buffer's. At `Half` it blends the
four texels round the pixel by how near each one's worked-out pixel is and how close its
depth is (`OCCLUSION_DEPTH_FALLOFF`), summing the bent normals as directions as the blur
does, so occlusion doesn't spill across the edge of something in front. A texel averaged
over four frames or more has been worked out for every pixel of its block, so it belongs
to the block's middle and not to this frame's pixel: `screenOcclusionAt` reads the frame
count from the texture's alpha and slides where it takes the texels to sit from the one
to the other. Without that the shade of a crease moved by a pixel every frame. A block
that lies across the edge of something in front is traced for one surface in one frame
and the other in the next, and the depth check starts its history over each time, so it
keeps one frame's grain. In the Courtyard
at 1080p the occlusion pass went from 1.79 to about 0.5 ms, and at 4K in the Forest from
5.4 to 1.6 ms. A change of `Renderer.Settings.OcclusionResolution` rebuilds the targets as a
change of render scale does.

The overhead
occlusion, which reads the sun's first cascade to see what stands over a point, takes 8
taps over its disc. It took 16 until each was measured at about 0.07 ms in the Courtyard,
since taps scattered over a 4096 map rarely share a cache line; halving them changed the
picture by less than one part in a thousand.
`strength` mixes the visibility towards 1.

Lighting reads the environment's irradiance along the bent normal, mixed towards the
surface's own normal as far as the point is visible, so open surfaces keep their normal
map detail, which the blurred bent normal has lost. Environment, probe and the
untraced share of reflections are multiplied by Lagarde's specular occlusion,
`saturate(pow(NoV + ao, exp2(-16 * roughness - 1)) - 1 + ao)`, which dims the reflection
most on rough surfaces and at grazing angles. A traced reflection already
sees what's in the way and isn't occluded again. Visibility also stands in for the
direct lights that have no shadow map of their own. It only knows what the camera
sees, so it can't tell that a car's underside hangs over the floor. To cover that, the
same pass searches a wide area of the shadow map for anything above an upward-facing
point. The result is a soft shadow under and around objects, and it costs no extra
render pass. It works only inside the area the shadow map covers.

Occlusion on its own darkens a crease as if its walls were black. Real walls pass
some light on, so the lighting pass adds that bounced light back with Jimenez et al.'s
multi-bounce fit from their GTAO paper (2016). It uses the surface's base colour, so a
white crease darkens less and a red one takes on a red tint, while a dark crease keeps
the plain result. It applies to environment light only; the direct lights that use
occlusion in place of a shadow map keep the plain value.

The fit only guesses at the walls' light from the point's own colour. The screen bounce
reads it. It is screen-space indirect lighting with visibility bitmasks (Therrien et al.,
"Screen Space Indirect Lighting with Visibility Bitmask", 2023), found by `gatherBounce`
in `ao.frag` from the same slices as the occlusion. Each slice's half circle above the
point is cut into 32 sectors of a `uint`, spaced by `sin(angle) * 0.5 + 0.5` so each holds
the same share of the cosine. A surface the walk finds covers the sectors from its front
to a back guessed 0.4 m behind it (`BOUNCE_THICKNESS`), since the depth buffer holds only
fronts. The sectors it covers that nothing nearer covered already are the ones it lights
the point through: its light is the history texel it reprojects to with
`previousViewProjection`, clamped to 16 so one glint can't flash, times the share of
sectors, times how much it faces the point. The walk goes near to far, so a near surface
hides the one behind it, which the horizon search can't tell. Slices are weighted by
their projected length as the occlusion's are.

The occlusion's 8 steps cover its own radius; when the bounce's radius looks wider on
screen, 4 more steps go on from one to the other, and they only gather light. Surfaces
fade out over the last 40% of the bounce's radius. The pass writes the light, already
times the strength, to a second target, `OcclusionTargets.Bounce`, B10G11R11 at its `Extent`. The
average and the blur take it through the same steps with the occlusion's weights, into
`BounceSteady`, `BounceAcross` and `BounceBlurred`, and `screenOcclusionAt` blends it with the
occlusion's weights. Lighting adds `bounce * baseColor * (1 - metallic)` to the soft
light, scaled down by the bake weight, since a lightmap holds its own bounce, and not on
toon or water pixels.

`frame.occlusion` packs the occlusion's radius and strength in x and y and the bounce's
strength and radius in z and w. `Occlusion.Pack` sets z to 0 when `ScreenBounce` or
`AmbientOcclusion` is off, when there is no last frame to read and when a probe is being
photographed, and both shaders skip the bounce on 0. The frame flags had no bit left, so
the switch travels this way. History is the lit picture: the anti-aliased frame when
anti-aliasing is on, otherwise a copy of the HDR target, which is kept while reflections
or the bounce want it. The bounce reads the frame before glass and particles were
blended, except where anti-aliasing has blended them in, and it reads specular light as
if it were diffuse, which can carry a bright reflection onto a neighbour.

Its limits are those of the screen. A surface off screen or behind another gives
nothing, so the bounce changes at the screen's edges and behind a thin pole that moves
across. The thickness is a guess: a thin pole is taken as 0.4 m deep and hides more
than it should. Light travels one hop a frame, so two facing walls build up the bounce
between them over a few frames rather than at once, and nothing stops it growing
past what one bounce would give, apart from the walls' colour, which is below 1.
At 1920 by 1080 on an RTX 4060 Ti, with `OcclusionResolution.Half`, the bounce took the
occlusion pass in the Courtyard from 0.60 to 1.05 ms and the lighting from 2.38 to
2.54 ms, and the occlusion pass in the Shapes example from 0.72 to 1.22 ms. The blur
stayed at 0.04 ms. The extra reads of the history and the sample normals, and the four
steps past the occlusion's radius, are most of it.

Bloom has no brightness threshold. Every pixel gives away a small share of its
light, so only really bright things show a visible glow. That's physically closer
to how a lens scatters light, and nothing pops as a surface crosses a threshold.
`PostSettings.Bloom` adds to the share, which starts at 5%.

Tonemapping uses AgX by default and Stephen Hill's fit of the ACES film transform when
`PostSettings.Tonemapper` asks for `Aces`, and Khronos PBR Neutral for `Neutral`.
`PostGrade.Curve` fills `frame.curve` (after `colorMatrix`): x is 0 for AgX, 1 for ACES and 2
for Neutral, y and z are the AgX look's power and saturation, and w is how much of the artist's
table shows. The bake picks the curve with a branch that is the same for every cell, so there
is no second pipeline and no `RenderEffects` bit. AgX is Benjamin Wrensch's minimal form of
Blender 4's: an inset matrix pulls each colour a little towards white, log2 encodes it
between 2^-12.47 and 2^4.03 (about 10 stops below middle grey and 6.5 above), and a
sixth-order polynomial fits the contrast curve. The look then works on those display
values: luma is taken first, each channel is raised to the power, and the result is pushed
away from that luma by the saturation. `AgxLook.Punchy`, the default, is Wrensch's 1.35 and
1.4; `AgxLook.Base` is 1 and 1, which leaves the curve alone. Last, the outset matrix and a
2.2 power turn the result back into linear colour for the sRGB target. Middle grey 0.18
comes out at about 0.21 through ACES and the base look, so swapping those needs no exposure
change; Punchy's power takes it to about 0.12, near 0.8 of a stop darker. The ACES fit works
in ACES's own colour space, so very bright colours fade towards white instead of shifting
hue, and `ACES_EXPOSURE` in `tonemap.glsl` keeps the scene as bright as the lighting was
balanced for. PBR Neutral is written from the Khronos specification and keeps its Apache 2.0
notice: under a peak of 0.76 colours pass through with only a small offset in the darks, and
above it the peak rolls off towards 1 while the colour eases towards white.

White balance is a 3x3 matrix built on the CPU each frame by `PostGrade.WhiteBalance`. It is
multiplied with the channel mixer and the hue shift into one matrix, `frame.colorMatrix` (a
mat4, after `fog`), by `PostGrade.ColorMatrix`, in that order. The mixer is the identity plus
`ColorGrade`'s `RedFrom`, `GreenFrom` and `BlueFrom` as its columns, for System.Numerics' row vector on the
left; the hue shift is Rodrigues' rotation about the
grey axis, so grey stays grey and +120 degrees takes red to green. `Temperature` picks a black-body white from
4000 K at -1 through 6500 K at 0 to 12000 K at 1, evenly in mireds, from Krystek's fit of
the Planckian locus in CIE 1960 uv. `Tint` moves it up to 0.02 off the locus, square to it,
positive towards green. The matrix adapts that white to the 6500 K one by Bradford cone
scaling, wrapped in the Rec.709 to XYZ matrices, so it acts on linear Rec.709. A camera
balanced for bluer light than the scene's turns the picture warmer, so positive
`Temperature` warms and positive `Tint` pulls towards magenta. 0 and 0 give the identity.
Neutral is the 6500 K black body, which sits a little off D65, so it is not the sRGB white.
It is applied after exposure and before contrast, saturation and the curve. `view.Effects.Finish`
refuses values outside -1 to 1; `WhiteBalance` itself clamps them and counts NaN as 0, so
Rendition used alone never uploads a broken matrix. Probe captures never reach the tonemap,
so neither setting is in the lighting hashes.

### The grade's table

Everything between exposure and the finish is the same for every pixel, so `grade_lut.comp`
bakes it into a 64³ RGBA16F storage image, and `tonemap.frag` does one filtered read of it per
pixel after it has applied the exposure and the bloom. The bake runs, in order, the colour
matrix, contrast round middle grey, saturation, the curve, the gain and the lift, the tones and
split toning, and the artist's table. Linear light is too wide for 64 cells, so each axis is
log2 of the light plus 2^-10, from 2^-10, which is black, to 2^8 times white, past which the light
is held; `grade_lut.glsl` holds the shaper both shaders use. AgX's own encoding spans about
16.5 stops, so 18 stops in 63 steps leaves the curve's slope well sampled: the Hamlet, Courtyard,
Forest and Gallery shots moved by at most 6 steps of 255 against the old per-pixel tonemap.

`GradeLut.Take` packs what the bake reads into a `BakeKey`, from `PostGrade.Without`'s settings,
with the artist table's image view and the pipeline's handle so a shader reload bakes again. It
leaves out exposure, the vignette, grain, sharpening and bloom, which are worked out a pixel at a
time. `Record` compares the key's bytes with the last bake's and returns when they match, so a
frame with an unchanged grade records nothing; `Bakes` counts the bakes for the GPU tests.
There is one table, not one per frame in flight. The bake waits on the GPU for nothing: it runs
through the GPU layer, whose compute pass begins after everything recorded before it on the
queue, the last frame's tonemap among them, and whose barrier after the dispatch puts it before
this frame's. The key holds how many times `VulkanParts.ReloadShaders` built a pipeline again, plus one so
a key of 0 matches no wanted bake, so a live reload bakes the table again. Off Vulkan there is no live
reload, and the count stays 0.

The tones and split toning work on display colour put through a 2.2 power, where the eye
splits the picture into shadows, mid-tones and highlights: the shadows fade out between luma
0.05 and 0.45 and the highlights fade in between 0.55 and 0.95, and the mid-tones are what is
left. The tones scale each channel, so black stays black. Split toning adds its colour with its
own luma taken out, so it moves the hue and not the brightness, and `SplitBalance` moves the
turn from 0.5 to between 0.1 and 0.9. `frame.look.y` is 1 only when one of the five is set, so
an ungraded picture skips them.

An artist's table is a `CellVolume`, a 3D RGBA16F image of its own cells, which the bake reads
with a linear sampler over sRGB-encoded colour, as grading tools make them. Only 0 to 1 goes
through it: the part of the colour past either end is added back after, so a neutral table gives
back what came in, which the GPU test checks within a step. Without a table, or at a blend of 0,
`Without` drops it and the bake reads a 2-cell neutral one, so the descriptor is never empty.
Each bake points its frame slot's set at the table it reads, which is free to change since that
slot's last frame is done. `ColorLuts` keeps the tables and the neutral one. `Destroy` hands a
table's volume to the retired slot of the last frame submitted, as other resources go, and puts
its index on a free list the next `Create` takes from; the grade forgets its last bake then, so a
new table whose view reuses the old handle still bakes. `RendererLuts.Create` waits for the upload,
so a Super game makes them while content loads. Super cooks `.cube` files and `.lut.png` strips
with `LutCooker` into `ColorLutData`'s own little format, `RLUT` and a version before the halves.

### Screen effects

`ScreenEffects` lives in `PostSettings.Screen` rather than in a pass or a setting of its own, and
Super adds a component of the same type on top. Kept in the finish, the effects blend with every
other part of a look through `PostSettings.Lerp`, a level can carry a paper texture as part of its
look, and Rendition used alone needs nothing new. A game's hit flash and hurt edge change every
frame and come from game code that doesn't own the level's look, so the component (or
`view.Effects.Screen`) is laid over the finish's own with `ScreenEffects.Over`: each effect that
isn't zero there wins, the rest keep the finish's. `Newest` tracks the component, so the entity
added or changed last wins, as with the other single-entity settings. A pass of its own would
have needed a target and a copy; these all fit into the two passes the picture already takes.

None of it reaches `GradeLut.Take`'s `BakeKey`, so changing the effects never bakes the table
again, which the GPU test counts with `GradeLut.Bakes`. `FrameUniformWriter` packs them with
`PostGrade.Screen` into `FrameScreenBlock`, seven vec4s at the end of the frame block (`screenLens`,
`screenFlash`, `screenFade`, `edgeTint`, `secondEdgeTint`, `screenCanvas` and the retro pixels' `screenRetro` in `common.glsl`),
with every amount clamped to 0 to 1 and a white flash for a zero colour. Field names across the
`Frame*` blocks are unique, since the std140 offset test finds them by name.

The fringes and the speed blur are in `tonemap.frag`, on the scene's light before exposure and the
grade's table, so a lamp's streak keeps its brightness. `scene()` takes 16 taps from the pixel
towards the blur's centre, a quarter of the way at 1, starting at frame noise so the steps come
out as fine grain that anti-aliasing doesn't see (it runs before) but the finish's dither hides.
Each tap goes through `fringed()`, which reads red and blue displaced by the distance from the
middle cubed and green in place, so both together cost up to 48 reads a pixel. To read between
pixels the HDR and bloom targets are now bound with the linear sampler; at a pixel's centre that
reads the same as the nearest one did. `glowing()` reads them with `textureLod` at level 0, since
the noisy tap positions would make implicit derivatives pick a blurred level. At 0 both skip
their loops, and the Crypt at 1080p measured the tonemap and the finish at 0.06 and 0.05 ms with
and without the change. With the blur on, Cannonball's flight at 1080p measured the tonemap at
1.1 to 2.2 ms against 0.04 to 0.3 ms with `Picture.SpeedBlur` off, but that was with another
program busy on the GPU, and 4 taps measured no less than 16, so the cost while it shows still
needs measuring on an idle GPU.

The soft blur behind a pause menu, `ScreenEffects.Blur`, borrows bloom's work rather than
blurring again. Bloom's chain already ends in a wide blur of the scene's light, so `softened()`
in `tonemap.frag` reads that texture at the pixel, counted twice, and at eight points on a ring
`SOFTEN_REACH` (3) of its texels away, and `glowing()` mixes the sharp scene towards it by the
amount. The amount rides in `screenRetro.w`, which the retro pixels leave free:
`PostGrade.Screen` clamps it there, and `FrameUniformWriter` keeps it when it writes the retro
settings over the same vec4. Since the blur needs bloom's texture, `PostStage` records bloom
while the blur is above 0 even when `RenderEffects.Bloom` is off; the tonemap still adds no
glow then, because the bloom mix reads its own switch. `PostGrade.Without` clears the blur with
the other screen effects under `RenderEffects.ScreenEffects`.

The interface asks for the blur without touching the world. A `Backdrop` wraps its cover in a
`BlurModifier`, which writes the largest amount laid out this frame into `UiWorld.Blur`, reset
at the start of each `UiTree.Layout`. `UiWorld.Present` then sets it on the view's look for the frame
when it's above the finish's own `Screen.Blur`, so taking the backdrop off the interface takes
the blur away on the next frame, and a game's own blur is never lowered.

The rest is `screenEffects()` in `finish.frag`, after the vignette and before the dither and grain,
on linear colour: the paper, the loss of colour (Rec. 709 luma), the two edge tints, the flash as
a screen blend (`1 - (1 - c)(1 - flash)`, so it never passes white) and the fade as a mix. The
edge mask is a rounded square, `smoothstep(0.35, 1.1, r) * 1.5` of the fourth-power distance,
clamped after the strength, so strength 1 covers the edges and a half strength still reaches
three quarters at the corners. The paper comes from the bindless table: the finish pass binds
`ResourceTable.GroupFor` as group 2 and reads `textures[slot]` at `gl_FragCoord / tile`, so it stays
put on screen. `screenCanvas.w` is the slot or -1, and `FrameUniformWriter` sends -1 when the
texture is gone, so a destroyed paper never reads a freed slot. Super names the paper by its
content index (`TextureRef` turns into a `TextureHandle`), and `FrameMaker.WithRendererItems`
swaps in the renderer's handle, as it does for the colour table.

### Lens flare

The lens flare (`Passes/LensFlarePass.cs`) is split in three. `LensFlareFrame` works on the CPU
before the frame is recorded, with nothing allocated. It finds the lights that flare: the sun, when
`SkyModel.SunIndex` gives one that isn't the moon and it lies in front of the camera, then the
view's named lights while they fit, up to `LensFlareSettings.MaxSources` (4). Each becomes a
`FlareSource`: its uv from the top left, the depth something must lie beyond to leave it seen (0
for the sun, which only the sky leaves seen), how far round it to look, and its colour. The colour
is dimmed by the height fog from `Fog.Pack`, taking the sun as 10 km away, and faded to nothing
over the last 8% of the screen towards each edge. Then it writes one `FlareQuad` per element per
light, at most 64, each placed on the line from the light through the middle and coloured by its
light and the settings' intensity.

`LensFlareVisibility` works out how much of each light is seen, on the GPU, so nothing is read
back. `lens_flare_visibility.comp` runs one group per light, each of its 64 threads reading the
depth at one point of a Vogel disc round the light, at least 3 pixels across and at most 0.05
screen heights in radius. Points off screen count as covered. The share seen goes into a ring of
four frames in a small storage buffer, along with the value the flare is drawn with: the most of
the four under TAA, or this frame's alone without it. The ring starts afresh when there is no
history, after a frame with no flare, when the number of lights changes and when a light's uv
moves more than 0.1 in a frame, as on a cut. The set (the buffer, which compute and vertex shaders
read, the depth and the clouds' picture) is a bind group the layer makes, as is the exposure meter's.
The set's binding 2 is the clouds' half-size picture (see [Clouds](lighting.md#clouds)). For a light as far off
as the sun, `skyTransmittance` counts each point of the disc that sees the sky as the picture's
alpha there, so the clouds dim the flare as they cover the light and a thick one hides it; without
clouds the stand-in texel lets everything through.

`LensFlareDraw` copies the quads into the ring slot's buffer and draws them as instanced quads into
a half-size target in the HDR format, adding onto black. `lens_flare.vert` reads the light's
visibility from the buffer and folds a quad with none to a point. A frame that skips the flare
clears the target once, and later skipped frames leave it alone. The tonemap reads the target at
set 1, binding 2, and adds it to the scene and bloom before exposure, outside the speed blur and
the fringes, since it is light in the lens and shouldn't move with the scene. That set is laid
out from `tonemap.frag` through the GPU layer (see [GPU layer](gpu-layer.md#gpu-layer)). The flare
is recorded inside bloom's `GpuTimer` span, so the stats panel counts it as bloom. `PostStage`
reads the exposure step from `ExposureClock.Step` instead of keeping a copy of its own.

In Super, `FrameMaker` copies `ViewLights.LensFlareSettings` into `FrameView.Picture.LensFlare`.
The API lives on `ViewLights` (`LensFlare` and `FlareLight`) through `ViewLensFlare`, which joins
the named lights to the settings' own in one array, because `ViewEffects` is at Roe's member
limit. `WorldLights` reads the newest `LensFlareSettings` component.

### Paint

The oil-paint look (`Passes/PaintPass.cs`) is an anisotropic Kuwahara filter with polynomial sector
weights, written from Kyprianidis, Kang and Döllner (2009) and Kyprianidis, Semmo, Kang and Döllner
(2010). It runs in `PostStage` after bloom, which reads the picture unpainted, and before the
exposure meter and the tonemap, in HDR on the picture the tonemap reads: the resolved image under
anti-aliasing, or the HDR target without it. It paints that picture in place, in two steps.

`paint_filter.comp`, which `Passes/PaintFilter.cs` dispatches, paints a half-size picture in `GBuffer.HdrFormat`, made the first time a frame
paints, so a game that never paints never holds it. Each 16 x 16 group first asks whether any of
its pixels will be painted, taking the farthest of the four scene pixels each covers, since paint
only grows with distance. A group with none writes the picture as it is, unfiltered, and skips the
tile, since the composite won't show it there. Otherwise it loads
the half-size picture round it into shared memory once, with an apron of 11 pixels on every side
(`REACH`, which must match `PaintConstants.MaxReach`). Each half-size pixel is the mean of the four
it covers, read with one linear tap. Colours are exposed with this frame's exposure, squashed into
0 to 1 by dividing by one plus the largest channel, which keeps the hue, so the sun doesn't drown
every sector's variance, and stored as halves.
A group whose steepest gradient is below `FLAT`, such as clear sky, writes the picture as it is.

The group then works out the structure tensor from Sobel gradients summed over the colour
channels, smooths it over 5 x 5, and from its eigenvalues gives each pixel an ellipse along the
edge it sits on: the radius times one plus the anisotropy along it, capped at the apron, and divided
by the same across it, so a clear edge gets a stroke up to twice as long and half as wide. The ellipse is
cut into eight overlapping sectors with the polynomial weights of the 2010 paper. Each tap, on a
grid over the unit disc, adds to the sectors it falls in. A sector's mean colour is weighed by
`1 / (1 + (hardness * variance)^4)`, so a flat sector counts far more than one across an edge, and
the pixel is the weighed mean of the eight, unsquashed and divided back by the exposure.
`Hardness` is 200 at sharpness 0 and 30 times that at 1.

`paint_composite.frag` lays the half-size result over the full-size picture with premultiplied
blending, as much as `paintMask` in `paint.glsl` gives each pixel: the amount, or the amount times
a smoothstep from near to far along the view, with depth 0, the sky, counting as far. Below
`PAINT_CUT` (0.02) it discards, so the pixel stays bit for bit as it was. Bloom reads the picture
before the paint, so the glow keeps its shape; the meter reads it after.

`PaintConstants.For` turns `PaintSettings` into the push constants on the CPU, with nothing
allocated. The brush is given in pixels of a picture 1080 tall and scaled by the display height,
not the render size, then halved for the half-size picture and capped at the 11 pixels the tile
holds, so the largest brush is smaller than asked for past about 1485 pixels tall, and strokes
along an edge stop stretching sooner. It clamps what
Super would refuse, since Rendition used alone doesn't check: the amount to 1 and near to just
short of far. The filter and composite sets are written once with `Descriptors.ImageWrite`, again
when the source changes, and the half-size target is dropped on a resize. `GpuTimer` reports the
two steps as "Paint", between "Bloom" and "Tonemap".

At 1080p on an RTX 4060 Ti, with the whole of Terrain painted, paint took 12 to 16% of the GPU
frame. Those runs shared the GPU with another program, so every pass was several times slower than
it is alone, and the absolute time, 4 to 7 ms, overstates it; alone it should be near 1 ms. Most of
it goes to loading the tile and working out the tensor, not to the taps: halving the taps barely
moved it, which is still to be explained. A frame that paints nothing costs nothing.

In Super, `ViewEffects.Paint` checks the settings with `PaintChecks` and keeps them in `ViewLook`,
which holds the finish, the screen effects and the paint together, because `ViewEffects` is at
Roe's member limit. `WorldLights` reads the newest `PaintSettings` component, and `FrameMaker`
copies `ViewLook.Paint` into `FrameView.Picture.Paint`.

Auto exposure meters the frame on the GPU and never reads it back. Before the tonemap,
`exposure_histogram.comp` reads the image the tonemap and bloom read (resolved, or HDR
without anti-aliasing), so it sees the lit frame before bloom. It puts each pixel's
luminance into one of 64 bins spanning -8 to +16 EV. A pixel adds a whole-number weight
rather than 1, so the bins stay exact integers: `1 + round(centre * 15 * (1 - 2|uv - 0.5|^2))`,
which is 1 at the corners and anywhere at a centre weight of 0, and up to 16 in the middle.
At 4K that is at most 133 million a bin, well inside a `uint`. Each 16 x 16 group counts into shared
memory first, then adds its bins to a storage buffer. Black, negative and NaN pixels go to
the first bin and anything past the top, such as a sun disc of 30000, to the last, so
nothing overflows or falls outside. `exposure_adapt.comp` then runs as one group of 64.
It reads and empties the bins, takes the mean bin centre of the 40th to 95th percentile,
clamps it to `MeteringSettings.Darkest` and `Brightest`, and moves the stored EV towards it by
at most the rise or fall it is pushed. Both passes read one push constant block (`Metering` in
`exposure.glsl`, `MeteringConstants` in `ExposureMeter`), which each pass sets as it runs, since
they are two compute passes on the GPU layer. The tonemap reads the EV
from the same buffer as a third descriptor set (`ExposureMeter.Set`) and multiplies by
`0.18 * 2^-EV`, which puts the metered brightness at middle grey, on top of
`PostSettings.Exposure`, which then works as compensation. The buffer is
`uint bins[64]; float adaptedEv; float pad` (`exposure.glsl`), a layer buffer zeroed once at start by a `WriteBuffer`.
`Passes/Exposure.cs` does the same sums on the CPU for the tests. The time the two passes
take counts towards the tonemap's in `GpuTimer`.

The CPU only keeps time (`ExposureClock`). `Exposure.Aim` turns the settings into an
`ExposureAim`, and each frame's `ExposureStep` carries it with the change in `FrameView.Time`
since the last metered frame: the rise is `AdaptationSpeed` times that and the fall
`Metering.DarkSpeed` times it. `Exposure.Speed` turns a speed of 0, and any speed that isn't
finite and above 0, into the default (2 into the light, 1 into the dark), because a negative step
would flip the shader's clamp. `Aim` also holds the centre weight to 0 to 1 and drops a limit
that isn't a number or a darkest past the brightest, which would make GLSL's `clamp` undefined;
missing limits are `±float.MaxValue`. `view.Effects.Finish` refuses all of those instead, in
`FinishChecks.Metering`, so only Rendition used alone relies on the fallbacks. The first metered frame snaps to the target,
as does the first after metering was off and the first after time went backwards, such as
a restart. Super's screenshots and recordings step `Time` by a fixed tick and settle at a
fixed moment, where the step is 0, so the same seed and ticks give the same bytes. The
interactive loop uses real time, so it adapts at the same speed whatever the frame rate.
Metering runs only when `PostSettings.AutoExposure` asks and `RenderEffects.AutoExposure`
isn't in `Off`. Otherwise `Renderer.Render` adds the bit to the shaders' `frame.off`, the
passes aren't recorded and the tonemap multiplies by the fixed exposure alone, exactly as
before. Probe captures never reach the tonemap, so exposure isn't in the lighting hashes.

Anti-aliasing is temporal. The camera shifts by less than a pixel each frame, and each
pixel blends with where that surface was last frame, so many samples build up per
pixel. It also smooths the grain from soft shadows, ambient occlusion and rough
reflections. Colours are blended in a squeezed range so bright pixels don't dominate,
and history is pulled back into the range of nearby colours so old images don't trail
behind. It runs before bloom and tonemapping, on HDR colour. It replaced FXAA, which
couldn't remove shimmer.

History is found from depth and the camera, as before, unless the motion vector disagrees.
`taa.frag` takes the nearest depth of the 3x3 around the pixel, works out the camera's
motion at that texel, and compares it with the motion target there. When they differ by
more than 0.01 px plus 1/512 of the camera's motion (the target's 16-bit precision), the
surface moved on its own, and history is read where its motion vector points. Otherwise
the camera path runs exactly as it did, so still scenes look the same as before motion
vectors existed.

Depth of field (`Passes/DepthOfFieldPass.cs`) runs after anti-aliasing and before bloom, on
the image bloom and the tonemap read: resolved, or HDR without anti-aliasing. It comes after
the copy to history, so TAA and screen-space reflections keep a sharp history, and it blends
in place over that image, so bloom, the exposure meter and the tonemap need no new inputs.
The CPU works out one number per frame with `ThinLens`: the circle of confusion of a point
at the horizon, (f/N) * f / (S1 - f) on a 36 mm sensor, in pixels of the scene's width
(`DepthOfFieldConstants.For`), so render scale changes it with no code of its own. The
shaders scale it by |d - S1| / d for each pixel's view distance d, signed so near is
negative, and clamp it at 16 pixels in radius (32 across). `dof_coc.frag` halves the frame, keeping the circle of
the nearest of each four pixels so a blurred thing in front keeps its edge. `dof_blur.frag`
gathers two layers from a 48-tap golden-angle disc, both premultiplied: the far layer over
this pixel's own circle, from taps whose circles reach it, so sharp things in front never
smear into the background; and the near layer, whose taps spread their colour over their
own circle's area, so it covers past its edges and its alpha says how much. `dof_combine.frag`
blends them back at full size: the far layer by the pixel's own full-size circle, so edges
stay crisp, and the near layer from the strongest of five taps 2 pixels apart. Circles under
a quarter of a pixel blend nothing. The pass runs only when `PostSettings.Lens.Aperture` is above
0, the lens is valid and `RenderEffects.DepthOfField` isn't in `Off`; a lens `view.Effects.Finish`
would refuse simply gives no blur in Rendition alone. Probe captures only record the scene,
never this pass, and `PostSettings` isn't in the lighting hashes, so focusing never captures
a probe again. `GpuTimer` reports it as "Depth of field". Its three half-size RGBA16F layers
take 6 bytes per scene pixel, about 12 MB at 1920 x 1080, so they are made the first time a
frame draws depth of field, not at start. A resize or render scale change frees them, and the
next frame that draws it makes them again at the new size. `ThinLens.IsValid` answers what
`Check` would, without throwing, so the frame asks it every time.

`FrameView.Picture.Post` holds the look of the image: bloom, exposure, white balance, contrast and saturation,
then lift and gain after the curve, in the tonemap pass, then sharpening, vignette and film grain in the finish pass. Grain and
dither also hide the steps an 8-bit screen would show in slow gradients.

Transitions happen in the finish pass too, so they work on the display picture and not
on HDR light. `FrameView.Picture.Transition` carries a style, an amount from 0 to 1, a colour, a
wipe direction, an iris centre, a softness and a hold number, and the pass gets all but
the hold as 48 bytes of push constants (`TransitionConstants`). A fade mixes towards
the colour. A dissolve, wipe or iris mixes from the `Held` target, a copy of the last
picture, to the new one. A wipe measures along its direction with the screen's aspect,
so it crosses corner to corner. An iris measures the distance from its centre against the
furthest corner. Both soften the edge with a smoothstep. Vignette and dither come after the
mix, so they don't move.

The Super side (`Transitions`) raises the hold number each time a transition that needs
the old picture starts. When the renderer sees a new number, it copies the LDR target,
which still holds the last frame, into `Held` before drawing the new one. `Held` is cleared
to black when there is no last frame yet, such as on the first frame or after a resize. WebGPU
clears a texture only as a render pass begins, so that clear is a pass that draws nothing.
A blend never reaches the renderer: Super moves the camera between the last camera shown
and the one `Draw` sets.

### Looks

A look never reaches Rendition as such. `ViewLook.Style` holds the `ArtLook` for one frame and is
cleared with the rest of the view. `ArtStyle` is a singleton `IDrawHook` that `HostServices`
registers, and its `AfterDraw` sets the style after the game's own `Draw`, so the game can still
read it but a look set by hand in `Draw` is overwritten while `ArtStyle` is in use. A blend keeps
three looks: the one it started from, the one it goes to and the one last shown. `Use` makes the
last one shown the new start, so a blend begun partway through another carries on from the
picture on screen with no jump. The blend's share is `view.SecondsSince(start) / seconds`, eased
with a smoothstep, and `SecondsSince` counts real ticks plus the frame's blend between them, so
slow motion doesn't stretch it and it moves smoothly between ticks. `ArtLook.Lerp` mixes each number
and switches the name and the colour table at the halfway mark. Paint and retro pixels mix
through `LookMix`, because their zeros mean none: paint mixed with none keeps the brush and grows
only its amount, and retro pixels grow from 1 and thin from 256 shades, taking the dither of the
side that has one.

`FrameMaker.Create` lays the look over what the game set for the frame with `LookLayer`. Every
number is added to the game's and held to its range, so `Looks.Natural`, whose numbers are all
zero, is exactly the game's picture. The finish adds to `PostSettings` field by field and keeps
the game's tonemapper and lens. Paint goes from the game's to the look's by the look's amount, through `LookMix.Paint`, so it
eases from whatever the game painted and is the look's alone at an amount of 1. A sun's
colour is tinted towards warm or cold, divided by the tint's luminance so it keeps its brightness,
then scaled by `2^Sun`. The sky's brightness and the flare's intensity are scaled in stops, the
fog's density is added and the clouds' cover is added, with fair-weather clouds for a sky that has
none, whose cirrus grows with the cover up to fair weather's at its cover so they ease in from a clear
sky, and nothing for a view without a sky. Since these only change `FrameView`, the graphics
switches still win: a look can't turn on fog, clouds, paint or a flare the player has switched
off. Nothing here allocates; it copies structs.

A changed sun colour changes the bake's key, so `AnimatedLights` lights the sun live while a
blend moves it and goes back to the bake once it has held still for a second. A held look with a
different sun keeps the sun live, and the bake's bounce keeps the game's colour.

### Retro pixels

Retro pixels cost a few instructions in `finish.frag` and no pass of their own.
`RetroSettings.Pack` puts them in `screenRetro` in the frame's screen block: x is a pixel's height
as a share of the picture's, from a size given for a picture 1080 tall and capped at
`MaxPixelSize`, y is the number of steps between black and white (levels minus one), and z is the
dither. It packs zero, which the shader reads as none, when `RenderEffects.Retro` is off.

The shader snaps the UV to the centre of a square block before it samples, so the sharpening,
the transition's fade and the vignette all see the block's colour; a dissolve's held picture is
read unsnapped. After grain is added in display (square root) space, each channel snaps to
`floor(display * steps + threshold) / steps`. The threshold is 0.5 without dither and a 4 x 4
Bayer value per block with it, so the blocks, not the screen's pixels, carry the pattern. Doing it
after grain lets the grain choose between neighbouring steps, which softens banding in VHS. A
debug view skips both. The interface is drawn after the finish pass, so it stays sharp.

## Upscaling

`Upscaler.Fsr` hands anti-aliasing to AMD FSR 3.1 (`Passes/FsrPass.cs`, `Vulkan/Fsr.cs`).
FSR comes as AMD's prebuilt FidelityFX SDK 1.1.4 library, `amd_fidelityfx_vk.dll`, kept in
`third_party/fidelityfx` with its licence and copied next to every game. `Fsr` reaches it
through P/Invoke on the four calls of the FidelityFX API (`ffxCreateContext`,
`ffxDestroyContext`, `ffxDispatch`, `ffxQuery`), with its chained descriptor structs
written out by hand. The library is looked for once; when it can't be loaded,
`Upscale.Choose` falls back to TAA and says so once on the error stream, and when the
context can't be made, `FrameTargets.Rebuild` does the same. The library reports the provider it
picked, version 3.1.4 here, and `Renderer.Stats.UpscalerVersion` returns it as "3.1.4".

FSR draws only while anti-aliasing is on and the render scale is 1 or less. It then owns
both TAA's job and the finish pass's stretch: the G-buffer, HDR and depth stay at the scene
size, and `PictureTargets.Display` (the G-buffer's `Picture`), the window's size, sizes `Resolved`, the LDR target and
`Held`, so depth of field, bloom, the exposure meter, the tonemap and the finish pass all
run at the window's size and the finish pass reads one window pixel per pixel. `Resolved`
is always made with storage use, since FSR writes it from compute. Starting or stopping
FSR, a resize or a render scale change rebuilds the targets, which makes a new FSR context
for the new sizes, and the first frame after has `Reset` set, as does any frame after the
history was lost.

Each frame the camera is shifted by `Upscale.Jitter`, the Halton (2, 3) point FSR's own
query would give, in scene pixels with y down, from a cycle of ceil(8 / scale²) frames
(`Upscale.JitterPhaseCount`): 8 at a render scale of 1 and 18 at 0.67. TAA keeps its 16.
FSR gets the same shift, with the same sign: a shift of +x moves the picture right and +y
moves it down, as FSR's samples do. Flipping the sign blurs the picture, and the edge
count of a Courtyard shot at 0.67 drops by a fifth.

Two fragment passes get FSR's inputs ready. `fsr_motion.frag` copies the motion target and
fills in the sky, which no draw writes, with the camera's own motion, worked out as
`taa.frag` does, since FSR would smear a turning sky it was told stood still. The motion is
already in scene pixels from now back to then, which is what FSR reads, so the motion
scale is (1, 1). `fsr_exposure.frag` writes the tonemap's exposure into a 1 x 1 R32F image.
The meter runs after FSR, so this is last frame's adapted exposure, which moves too slowly
for the difference to show. FSR is told the picture is HDR and the depth reversed and
infinite. Its depth maths takes the smaller and the larger of `CameraNear` and `CameraFar`
and picks the transform from those flags, so their order doesn't change the picture, and
only the smaller, the camera's near plane, is used. `CameraNear` is the largest float and
`CameraFar` the camera's near plane only because FSR's debug checker, with inverted,
infinite depth, warns unless `CameraNear` is the largest float and no smaller than
`CameraFar`. The near plane comes from the projection's M43. An orthographic view has no near plane or field of view, so it gets
stand-ins of 0.1 and 60 degrees.

The HDR image is copied to the reflection history every FSR frame, since FSR keeps its own
history at the window's size and screen-space reflections read the lit scene.

FSR's Vulkan backend chooses its shaders from what the GPU supports, not from what the
device turned on, so `VulkanDevice.Create` turns on, where the GPU has them, 16-bit floats and
ints in shaders and storage, non-uniform indexing of storage buffers, and subgroup size
control with full subgroups. FSR's backend also looks up `vkGetBufferMemoryRequirements2KHR`
by its KHR name whenever the GPU offers dedicated allocations, and calls it without
checking, so the device turns on `VK_KHR_get_memory_requirements2` where it exists; without
it, making the context crashes.

`VulkanDevice.Create` also turns on ray queries when `RayTracingSupport.Missing` finds nothing
missing: the three extensions in `RayTracingSupport.Extensions`, and the `bufferDeviceAddress`,
`accelerationStructure` and `rayQuery` features, checked on the same `GetPhysicalDeviceFeatures2`
chain as the others. The last two feature structs belong to their extensions, so
`RayTracingSupport.CanAskForFeatures` puts them on the chain only where the GPU lists both
`VK_KHR_acceleration_structure` and `VK_KHR_ray_query`; elsewhere the query is the one it was
before tracing and they read as false. `VulkanContext.CanTrace` says whether they are on and
`DeviceAbilities.NoTraceReason` says what was missing, such as `no VK_KHR_ray_query`, or `turned off with --no-trace` for
`RendererOptions.DisableRayTracing`. When anything is missing the device is made exactly as
it was before, so a GPU without ray queries loses nothing.

AMD's prebuilt shaders declare FSR's luma history storage image as Rgba8, though FSR makes
that image RGBA16F. The validation layer reports it on every FSR dispatch, and it is a real
bug in AMD's shader, not a harmless message: Vulkan says a storage image's declared format
must match the view's, and when it doesn't, what the shader reads and writes there is
undefined. The luma history is FSR's own record of how bright each pixel was over the last
frames, which it uses to tell a steady thin detail from flicker, so on a driver that takes
the declared format at its word, FSR could mis-judge those pixels and shimmer or smear
them. `VulkanValidation.IsFsrLumaHistoryFormat` matches that one message, by the variable and
both formats, and prints a note once instead of counting it, so any other message, from FSR
or anything else, still counts and a screenshot run can still demand 0 messages.

We accept it because it is inside `amd_fidelityfx_vk.dll`, in an image FSR makes and only
FSR touches, so nothing we do can fix it short of rebuilding AMD's shaders ourselves; the
pictures we've checked show nothing wrong; and TAA, the default, never runs it. If FSR
shimmers or smears on some GPU and TAA doesn't, this is the first thing to suspect, and a
newer FidelityFX release that fixes the declaration should replace the DLL and the matcher.

DLSS is not supported: it runs only on NVIDIA's RTX cards and would need NVIDIA's own
library beside AMD's, while FSR runs on every GPU.
