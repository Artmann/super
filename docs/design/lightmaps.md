# Lightmap design

How Rendition lays out, traces, filters and bakes lightmaps and probes.

## Lightmap UVs

A lightmap needs every surface to have its own spot on a texture, so meshes get a second UV set for it.
`LightmapUnwrap.Unwrap` gives a mesh that set (`Vertex.Uv2`).
`LightmapUnwrap.Problem` checks such a set and names the first thing wrong with it, or returns null.
Both keep the triangles and their order; `Unwrap` only splits a vertex where two charts meet.

The steps live beside it in `src/Rendition/Lightmaps`:

- `UnwrapCharts` grows the charts and `ChartCutter` cuts them back.
- `ChartPage` lays them out on the page.
- `TriangleOverlap` and `FarShareSearch` find triangles that overlap or share a texel.
- `UvSet` and `TexelOwners` hold what `Problem` reads.

### Growing charts

Charts are found without looking at the first UVs, so a texture seam doesn't cut one.
Corners are welded by exact position, and two triangles join across an edge only when the vertex normals on both sides agree, so hard edges always cut.
A chart grows breadth-first from the lowest free triangle while each new triangle stays within 60 degrees of the chart's running area-weighted mean normal.

A finished chart then drops every triangle more than 75 degrees from its final mean normal, and keeps only the part still joined to its first triangle.
That's because a big face grown late can pull the mean round until an early small face is nearly edge-on and its density collapses.
The chart is laid flat on the mean normal's plane.
If any two of its triangles overlap there, as on a ramp that turns over itself or where a triangle folds back, it is cut back to the part grown before the later of the two.
Dropped and cut triangles grow charts of their own first.
Triangles with no area join a neighbour's chart, breadth-first so a run of them all finds one, or get a chart of their own one texel wide.

### Packing charts

Each flat chart is turned to its smallest bounding rectangle and scaled by its own `sqrt(world area / flat area)`, so a chart tilted from its plane gets the same density as a flat one.
One scale for the whole mesh, in texels per metre, is then searched for at the page size `Unwrap` is given (the 512-texel `ReferenceSize` unless the caller names another).
It starts where the charts' areas, each with its rectangle margin and gutter added, would just fill the page.
It grows or shrinks by a tenth until it crosses between fitting and not fitting in `SkylinePacker` with a two-texel `Gutter`, then halves the gap six times and keeps the largest scale that fit.

`ChartRectangle` gives each chart's rectangle: its width in texels rounded up plus one, with the chart centred.
So every texel it touches, counted conservatively, lies inside its rectangle, and the gutter `Problem` checks is the one the packer kept.

Once packed, two triangles of one chart can still touch the same texel while lying far apart on the surface, when a chart curls round so its arms come within a texel of each other.
Their lighting would bleed across.
For each such pair, `Unwrap` takes the point of each triangle nearest the texel's centre.
If those are more than four texels apart on the surface, measured by the triangles' own stretch, it cuts the chart back to before the later triangle, as for an overlap, regrows the rest and packs again.

`FarShareSearch` only visits texels two triangles touch.
It takes each triangle's run of touched texels along each row from `UnwrapMath.TouchedRows`, which are contiguous, sorts the runs by row and start as plain numbers, and walks only where runs overlap.
The sort is on `long`s because sorting tuples with the default comparer is many times slower under the browser's interpreter.
`TexelOwners` claims texels by the same runs.

### Checking a set

`Problem` finds charts as triangles joined by edges whose corners match in both position and UV.
It checks, in order, that:

1. Every corner is inside 0 to 1.
2. No texel at 512, or the size it's given, is touched by two charts.
3. No two triangles of one chart overlap by more than a hundredth of a texel.
4. No two triangles of one chart share a texel while lying far apart by the rule above.
5. At least two empty texels lie between different charts.
6. Texel density, per chart, varies less than four times across the mesh.

The overlap inside a chart is measured by area rather than by touched texels, because neighbours in a fan share texels along their edges.

### In the model cooker

The model cooker runs this step once a model's vertices and indices are complete, scaled and centred, and before masks bake, so masks and lighting read the same set.
It works per mask group, the parts of one material, which is what `MaskBaker` bakes one mask for.
Each group has its own 0 to 1, and two groups may overlap each other there, so the lightmap gives each group its own rectangle.

A group keeps the file's second UV set when every one of its meshes has one and `Problem` passes it for that group alone.
Otherwise only that group is unwrapped: at 512, and at 1024 and then 2048 when its charts don't fit, with the two-texel gutter at that size.
If they don't fit at 2048 either, the model's cook stops with `Unwrap`'s message and the material's name.
The cooked model doesn't record the size a group was unwrapped at.
A group unwrapped above 512 has a gutter of under two texels in a 512 rectangle, like any group whose lightmap rectangle is smaller than the size its set was made for, so the lightmap layout's dilation must cover that.

The cooker notes which groups got new sets with `CookOutput.Note`, since the user did nothing wrong; a note isn't a warning and isn't kept in the cook cache.
A model of one material, or one whose every material had none, gets one line: `made a second UV set for lighting: ` and the reason.
The reason is `the file has none`, how many of its meshes have none when only some do, or `Problem`'s sentence.
Meshes are counted after flattening, which can join a material's meshes that have the same attributes, so the count can be lower than the file's.
Otherwise the materials that had none share a line, `made a second UV set for lighting: materials a, b and c have none`, and each of the rest gets `material a: made a second UV set for lighting: ` and its reason.
The note is only for an unwrap that ran.
One recalled from the step cache says nothing, and neither does a cook whose whole model comes from the record cache.

The step cache keeps each group's unwrap under the `lightmap-uv` step.
It is keyed by the SHA-256 of the group's vertices' positions and normals and its indices, which is all `Unwrap` reads, with `LightmapUnwrap.Version`, the hash of `LightmapUvs.cs` (the source that defines `Unwrap` and the kept bytes), and the largest page size it may try.
The kept bytes are, for each of the group's new vertices, the group's old vertex it copies and its new second UVs, then the group's new indices, so a recall rebuilds the split vertices without unwrapping.
Groups kept as they were hold on to their vertices in order, and the unwrapped groups' vertices follow.
So every group of a cooked model passes `Problem` on its own, at 512 or at the larger size it was unwrapped at.

### Generated meshes

Generated meshes are one group each.

`Shapes` don't unwrap: they know their pieces, so `ShapeBuilder` makes each `Grid` (a box face, a revolved side, an extrusion strip) and each `Disc` cap one chart.
A grid keeps its columns and rows, each column as wide in metres as its widest row and each row as tall as its tallest column.
So a chart is only ever stretched where the surface narrows, never squeezed, and two triangles that share a texel are always neighbours.
A row that is all one point, a pole or a cone's tip, becomes one point in the chart.
So the fan round it is joined by edges and `Problem` sees one chart rather than a ring of single triangles touching at a texel.
A cap is laid out by its own x and z.

`Build` packs the charts' rectangles, sized by `ChartRectangle`'s rule, with `SkylinePacker` and a two-texel gutter at one texels-per-metre for the whole shape.
That is the most that lets the longest side fit, or else the largest that fits.
It is found by bisection, starting between a scale that fits and the one at which the charts' summed area fills the page, which no packing can beat, and stopping when the two are within 0.1%.
It tries 512, then 1024, then 2048 (`LightmapUnwrap.LargestSize`, the one limit the cooker, shapes and `WithLightmapUvs` share).
Extrusions along a spline go through the same `ShapeBuilder`, so they need no unwrap either.
`MeshComposer` is the public face of `ShapeBuilder`: its `Grid` is `AddGrid`, so each grid is a chart packed with the others, and `Shapes.Plane` is built through it.
Its `Add`, `Box`, `Wall` and `Tube` go in through `ShapeBuilder.Append`, which makes no chart, so those vertices keep the `Uv2` they came with and can overlap; `WithLightmapUvs` replaces the set when the mesh is to be baked.

`Flat` and `Bend` keep the `Uv2` they're given, so a tightly bent mesh can fail `Problem`.
A `Heightfield` chunk's `Uv2` is its grid position over its quads, so the one chart fills 0 to 1.

`GeneratedMesh.WithLightmapUvs` returns the mesh when `Problem` passes its set at 512, the only size it checks, as the cooker does, since the layout counts on 512.
Otherwise it unwraps at 512, then 1024 and 2048 when the charts don't fit.
A set laid out for 1024 that fails at 512 is replaced.
A mesh whose `Uv2` are all one point, as when nothing set them, goes straight to the unwrap without the check, unless it has no area to light.
That's because such a set can't pass, and the check is about as slow as the unwrap in the browser.

## Lightmap layout

`LightmapLayout.Build` (`src/Rendition/Lightmaps/LightmapLayout.cs`) gives each static draw a square on a lightmap page.
It is pure, needs no GPU, and returns a `LightmapRect` (page, scale, offset) for each bake id, so a bake and the frames that read it agree on where a draw's light is.
Later steps rasterize into these squares, keep them in the `.lightbake` file and sample them.

A draw takes part when its `BakeId` is non-zero and `getsLightmap`, which `Build` requires, says its material may have one.
`DrawItem` doesn't say whether its material sways in the wind or is see-through; the material does, so the caller decides.
A draw it refuses gets no rectangle and is not in `Left`.

Draws are keyed by (`BakeIds.Instance`, transform, material).
Parts of one instance, in one place, with one material share a rectangle, since each material's `Uv2` fills its own 0 to 1.
The parts are draws of one mesh with different index ranges, so one key always means one mesh.
Two different meshes under one key would write over each other's texels, so `Build` throws `InvalidOperationException`, naming the instance.

### Square sizes

The side is `sqrt(area) * TexelsPerMetre`, rounded and clamped to 8 to 1024 texels.
The area is the sum, over the draws that share a rectangle, of the area of the triangles in each draw's index range (`FirstIndex`, `IndexCount`), in the mesh's own units, times `|det(M)|^(2/3)`, with `M` the transform's upper 3 by 3.
The determinant is how much volume scales, so its two thirds power is how much area scales for a uniform scale (a 2x scale gives 4x).
A non-uniform scale is approximated by its geometric mean.
So a wall of 10 square metres and a trim of 0.5 of one mesh get sides of 63 and 14 at 20 texels a metre, not 65 each, because a material's `Uv2` is unwrapped from only that material's triangles.

The area comes from the `meshArea` callback, `(mesh, firstIndex, indexCount)`.
`Renderer.Assets.CreateMesh` keeps a running total of each mesh's triangle areas (`LightmapLayout.CumulativeAreas`, four bytes a triangle).
`SceneStores.AreaOf` reads a range from it with `LightmapLayout.RangeArea` as the difference of two entries, so a range past the end counts only what the mesh has.

### Pages

Pages are 2048 texels square and there are at most 8.
Squares are sorted by side, largest first (ties by their first draw's order).
Each page takes as many from the front as `SkylinePacker.TryPack` fits with a `LightmapUnwrap.Gutter` of 2: all of them if they fit, else a bisection on how many.
The rest go to the next page.
A 1024 side plus its gutter leaves room for only one on a page.
Draws whose squares are not placed after 8 pages are named in `Left`, in draw order.

`Scale` is the side over 2048 and `Offset` the corner over 2048, so the draw's 0 to 1 covers the square itself and the gutter lies outside it.
The bisection assumes a smaller prefix fits whenever a bigger one does, which the skyline mostly keeps; when it doesn't, a page is left a little emptier.
Nothing fills one page's gaps with smaller squares from later ones.
The packing itself is `SquarePacking` (`src/Rendition/Lightmaps/SquarePacking.cs`), which places `LightmapSquare`s, one per rectangle, for both `Build` and `Single`.

### Chunk pages

A chunk's lightmap is one page of its own size, from `LightmapLayout.Single`.
It takes `LightmapChart`s (a bake id and an area in square metres) and the density, and gives each the same square as `Build` would (`sqrt(area) * texelsPerMetre`, clamped to 8 to 1024).
It then tries `SkylinePacker.TryPack` on a page of 64, 128, 256 and so on up to 2048, and keeps the first side that holds every square with the gutter.
Two squares of 127 and their gutters make 258 across, so three of them fit 256; make one 128 and the page is 512.
`PageSide` says which side was chosen (2048 for `Build`), and `Scale` and `Offset` are relative to it.

A chart that is not placed even at 2048 is named in `Left`, in the order given.
The largest squares that fit together are kept first, by the same bisection `Build` uses.
Then each remaining square, largest first, is added if everything still packs, since there is no next page to take it.
The baker reports the rest, which are lit live.
A layout from `Single` has one page (page 0), or none when it is given no charts.

`LightmapLayout.BuildSingle` takes draws, the area callback and `getsLightmap` as `Build` does, groups them by the same key and measures each group the same way.
It then hands the groups to `Single` as charts and gives every draw of a group its chart's rectangle.
A group's chart is named by its first draw's bake id, and every draw of a group that doesn't fit is in `Left`.

### Draws that don't fit

`Renderer.Baking.Bake` and `Baking.BakeChunk` read `Left` once the layout is built, and throw `InvalidOperationException` when it holds anything.
The message gives how many draws did not fit and suggests fewer texels a metre or a smaller area.
Without it those draws would have no rectangle, lose their Baked lights' direct light, and the bake would still report success.
`Single` can leave charts out (a chunk of more squares than one 2048 page holds), so the chunk path needs the check too.
`--bake` prints the message as one line and exits with 1 (`Game.TryBake`).

## Texel setup

`Baker` (`src/Rendition/Baking/Baker.cs`) is the GPU baker, and texel setup is its first stage.
`SetUpTexels(cmd, layout, draws)` records it.
For every texel of every page in a `LightmapLayout`, it finds the world position, geometric normal and shading normal of the surface under it, and whether the texel is valid.
[The path tracer](#the-path-tracer) traces light from these.
The baker owns its images, pipelines and descriptor sets; none of the frame's bindings change.

Its parts are separate types in `src/Rendition/Baking`:

- `TexelPages` holds the pages and which bake has claimed them.
- `TexelDraw` draws the static draws into them, through `TileResolve` without conservative rasterization.
- `TexelValidity` marks the valid texels.
- `BakeTracePass` traces the paths and reads back their sums (`SumsReadBack`).
- `BakeProbePass` traces the probes.

The three ray-traced compute shaders share `BakeComputePass` for their layouts and pass loop, and the sizes and formats they share are on `BakeGpu`.

Each page has four 2048 square images:

- Position (`rgba32f`), where w is the number of the rectangle covering the texel, from 1, and 0 where nothing does.
- Geometric normal (`rgba16f`).
- Shading normal (`rgba16f`).
- Validity (`r8`), 1 for a covered texel outside walls.

They are made the first time a layout needs that many pages and kept.
`SetUpTexels` leaves them in the general layout for compute shaders and copies.
`ReadTexels` copies a region back for tests, 11 floats a texel.

### Drawing texels

`bake_texels.vert` draws each static draw with a rectangle into its page, using its second UV set, `Vertex.Uv2` (vertex attribute 6, the same set the wear and dirt masks read), as the position.
`Uv2 * Scale + Offset` is 0 to 1 on the page, and twice that minus one is clip space.
The draw's transform, rectangle and the rectangle's number are push constants, so the pipeline has no descriptor sets.
`bake_texels.frag` writes the world position, with the rectangle's number in w, and the normal blended from the vertices, both moved by the transform as `gbuffer.vert` moves them.
The geometric normal comes from how the position changes from texel to texel, turned to the side the vertex normals face, since second UVs may be mirrored.
Nothing is culled.

A triangle thinner than a texel can miss every texel's centre and leave its texels empty, so coverage must count any part of a texel.
Where the device has `VK_EXT_conservative_rasterization` (`DeviceAbilities.ConservativeRasterization`), the pipeline overestimates.
Every texel a triangle touches is drawn, its attributes taken at the texel's centre, extended along the triangle's plane.
A draw's own rectangle therefore spreads one texel into its gutter, which is what the gutter is for.
Those texels hold their own rectangle's number, so the filter keeps them with their chart.

Elsewhere the page is drawn in 512 square tiles into 8x multisampled targets (or the most samples below 8 the device has).
The viewport still spans the page, so a rectangle lands on the same texels from any tile, and `bake_resolve.comp` copies each tile into the page.
The positions and normals are `centroid`, so every covered sample of a texel holds a point on its triangle.
The resolve takes the first covered sample, and with the standard sample positions the lower samples lie nearer the centre.
Tiles no rectangle reaches stay cleared.
`Baker.ForceMultisample` takes this path on any device, so the GPU tests run both.

### Texels inside walls

`bake_validity.comp` then marks texels inside walls.
From each covered texel, 1 mm along its geometric normal, it sends 16 rays of 5 cm over the hemisphere, spread by a Fibonacci spiral even in the cosine and turned by a hash of the texel.
It traces them with `trace.glsl` through the same acceleration structures the frame uses.
`SetUpTexels` builds a top-level structure from all the draws with `TraceScene.Collect` and `SceneStores.TraceFlagsOf`, so walls that aren't baked still count.
A ray that hits the back of a one-sided surface means the texel is enclosed.
When more than half do (`BakeGpu.InvalidShare`), the texel is invalid.
A texel nothing covers is invalid too.
The validity shader binds its own set 0 and the resource table as set 1.

## The path tracer

Tracing is the baker's second stage, run as steps of a `BakeJob` (see "Baking as a job"), and `bake_trace.comp` with `bake_lights.glsl` is its shader.
The path itself, from its first direction to its last bounce, is `pathFrom` in `bake_paths.glsl`, which the probes' shader shares (see "Baking probes").

One pass sends one path from every valid texel of a page's region (the bounding box of its rectangles).
It adds what each path brings back to three `rgba32f` sums: irradiance, direction and shadow mask.
The irradiance sum's w adds the square of each pass's luminance.
Sums are float32 so 1024 passes add up without losing the small ones.

The baker reads them back and divides by the passes.
It turns irradiance w into the variance of the mean luminance, `(E[l²] - E[l]²) / passes`, which tells the filter how noisy each texel is.
The filter cleans the page up (see "Filtering and dilation"), and `BakeEncoding.Encode` then writes it as the file stores it.
`BakeEncoding` (`src/Rendition/Baking/BakeEncoding.cs`) holds all the CPU side of turning what the baker read back into the file's pages, with no GPU work of its own.
Every texel's random numbers come from a hash of its place and the pass, so a bake of the same scene with the same settings gives the same file.

### Paths

Each pass first adds the light reaching the texel straight from the lights.
Then a path starts 1 mm (`BakeGpu.TraceLift`) along the texel's geometric normal and goes out cosine-weighted, through the same acceleration structures and material tables as the frame (`trace.glsl`).
At each surface it meets, the path adds the surface's emission, takes the surface's diffuse colour into its throughput, adds the light reaching that surface from the lights, and bounces.
It makes at most 4 bounces (`MAX_BOUNCES`), and from the second on Russian roulette may end it, weighting the survivors up.
Hitting the back of a one-sided surface ends it in the dark, since that is inside something.
A path that misses everything adds the sky cube, times π and `skyIntensity`, as the sky lights a surface under it; with `skyIntensity` 0 the sky is left out.

### Sampling lights

Lights are sampled at every surface (next-event estimation) over their area, so their shadows come out soft:

- A point light over the disc of its sphere facing the point.
- A spot over its disc across its axis.
- A sun over a cone `ShadowSettings.LightAngle` across.

A local light dims with distance and range as `localLightReaching` has it at runtime, measured to its centre.
With up to 16 lights (`ALL_LIGHTS_UP_TO`) every light is sampled.
Above that, 8 candidates (`CANDIDATES`) are picked at random and one is kept by resampled importance sampling, weighted by how much it would give unshadowed.

The direct light of a `Mixed` light is skipped at the texel itself, since the frame draws it live; its light reaches the texel after a bounce.
Its random numbers are drawn all the same, so the paths that follow don't depend on light modes.
A `Baked` light is counted at every surface.

A shadow ray treats a surface whose material is see-through as a pane.
It walks up to 8 (`MAX_LAYERS`) of them and weakens the light by 1 minus each one's opacity, without tinting it, as the frame's shadows do.
Anything opaque stops it.
Each extra layer costs another query.

### Direction and shadow mask

The direction sum adds the direction of each light sampled at the texel and the path's first direction, each weighted by the luminance it brought, with the luminances in w.
Dividing one by the other gives the mean direction, whose length says how much the light leans one way; the filter does this before it smooths.
It is stored as `d * 0.5 + 0.5` in RGBA8 with `|d|` in alpha.
A texel that isn't valid gets nothing from the tracer and is filled by dilation.
One that dilation doesn't reach holds no light, direction (0, 0, 0) and a mask of 1.

The shadow mask comes from shadow rays alone.
Each `Mixed` light with a channel from `ShadowMaskChannels.Assign` carries it in its own bake light (`fadeKind.w`, -1 for none).
Every pass sends one ray from the texel to a random point on each such light that reaches it, adding what gets through to that light's channel: 1 when nothing is in the way, and the panes' transmission when only panes are.
A texel beyond the light's range or outside a spot's cone gets 0.
Several local lights share a channel when their ranges don't overlap, so at most one of them reaches a texel, and each is measured where it shines.
The mean is the share of the light the texel sees.
A channel with no light holds 0 on valid texels and 1 elsewhere; nothing reads it.

### Batches

Passes go to the GPU in batches.
The first is one pass.
After each, `Bake` times it and sizes the next to fit `BakeJobs`' 80 ms batch budget at that rate, at most double the last, so no submit holds the GPU long enough to trip a device timeout.
A chunk's trace also sums its sky and sun transfer; see [Baking a chunk](bakes.md#baking-a-chunk) under "Chunk transfer".
`Renderer.Baking.Bake` takes the lights' modes from `BakeResolver`, so the bake and the frame agree on which lights are moving.
The job builds and holds its own top-level structure, released only when the job is disposed, so it stays alive for the whole trace even if frames are drawn between steps.

## Filtering and dilation

The filter runs on each traced page before `Encode`, on the GPU, over the same region the tracer covered.
`BakeFilter` (`src/Rendition/Baking/BakeFilter.cs`) owns its pipelines.
A job records it with `BakeFilter.Record` into a `FilterRun` from `Baker.CreateFilter`, and `Baker.FilterAndDilate` runs it and waits, for tests.
It uploads the region's means into three `rgba32f` images, works between two copies of them, and reads the result back.
Two shaders do the work, and they share one descriptor set: the page's position, geometric normal and validity, the three inputs and the three outputs.

### Preparing values

`bake_filter.comp` runs first with `stage` 0, which prepares the values.
A value that isn't a number becomes 0, and one past a half float's ±65,504 (infinite ones too) is clamped to it, so one bad path can't spread through the filter or overflow the file.
The direction sum becomes its mean direction, no longer than 1.
A texel that isn't valid is emptied.
From here irradiance w is 1 on a texel that holds light and 0 on one that doesn't, and direction w carries the variance of the texel's mean luminance through the passes.

### The à-trous filter

When `BakeSettings.Filter` is on (the default), 4 passes of an edge-aware à-trous filter follow, with steps of 1, 2, 4 and 8 texels.
They reach 30 texels out with only 25 taps a pass.
Each tap's weight is the 5-tap B-spline (3/8, 1/4, 1/16 out from the middle) on both axes, times four edge terms:

- A Gaussian on the world distance between the two texels, whose sigma is two of the pass's steps (2, 4, 8 and 16 texels). Each pass reaches its own taps, keeping its outer ones at exp(-0.5) on a flat chart, but drops a tap that lies much further away in the world than on the page, such as across a seam inside one rectangle.
- A Gaussian on how far the tap sits off this texel's plane, with a sigma of half a texel, so steps stop it.
- The cosine between their geometric normals to the 32nd power, so creases stop it.
- A stop at a change in the light, as SVGF does: `exp(-|l_p - l_q| / (4 sqrt(var_p) + 1e-6))`, where l is luminance and var_p is the variance of this texel's mean luminance.

var_p is averaged over the texel's 3 x 3 neighbours of the same rectangle, so one texel whose few paths happened to agree doesn't stop the filter alone.
A difference within a few standard deviations of the noise blends, and one past that doesn't.
The 1e-6 only keeps the term defined, so a texel with no noise, such as one in a `Baked` light's full shadow or under it in full view, takes nothing from a neighbour whose light differs at all.
The variance is filtered with the squared weights, `Σw² var / (Σw)²`, so each pass sees the noise left after the last.

A texel's world size is the distance to its neighbours of the same rectangle, so the terms work at any density.
Where the light is noisy, the passes spread a texel's light over roughly 8 texels either way, about 40 cm at the default 20 texels a metre.
Only taps that hold light and were drawn for the same rectangle count.
That keeps one chart's light out of another even where conservative drawing has pushed both into the gutter between them.

So the filter blurs noise and keeps edges.
A flat lightmap comes out flat, a `Baked` light's converged shadow edge stays within a texel or two of where it was traced, and the sky seen on the rim of a face that reaches out past a wall isn't carried in under it.
What still blurs is light that changes by less than its own noise.
A penumbra that is noisy itself, as at `Preview`, can soften a little, and a gentle gradient under heavy noise flattens.
Blotches wider than the filter's reach stay.
The irradiance and direction are filtered.
The shadow mask isn't, since its noise is only inside penumbrae and blurring it would soften every shadow's edge.

### Dilation

`bake_dilate.comp` then runs 8 rings, filtering or not.
In each, a texel that holds no light and has neighbours that do takes the mean of their irradiance, direction and mask, and holds light from then on.
A covered texel only takes neighbours drawn for its own rectangle; a gutter texel nothing covers takes any.
Every texel leaves with direction w set to 1, dropping the variance.
Eight rings fill invalid texels up to eight deep and every gutter, which is only two texels wide, as `MaskBaker` dilates its masks, so bilinear filtering and mips at an edge read the chart.

`TracedPage.Filled` marks every texel that holds light, and `Encode` writes those.
It casts irradiance to half floats through `Light`, which turns a value that isn't a number or is below 0 into 0, and holds one past 65,504 there.
So the light added up by the filter, or a page that skipped it, never reaches the file as infinity, which `writeBaked` would carry into the HDR target for bloom to spread.

### Running it in a job

A page's filter runs inside its `BakeJob`.
The step that reads the page's sums back reads them and fills the `FilterRun`'s staging on the thread pool.
The first step after that work is done records the upload, the filter and dilation passes and the copy back, and returns `AwaitGpu`.
The next step reads the filtered light from the staging, on the thread pool too.
A chunk then runs each transfer run through the same `FilterRun` the same way, one readback a run.
Probes aren't filtered: each is one point with its own many rays, with no neighbours in a texture to borrow from.

## Baking probes

A space's `BakeJob` bakes its light probes after the lightmap, with the same scene and lights, into the file's probe pages.
The settings are the space's own box and `ProbeSpacing` (`BakedSpace` from `view.Indirect.BakedLighting`), so `ProbeGrid` lays the baked probes out exactly as it would live probes in that box.
There are at most `BakeFiles.MaxSpaceProbes` (4,096); `Renderer.Baking.Bake` refuses a space with more before it starts.

The tiles are the live probes' own, but the pages keep a fixed layout of their own, `BakedProbeAtlas`: one 2D page each, 64 tiles across, probe i at column i % 64 and row i / 64.
The live atlases are five layers sized by `ProbeQuality`, so a bake can't share their layout, and `probes.glsl` reads both.

### Tracing the faces

`bake_probes.comp` traces what a live capture draws: each probe's six 16² cube faces.
Probes go in batches of 64 (`BakeGpu.ProbesPerBatch`), each a row of six faces in a 96 × 1024 `rgba32f` sum.
One pass sends four paths through every face texel, one through the centre of each quarter, with `pathFrom` from `bake_paths.glsl`.
So they meet the same first surfaces each pass, and the bounces after them differ.

The texel keeps radiance, the paths' mean light divided by π, and the mean distance to their first surfaces, negative when most of them saw a back face, as a live capture writes its alpha.
Each distance is clamped to twice the spacing first, as the fold clamps it.
So a path that met nothing never reaches the fold's sky mark: it already added the sky itself, and the fold mustn't add it again.
The last pass writes the mean, clamped to 65,000 to fit half floats, to an `rgba16f` copy of the faces.

A light is too small for a texel's paths to find, so its direct light is splatted.
Each pass picks one point on every light that isn't `Mixed` (`bakeLightReaching` in `bake_lights.glsl`, the light reaching a point before any cosine).
It finds the face texel that looks at it (`cubeFaceOf` in `cube_faces.glsl`), and that texel adds the light, shadowed by `transmission`, divided by the solid angle it covers.
A `Mixed` light's direct light is left out here as it is at a lightmap texel, since the frame draws it live; its light still arrives after a bounce through `pathFrom`.
`Baked` lights, emission and the sky count in full.

### Folding

The fold is the live one.
The baker keeps a `ProbeVolume` of its own at `ProbeQuality.Low`, made by `PreparedBakers.Prepare` (`BakeProbePass.EnsureVolume`).
For each group of up to `ProbeFaces.Slots` (8) probes, it copies their faces into the faces image, one slot each, and folds the group with one `ProbeVolumeTraces.RecordFold`.
`RecordStagingReadBack` then copies the staging slots to a host buffer.
So the tiles, borders, depth moments and inside marks come from `probe_fold.comp` itself, not a copy of it.

`BakeEncoding.WriteTile` writes each probe's float32 tiles into the pages as `Rgba16f`.
Irradiance (640²) gets alpha 1, and depth (1152²) is widened from two channels with blue and alpha 0, since the file has no two-channel format.
Tiles past the last probe stay black.
The volume's own atlases are never written.

A probe face texel sees one direction rather than a cosine-weighted hemisphere, and the fold averages about a thousand of them into each tile texel.
So probes take a sixteenth of the lightmap's passes: 4 at `Preview`, 64 at `Final`.
Passes are batched by the same 80 ms budget as the lightmap's.
Random numbers come from the probe, the texel, the quarter and the pass, so the same scene bakes the same probes.

### Reading baked probes

At runtime `softLight` in `lighting.frag` looks for soft light in this order:

1. A point inside a baked space whose bake is loaded reads the bake's probes (`bakedProbeIrradiance`).
2. Where no baked probe sees it, for example where every nearby one is inside a wall, the `view.Indirect.LightProbes` box (layer 4 of the live atlases).
3. The live cascades round the camera.
4. The environment.

A surface with a lightmap never gets here: its soft light is the lightmap's.

## Baking as a job

A bake runs as a `BakeJob` (`src/Rendition/Baking/BakeJob.cs`): a series of steps, each recording a slice of the work into a command buffer the caller submits.
That lets a bake run a few steps a frame in the background as well as all at once.

`BakeJobs.CreateSpaceJob` and `BakeJobs.CreateChunkJob` (`src/Rendition/BakeJobs.cs`) make one.
They do every check `Bake` and `BakeChunk` do, resolve the inputs, lay out the draws and take the lights, and copy the draws and lights into the job, but record nothing and never wait for the GPU.
Making the `Baker` and its probe volume does wait, so `PreparedBakers.Prepare` makes them, once, outside a frame; a `Create*Job` before it throws rather than wait.
The probe volume is the same size for every space, since a bake folds its probes a few at a time through its slots, so the one `Prepare` makes serves every bake.
A chunk has no probes, so `Prepare(probes: false)` makes only the `Baker`, and a chunk still bakes on a GPU the probe fold can't run on.

`Bake` and `BakeChunk` wait for the GPU, flush uploads, bake the sky and call `Prepare`.
Then they make the same job and step it to the end with `BakeJobs.RunToEnd`, one `SubmitAndWait` a step.
They size each step by a private 80 ms `BatchBudget` in `BakeJobs`: one pass first, then as many as fit 80 ms at the last step's rate, at most double, starting over at one after a step that traced nothing.
A background bake instead runs a few steps a frame.

### Steps

`Step(cmd, passes)` returns `Continue`, `AwaitGpu`, `AwaitCpu` or `Done`, and traces at most `passes` passes.
`AwaitCpu` means the step started work on the thread pool: turning a readback into arrays and filling the next upload, tens of megabytes for a large page.
Later steps return `AwaitCpu` and record nothing until that work is done.
The first step that finds it done records what follows on the caller's thread, and rethrows the work's exception, if any.
`CpuBusy` says whether the work still runs, and `WaitForCpu` waits for it, which `Bake` and `BakeChunk` do.

The steps, in order:

1. Texel setup. The job takes the baker's pages (`TexelPages.Claim`), builds a top-level structure from its draws and records texel setup against it (`BakeTracePass.BuildHeldScene`, `Baker.RecordTexels`).
2. For each page, its paths a slice of passes at a time. The first slice makes the region's sums, writes the page's trace set and clears the sums (`PageTrace`). The step that traces the last pass also copies the sums, positions and validity into a host-visible buffer (`BakeTracePass.RecordReadBack`) and returns `AwaitGpu`.
3. The next step frees the sum targets, creates the filter run (`Baker.CreateFilter`) and returns `AwaitCpu` while the thread pool reads that buffer (`SumsReadBack.Read`) and fills the filter's upload. The step that finds it done records the filter (`BakeFilter.Record`) and returns `AwaitGpu`.
4. The step after that reads the filtered page on the thread pool, and keeps it. A chunk's page then runs both halves of its transfer through the same filter run, each read back and the next filled on the thread pool (`BakeEncoding.TransferRun`, `BakeEncoding.ReadTransferRun`).
5. For a space, its probes, 64 at a time: a slice of the batch's passes at a time, cleared first. Then a step for each group of up to `ProbeFaces.Slots` probes folds them, copies their tiles back and returns `AwaitGpu`. The step after it writes those tiles into the atlases.
6. `Done` once nothing is left.

`ReadsBack` says whether the next step reads what the last one copied, so the caller must wait for that submit first.

The job keeps the stages in a table of steps over `BakeStage`, each step giving a `BakeStep`: what it asks of the caller and the stage after it.

- `BakeJobKit` holds what every step works with: the baker, the area and its layout, the pool, lights and held scene, and the work done.
- `BakePageSteps` runs the pages and keeps what they leave in `PageResults`.
- `BakeProbeSteps` runs the probes into `ProbeAtlases`.
- `BakeCpuWork` runs the thread pool's part.
- `BakeJobInfo` names what the job makes: its file, the area's name, its inputs and its settings.

`Finish` encodes and crops the pages, encodes a chunk's transfer, and makes the file's bytes.
It needs no GPU, so a background bake can call it off the render thread.
`Progress` goes from 0 to 1 by the texel and probe paths traced, and only reaches 1 at `Done`.

### Same file however it's sliced

The file is the same however the passes are sliced, so a job stepped one pass at a time matches `Bake` byte for byte (`BakeJobGpuTests`).
Each pass's random numbers come from its own number (`Pass` in the push constants), not from where a submit started.
The sums add up across submits in the same order.

### What a job owns

The job owns its descriptor pool (`BakeJobPools.Create`, with room for all of its sets), its lights buffer, its sums, its filter run, its probe targets and its readback buffers.
Its top-level structure is held through `RayTracing.TopLevel(cmd, instances, out release)`, so a `Render` between steps doesn't recycle it.
The baker's pages, probe volume and the top-level build's scratch are shared, so one job runs at a time.
A second job's setup throws `InvalidOperationException` until the first is disposed.
Dispose a job only once the GPU is done with its last step.
`Dispose` waits for the job's work on the thread pool, since that work reads the job's mapped buffers.

## Background bakes

With `Renderer.Baking.AutoBake` set, the renderer bakes the areas a frame names whose bake is missing or stale by itself.
It runs one `BakeJob` at a time, a step a frame, inside the frame's own command buffer.
Nothing waits for the GPU: the frames in `AutoBakeGpuTests` never move `GpuWaits.SubmitAndWaitCount`.

`BackgroundBakes` (`src/Rendition/BackgroundBakes.cs`) does the work.
Setting `AutoBake` stops the running job and calls `PreparedBakers.Prepare(probes: Spaces)`, which may wait the first time, so it is set outside a frame.
A device that can't trace skips both, and every frame then does nothing new.
A device that traces but can't bake (`Prepare` throws) reports it once to the console and bakes nothing until `AutoBake` is set again.

### Choosing what to bake

Each frame, after `FrameBakes.TryResolve`, `BackgroundBakes.Update` lists the frame's wants (`BakeWants`) and hands them to a `BakeQueue` (`src/Rendition/Baking/BakeQueue.cs`).
Nothing is wanted before `AnimatedLights.Settled`, since a light that moves may not have been seen moving yet.
The space is wanted when `AutoBake.Spaces` is set and the store has no fresh bake of its inputs (`IsFreshQuietly`, so a frame doesn't log).
A chunk is wanted the same way unless its fresh bake is `ChunkPending` or it owns no static draws.
`BakeQueue.Wants` decides both.

A fresh area is still wanted when `IBakeStore.SavedQuality` says its file was baked at a quality before the last in `AutoBake.Qualities`.
The saved quality and every one before it count as finished, so the next to start is the one after it, and a Preview saved before the game restarted still gets its Final.
A store that can't tell the quality (the default answers null) leaves a fresh area wanted only while this queue has finished some of its qualities but not all (`BakeQueue.Unfinished`).

The queue keeps one want per file, the copy nearest the camera.
It picks the area whose next quality comes first in `AutoBake.Qualities`, then the nearest by its box's middle, then by file name.
It remembers each finished file, inputs and quality, failures too, and never starts one again, so a saved file the store hasn't read yet doesn't loop.

A running job whose file a frame names with other inputs is stopped, and changing the scene again starts its bake over.
`BakeQueue.Named` is asked of every named area, wanted or not, so an old bake never overwrites a file that is already fresh.
The queue has already forgotten that job, and may start the next in the same frame, so the renderer retires it without telling the queue it stopped.
A job whose area the frame doesn't name carries on.
`BakeProgress` is null when no job runs and no area waits; while areas wait and none runs yet, it has an empty name.
The queue reuses its lists, so a frame with no wants allocates nothing.

### Slicing steps into frames

`BakeSlicer.RecordSlice` (`src/Rendition/BakeSlicer.cs`) runs after the chunk uploads are recorded and before the frame's top-level build.
It records one step between two timestamps of a `GpuTimer` of its own ("Background bake"), read back by `BakeSliceTimer.Measure` once the slot's fence has passed.
A trace step's passes start at one and become `clamp(budget / msPerPass, 1, 2 × last)` from each measurement.
The measurement comes two frames late, so the passes double about every other frame.
A step that traces nothing (setup, readbacks, filters, folds) starts the count over at one, and an epoch number stops a slice measured from before then from resizing the next stage.

A step that returns `AwaitGpu` holds the job until as many more frames as there are frames in flight have been submitted, since by then the fence of the frame that carried the step has passed and its readback has landed.
A step that returns `AwaitCpu` leaves the job to the thread pool, and each frame's step until that work is done records nothing and takes microseconds.
`BakeSlicer.StepAllocatedBytes` is what the last step allocated on the render thread, and `AutoBakeGpuTests` checks that no step of a large bake makes a page's arrays there.
It counts bytes, not time, since a busy computer can hold any step up.
Until a job's setup step has run, the baker's pages may still be held by the last job's file being made, so the slice waits for them.

The running job is one property of the slicer, `BakeSlicer.Running`, holding a `SteppingBake` (with the frame count an `AwaitGpu` waits for), a `FinishingBake`, or nothing.
Each carries the job with the area and quality it bakes.

### Finishing

At `Done` the job's `Finish` runs on the thread pool (`BakeFinisher`), since encoding the pages takes longer than a frame.
The job stays the running one meanwhile, as a `FinishingBake`, holding the baker's pages, so no other job sets up.
A later `Render` takes the bytes from a `ConcurrentQueue`, disposes the job, tells the queue, and calls `AutoBake.Done` on the render thread before it resolves the frame's bakes.
Nothing catches an exception from `Done`, so it passes out of `Render`.

### Stopping a job

A stopped job may have steps in frames still in flight, so it is disposed with the destroyed resources of the last submitted frame's slot.
A job that never stepped holds nothing the GPU reads and goes at once.
A job whose work on the thread pool still runs when its slot comes round is parked instead, and the first frame that draws baked lights after that work ends disposes it.
So `Render` never waits for it; `BackgroundBakes.DropAll` waits.

The job's held top-level structure points at bottom-level structures it doesn't own, so anything that frees one of those, or what they read, must stop it first.
Every such path goes through `BackgroundBakes.StopIfReads`: `DestroyMesh`, destroying a material or a texture, and `UpdateMaterial` when the change makes `ForgetMaterial` drop the material's structures.
Each stops the running job when its draws use the mesh or material, or a texture through the materials of its draws, and the queue starts the area again from the scene.
A job whose file is being made reads nothing on the GPU, so it is left to finish.
`AutoBakeGpuTests` turns a wall see-through and destroys a texture mid-bake and checks the job starts over.

`Bake`, `BakeChunk` and `Dispose` wait for the GPU, then drop every background bake, waiting for any file being made, since the whole bake needs the baker's pages.

### Not yet

- The filter and each probe fold run in one step each, so a page of more than about two million texels can take a frame past the budget.
- The readback arrays are new on each page, tens of megabytes on the large object heap for a large page. They are made on the thread pool, but a garbage collection they set off can still pause the render thread.
