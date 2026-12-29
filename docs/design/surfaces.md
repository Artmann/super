# Surface design

This page explains how Rendition draws what surfaces are made of: glass, skin, decals, particles, grass, custom shaders and the textures behind them.
It's for people working on the renderer and the cooker.

## Paint and glass

Clearcoat adds a second, very smooth reflection on top of a surface, like the lacquer on a car, and dims what's underneath by the light it reflects.
Its roughness and strength are fixed in `lighting.frag`, so the G-buffer stores only how much coat a surface has.

The G-buffer holds one surface per pixel, so glass can't go through it.
Glass is shaded as it's drawn, after lighting, and tests against the depth of the opaque scene without writing to it.
Its reflection comes from the reflection probes where they cover it and the studio elsewhere.
The reflection stays at full strength however clear the glass is, and only the glass's own colour is scaled by opacity.

`TransparentPass` draws glass and particles in one render pass, in the order `TransparentPlan` gives.
Glass is sorted furthest first by the middle of its bounds along the view, with runs of the already sorted particles between.
`OverGlass` particles are sorted after the rest and count as nearer than any glass, so they come in one run after it all.
Particles do their own depth test in their shader, so their pipeline keeps the depth attachment format but always passes the test (`CompareFunction.Always`, without writes).
Depth stays in `DepthReadOnlyOptimal` through each pass, both attached and sampled.
Between passes the GPU layer leaves it ready to sample, so later passes read it like any other texture.

Glass sees what's behind it through `GBuffer.SceneColor`, a copy of the HDR colour with up to 7 mips.
`MipDraws` copies HDR into the first mip with a draw and halves it down the rest, each mip drawn from the one before.
Frosted glass reads a blurrier mip, about 8 mips per unit of roughness.

The renderer pauses for a copy before the first glass that can use one.
It copies again before glass whose screen rectangle overlaps anything drawn since the last copy, so a pane sees the panes and dust behind it.
Rectangles come from the draw's bounding sphere, or the whole screen when that sphere reaches behind the eye.
After `TransparentPlan.MaxCopies` (4) copies, overlapping glass falls back to premultiplied blending without bending.
That fallback, and see-through ghosts, which never copy, set the push constant `tint.w` to 0.
Glass that sees the copy adds it, times what its coverage lets through, and writes alpha 1.

Bending is one refraction at the near surface, `refract(-v, n, 1/ior)`.
The bent ray is followed to the opaque surface behind or half a metre, whichever is nearer, then projected to the screen.
A lookup that would land on something in front of the glass uses the straight line instead.

Glass casts a dithered shadow.
`shadow.frag` drops a share of its texels from a 4x4 ordered pattern, as much as `(1 - opacity) * 0.75`.
The soft shadow filter and TAA average the pattern into a lighter shadow.

## Subsurface scattering

Skin, wax and jade follow Jimenez et al., "Separable Subsurface Scattering" (2015).
The lighting pass writes the diffuse light of subsurface pixels to a second target, `Scatter`, and leaves it out of the HDR colour.
Two passes of `sss_blur.frag` then spread it across the screen and down it.
The second pass adds the result onto the HDR colour with a premultiplied blend whose alpha is 0.
Specular light and glow stay sharp.

The G-buffer has no room for another channel, so a subsurface pixel puts its material index, plus 2, where clearcoat goes.
Clearcoat stays within 0 and 1 and foliage is negative, so the three can't be mistaken for one another.
Half floats hold whole numbers exactly up to 2048, beyond the 2040 materials.
The lighting pass and the blur bind the material table as set 2 to read the spread and transmission.
`Scatter` carries the index plus 1 in its alpha, and 0 for every other pixel.

Each blur tap is weighted by a Gaussian of the distance between the two points in the world, per colour channel, with a standard deviation of half the spread.
Using world distance rather than screen distance keeps the blur the same size at any range.
It also stops light bleeding across a silhouette to whatever is behind, so there is no halo.
The taps reach three standard deviations of the widest colour, at most 96 pixels.
They shift a little every frame, so anti-aliasing turns the gaps between them into smooth grain.

When no material has subsurface, both blur passes are skipped, and the blurred copy is only made by the first frame that lights such a material (`GBuffer.ScatterBlurred`).
`Scatter` has no image of its own: it is the first mip of `SceneColor`, which holds nothing until glass copies the lit picture over it.
With `RenderEffects.Subsurface` off, `writeSurface()` marks no surface and the blur is skipped, so the surface is lit as plain matte.

## Decals

A decal is a box that paints a surface onto whatever it overlaps.
`view.Effects.Decal` takes the box's matrix, a `Surface` made of textures and a `DecalBlend`.
Before anything is drawn it refuses a box that can't be inverted, a weight outside 0 to 1, a surface shader and a 257th decal.

`DecalMaterials` turns each surface into a material of its own once (colour, normal and surface textures, no flags) and hands the renderer `FrameView.Extras.Decals`.
It keeps those materials, with the frame each was last used, until content unloads.
Past `MaxDecalMaterials` (512, twice what a frame can use) it lets go of every one the current frame didn't use, so a new `Surface` value each frame can't fill the material slots.
`Renderer.Assets.DestroyMaterial` holds the slot until the frames in flight finish.

`DecalBatch.Pack` checks the decals again and packs each into a 160-byte `GpuDecal`: the box, its inverse, the four weights and the material index.
`DecalPass` keeps those in a vertex buffer the CPU writes for each frame in flight, read as per-instance attributes, so the frame group is unchanged.
It draws all of them in one draw of 36 vertices per instance, through the GPU layer.
`decal.vert` builds the cube from `gl_VertexIndex` and swaps two corners of every triangle when the box is mirrored, so its winding stays the same.

### Where decals draw

`DecalPass` runs right after `GBufferPass`, before ambient occlusion.
So AO, lighting, reflections and everything after see the decals as part of the surfaces.
Its pipeline culls front faces and has no depth attachment, so a box draws its back faces even with the camera inside it.
Nothing in front of a decal needs testing: it lands on whatever the depth buffer holds, which is the nearest surface.

`decal.glsl` reads the depth and rebuilds the world position from `inverseViewProjection`.
It takes that position into the box with the inverse, and discards it outside the box or at the far plane.
A pixel at the far plane has no finite position, so it is moved just outside the box first, before its neighbours' derivatives can pick up an infinity from it.
The UV is the box's local x and -z, mapped from -0.5..0.5 to 0..1.
Its derivatives are taken before any discard and clamped to four times what a flat surface at that depth would give, so the mip doesn't jump to the smallest at a depth edge.
They're also scaled by the frame's mip bias, so render scale and TAA sharpen decals as they do the rest.

A decal fades where the surface under it turns away from the box's +Y, with a smoothstep from `AngleFade` up to halfway to 1.
It also fades over the last fifth of its depth either way, so a box that pokes through a corner doesn't end in a hard line.
Its strength is the material's opacity (base colour alpha times the surface texture's alpha) times that fade.
Base colour is alpha-blended into RT0 by that strength times `Color`, with metallic left alone.

### Blending normals

RT1 is written whole, without blending, while RT0 blends.
That needs the device feature `independentBlend`, which `VulkanDevice.RequireFeatures` checks before the device is made and names when it's missing.

A normal can't be blended as a colour.
The decal's normal map is laid over the normal underneath with reoriented normal mapping (RNM), so the brick's bumps show through the damp.
The pass must read the normal it writes, and a colour attachment can't be sampled while it's drawn to.
So `OpaqueStage.RecordDecals` copies RT1 into `GBuffer.NormalCopy` with `CommandList.Copy` first, and the shader reads the copy.
The copy is skipped when a frame has no decals.
It is also skipped when no decal of the frame has a `Normal` or `Roughness` weight above 0 (`DecalPass.ColorOnly`).
Those frames draw with `decal_color.frag`, which has no normal output, so the pass leaves RT1 out of its targets and reads it directly for the angle fade.
Both shaders are `decal.glsl`, which `decal_color.frag` includes with `DECAL_COLOR_ONLY` defined, as a specialization constant can't take an output away.
One decal that changes the normals puts the whole frame back on the copy, since decals draw in one pass in their order.

The RNM runs in the box's frame, set up the way a mesh's is.
The tangent is the box's +X (the way u rises), the bitangent its +Z (the way v falls), and the normal its +Y.
The bitangent comes from the box's own Z rather than a cross product, so a mirrored box still reads its normal map the right way up.
The result is mixed in by strength times `Normal`, roughness by strength times `Roughness`, and RT1's w is copied through.

### Switches

`RenderEffects.Decals` (bit 14) works on the CPU and has no shader flag.
With it off, `DecalMaterials` hands over no decals and the renderer packs none, so the copy and the pass are both skipped.
With `RenderEffects.Materials` off, the decal shaders discard every pixel, so the plain clay stays plain.

Neither reflection probe captures nor light probe updates draw decals.
So a decal shows in no reflection probe and doesn't tint the bounced light.
A picture camera's picture takes them, through a `DecalReads` of its own.

### Not yet

- Decals that overlap don't stack their normals and roughness. Each reads the same copy of the G-buffer's normals, so the later one replaces the earlier one where both draw. Their colours do stack.
- Metallic and emissive aren't blended, so a decal can't make a surface metal or make it glow.
- Detail textures, height maps and world variation on the decal's surface are ignored.
- The angle fade uses the bumpy G-buffer normal, so a strongly bumped surface fades in specks near the limit.
- `NormalCopy` costs a full scene-size RGBA16F image, kept even in frames with no decals.
- The pass has no GPU timer mark of its own. It's recorded before the G-buffer's mark, so the profiler counts its time toward the G-buffer.

## Particles

A `Particle` is a plain struct the renderer draws as a camera-facing square.
It holds a middle, a width, a linear colour and opacity, a turn, a variant that picks its lumpy outline, and a glow (its own light as a share of its colour).
It can also carry a sprite (`SpriteIndex`, 0 for the default puff, with `SpriteUv`, `SpriteFlags` and `SpriteGeneration`), a `Stretch` along its velocity, and a `Facing` for one that lies flat.
`SpriteFlags` are `Particle.Unlit`, `Additive`, `Flat`, `Sharp`, `OnTop` and `OverGlass`, and both particle shaders test the same bits. Only the sort reads `OverGlass`.

`FrameView.Extras.Particles` hands the renderer up to `Particle.MaxPerFrame` (32,768) a frame, and drops the rest.
Simulated particles don't count against that: they live on the GPU, in a buffer of their own (see [Simulated particles](#simulated-particles)).
`ParticlePass` sorts them furthest first along the view direction on the CPU, `OverGlass` ones after the rest, into the frame's own vertex buffer in `FrameBuffers`.
Each view sorts them for its own camera, in a `ParticleView` of its own.
Its buffers and scratch arrays start small and only grow, so a steady frame allocates nothing.
Each particle is one instance of a six-vertex square.
With `RenderEffects.Particles` off, `Upload` gets an empty span, so none is drawn.

Particles are drawn after lighting, sorted together with glass (see [Paint and glass](#paint-and-glass)).
So glass covers dust behind it and dust covers glass behind it.
The pipeline doesn't depth test them.
Instead the fragment shader reads the depth buffer and thins a puff over half its width as it nears the surface behind.
That way dust melts into the ground instead of showing a hard line where it crosses it.
It also thins puffs the camera is about to pass through.
A `Sharp` particle is cut where it goes behind the surface instead of thinning towards it, and an `OnTop` one skips the depth read.
A `Flat` one is built in the vertex shader on the world's x and -z axes instead of the camera's, turned by the particle's `Facing`, and lit as a surface facing that way.
`Facing` is a quaternion, and all zero turns nothing, so a default particle lies level.
An emitter fills it with the turn of the transform it's drawn with, without the size.
The pipeline culls back faces, so it isn't drawn from behind.
It lies on what's behind it, so it is hidden only where the surface is nearer by more than 2 cm plus 0.2% of the distance, which keeps the depth buffer's rounding from eating it.

Lighting is cheap but matches the scene.
Each corner of the square looks up the shadow map in the vertex shader, five filtered taps, so a puff is shaded where a tree's shadow falls on it without any per-pixel shadow cost.
The fragment shader lights a pseudo-sphere normal, bent toward the camera, with the sky's irradiance and wrapped sunlight.
So a puff is brighter on its sunny side but never dark like a solid ball.
Point and spot lights from the pixel's cluster are wrapped the same way, with no shadows.
A glowing puff adds its colour times its glow, which can go past 1 for bloom.
Fog, haze and the underwater fade are the same as for surfaces.
Colour is premultiplied.

### Emitters

On the Super side, a `ParticleEmitter` is an immutable list of nodes.
It's built like a Unity or Unreal particle graph, but it's always a chain, never a graph with branches.

The calls that add nodes are extension methods grouped by stage:

- `ParticleSpawning` sets the birth time and spawn shape. An emitter keeps one of each in its `ParticleSettings`, with the count, lifetime and seed.
- `ParticleMotion` adds speeds, forces and motions.
- `ParticleLooks` adds looks.
- `ParticleChecks` holds the range checks they share.

`ParticleStages` sorts the nodes into stages, and every particle runs through them in a fixed order.
That order is birth time, spawn shape, start speeds (summed), forces, motions (in turn), then looks (in turn, multiplying from one metre, white and solid).

Every node must be a closed-form function of the particle's age, because nothing is stepped or kept between frames.
That's why forces can't be arbitrary.
Drag, gravity and wind fold into one drag `k` and one steady pull `g`, with wind adding `k` times its speed.
Travel is then `v(1 - e^-kt)/k`, and the pull adds `g(t - that)/k`.
A new force has to fit that form; anything else goes in as a motion node that moves the finished position.
A spread on a pull only scales `g` for each particle, so it still fits.

A floor (`Bounce`) is the one thing that isn't closed form, and it still keeps nothing between frames.
A flight that falls is under the floor from the moment it lands, so `ParticleStages.Bounced` finds that moment by halving the time 24 times.
From there a new flight starts with the speed at landing turned back up, less the bounce and friction, and the rest of the age is spent on it.
It repeats for up to eight bounces, and a particle leaving the floor slower than 5 cm a second slides instead.
A slide is closed form too: the friction times the pull down slows it evenly, so it goes `vt - at²/2` and stops after `v/a`.
The floor's height is taken from the call's transform, not the emitter's offset, so an effect has one ground.
A start under the floor is lifted onto it, and the finished position is held above it after the motions.

Randomness comes from an integer hash.
The key and the emitter's place in its `ParticleEffect` make a seed, mixed with the emitter's own `Seed` and the particle's number.
Each node rolls its own dice, salted by its place in the list, so adding a node doesn't change what the nodes before it roll.

An effect is a list of emitters, each with a delay and an offset; the delay is taken off the age.
Spawn shapes, speeds and offsets go through the call's transform.
The from/to call stretches only the x of shapes and offsets, so speeds keep their size.
A `ParticlePlacement` carries the transform, offset and stretch to each emitter, with the middle and upright axis that motions turn round.
Gravity, wind, sizes and colours stay in the world.
An emitter drawn alone turns into an effect once and keeps it, so a frame allocates nothing.
A count range (`WithCount(from, to)`) rolls the number once from the emitter's seed, so a key always gets the same number.
`FromTriangles` keeps the running total of the triangles' areas and finds a roll's triangle by binary search.

`EffectFile` reads an effect from a data file for `Content.Effect`.
It has no list of nodes of its own: it finds the public methods that return a `ParticleEmitter`, on the emitter and on the static classes of nodes, and keeps those whose parameters a file can write (numbers, bools, strings, enums, `Vector3`, `ModelRef`).
A key calls the first overload its values fit, with the method's defaults for the arguments left off, so a new node is in files the day it's written.
Mistakes are gathered for the whole file and thrown as one `ContentException`, each naming the file, the emitter and the key.

### Simulated particles

An emitter with `Simulated()` is stepped on the GPU instead, the way Unreal's Niagara keeps its particles, so it can hold far more of them and, later, forces and collisions that aren't closed form.
The CPU side stays the same chain of nodes.
`ParticleCompiler` turns each simulated emitter into a `ParticleProgram`: its spawn, update and write ops (`ParticleOpCode`, 48 bytes each), the tables they point into for stops, curves and triangles, and its birth (burst, over, pulses or rate).
A program is made once per emitter and cached.
A count range has no op yet and throws when compiled.
`FrameView.Extras` carries a `SimulatedParticleDraw` per drawn simulated emitter: its key, program, transform, age and seed.
The compiled program names its sprite's texture by its place in the content, as a CPU particle does.
Before the frame goes to the renderer, `SimulatedSprites` swaps in a copy of the program, and of each program its hits and deaths start, with the texture's slot on the GPU instead.
It keeps the copy for as long as the slots stay the same, because `ParticlePools` knows a pool by its program, and a new copy each frame would empty the pool.
It also knows the copies it made, so a frame drawn twice from the same list, as a screenshot settling does, isn't swapped a second time.

`ParticlePools` keeps one pool for each key drawn, a run of slots in one buffer of `Particle.MaxSimulated` (262,144) states of 64 bytes.
The pools' buffers take about 50 MB, so `SimulatedParticles` makes them on the first frame that draws a simulated emitter.
`PoolRanges` hands out the runs first-fit and merges them back when freed.
A pool's slots are the emitter's count, and birth number n goes to slot n mod the count, only when that slot is free, so a full pool drops new births.
A pool not drawn in a frame, or drawn past its end, is freed when the frame ends.
A pool that's new or starting again clears its run in its first step, so whatever was left there is gone.
One that doesn't fit gets no work that frame and asks again next frame.
Keys needn't be unique, so the n-th draw of a key in a frame gets the key mixed with n, and keeps its pool as long as the draws come in the same order.

A pool's states sit on its tick from age 0, so the same ages give the same steps whatever the frame rate.
Each frame `ParticlePools` steps a pool on its tick until its last state is past the age, then draws it blended that far from the state before.
A new pool, or one drawn at a smaller age than before, starts one lifetime back (`Lifetime × (1 + LifetimeSpread)`), since anything born earlier is gone by then.
That warms it up, so an emitter is already going the first time it's seen.
An age more than a lifetime past the last state starts it again too, since stepping there would give the same particles in more steps, and steps longer than a lifetime would let their births die inside them.
A pool takes at most `MaxStepsPerFrame` (240) steps in a frame. A longer gap is crossed in longer steps, every birth still in.

An emitter with `OnHit` or `OnDeath` lists the emitters they start in `ParticleProgram.Children`, compiled like any other.
`ParticlePools` gives each drawn pool a child pool for each, keyed by the parent's key mixed with the child's place, so a family is freed together.
A child pool runs the parent's steps with no births of its own, its generation one more than its parent's, and shares its parent's transform and blend.
It starts again whenever its parent does.
An emitter's `Duration` adds the longest lifetime chain of the emitters its events start, so a burst is drawn until its children have gone too.

A child pool's events sit at the start of its run in a buffer of 16 bytes a slot: a header with how many came this frame and the birth cursor, then one record per event with its place and its seconds into the frame, so a pool of n slots takes n − 1 events.
`particle_step.comp` is dispatched once per generation, so a parent has stepped, and written its events with `atomicAdd`, before its children read them.
A child spawns each event's particles in the slots after its cursor, placed at the event and aged minus its seconds into the frame, so they wait out the time before it.
A last settle dispatch moves each child's cursor on and empties its header for the next frame.
The header of a pool that starts again is cleared with `ClearBuffer` before the first dispatch.
Which event takes which slot depends on the order of the `atomicAdd`s, so children aren't the same from run to run.

Curl noise, attraction and vortices change with where a particle is, so they can't be stepped in closed form: they push it as they are at the start of each step, and a vortex turns it round its axis after.
A floor keeps it out at the end of the step, and counts as a hit only when it came down from above, faster than it would rest.

`Collide` runs into the scene the way Niagara's depth buffer collision does.
`BlendStage.WriteTargets` hands `SimulatedParticles.SetScene` the GBuffer's depth and normal images, and each frame writes the view's matrix, its inverse and the switch into a small buffer per frame slot.
With no scene given, a 1×1 depth of 0, the sky, stands in, so the step's bindings are always whole.
`particleScene` in `particle_step.comp` projects where the particle ends the step, reads the depth and the octahedral normal at that pixel, and unprojects the surface point.
Ending behind that surface, it's pushed back onto it, unless it's deeper than 10 cm plus how far it moved this step: then it's taken to be behind something nearer the camera, and flies on.
It's a hit when it started the step in front of the surface and is moving into it faster than it would rest, as on the floor.
Stick sets the particle's stuck flag and zeroes its speed, and Die sets its lifetime to its age, so the next step lets it go and `OnDeath` fires as for any death.
The groups are made again when a slot's buffers grow or the scene's images change, counted rather than compared by id, since a remade buffer can take the id of the one it replaced.

`SimulatedParticles` records four compute passes, each with a workgroup row per pool and a thread per slot:

- `particle_step.comp` runs a pool's steps. Each step flies the live particles on, lets the ones past their lifetime go, then spawns the step's births and flies each on from its own birth to the end of the step.
- `particle_gather.comp` gives each live particle a sort key with its depth along the view, its birth number and its slot, and counts it into the pool's indirect draw.
- `particle_sort.comp` is a bitonic sort over the pool's keys, a power of two of them. The furthest come first, and at the same depth the earliest born, so the order never depends on which thread gathered first.
  It works in blocks of 1,024 keys held in 16 KB of shared memory by 256 threads, inside WebGPU's limits: one dispatch sorts every block, and each bigger merge runs one global compare and swap per distance down to 1,024, then finishes in the blocks.
  A pool of 131,072 keys takes 36 dispatches instead of 153, which took the Forge's 100,000 raindrops from about 17 ms to about 1 ms.
  The pass sets `POOL_LOCAL_SIZE` before including `particle_pool.glsl` to get its 256 threads.
  A workgroup past a pool's last key leaves before the first barrier on the desktop.
  On the web it stays and sorts empty keys, since WGSL can't tell that the whole workgroup leaves together and refuses a barrier after such a way out.
- `particle_write.comp` writes the sorted particles as `Particle` instances at the start of the pool's run, moved, coloured and given their sprite from their age by the write ops.
  For a ribbon (`Particle.Ribbon` in its sprite flags) it also looks at the slot before, where births go round the pool in order, and when that particle is alive and was born just before, puts the way to it in `Stretch` and its size and opacity in `Facing`'s X and Y.
  `particle.vert` draws the strip between the two ends facing the camera.
  A pool drawn as models (`Particle.Model`) skips the gather, the sort and the instances: each slot writes a placing at its own index in `SimulatedParticles.Placings`, the particle's matrix turned by its rotation about an axis rolled from its birth and scaled by its size, or all zeros when the slot holds no particle drawn.
  `Record` adds no `PoolDraw` for such a pool, and `ParticlePlacings` adds a `PlacedDraw` for each part of its model to the next frame's placed draws, over the pool's slots, so the copies are culled, simplified and lit as placed copies are, a frame late.
  Since a slot keeps its index, the copies' motion vectors come from the placings kept the frame before.

The ops in `particle_ops.glsl` match `ParticleStages` on the CPU.
Forces are stepped in closed form, so steps of any length add up to the same flight, and motions and looks are worked out from the age alone, so they never drift.
`particle_dice.glsl` has the same bits as `ParticleHash` and `ParticleDice`, so a simulated particle rolls the same numbers as it would on the CPU.
Pulses number their particles round the pulses, as the CPU does.
The GPU's float maths can differ between vendors, so a replay is only exact on the same machine.

Each pool is drawn with `DrawIndirect` from its own instances, after the stateless particles' pipeline state.
`TransparentPlan` sorts a pool among the glass and the stateless particles as a whole, by its emitter's middle.
Its particles aren't known on the CPU, so for glass copies it counts as the whole screen, and an `OverGlass` pool draws last.

## Grass

Grass is grown on the GPU every frame from the ground it stands on.
The technique follows the usual GPU grass recipe, for which Ghost of Tsushima's talk is the best reference.
A compute pass scatters blades into a buffer, and indirect draws, one for each level of detail, draw them.

`FrameView.Extras.Grass` holds a `GrassDraw` for each ground draw: the `DrawItem` it grows on, its `GrassSettings` and an optional `GrassDensity` map.
`GrassStage` owns everything else:

- `GrassPlan` is the CPU side.
- `GrassPipelines` holds the pipelines and the layout of the grass's group.
- `GrassTargets` holds the buffers, the ground map and each slot's bind group, made the first frame with grass.

Nothing about a blade is kept from frame to frame.
Every blade comes from a hash of its point on a lattice fixed to the world, so each frame grows the same blades and they never crawl as the camera moves.

### Each frame

Each frame has three steps, recorded between the sky and the shadow maps, under the "Grass scatter" GPU timer.

First, `Prepare` runs on the CPU.
It checks every draw and gives each different look a kind, at most `GrassField.MaxKinds` (8); a ninth throws.
It then plans the squares of the lattice the camera sees.
`GrassField.Plan` walks the 4-metre squares inside the last ring and keeps the finest level each square's nearest point is inside.
It culls each square against the camera's five planes, taken as tall as the last ring round the camera's height and grown by 2 metres for a blade's reach, since the ground's height isn't known on the CPU.
At most `GrassField.MaxTiles` (16,384) squares are kept, row by row, and any past that are left bare.

Second, the ground map.
Each ground draw's mesh is drawn from straight above into a 1024² depth target and a 1024² RGBA8 target.
They cover the last ring plus a square, centred on the camera and snapped to whole texels so the heights don't shimmer as it moves.
Depth is the height, with 0 meaning no ground, and the greater test keeps the highest surface.
The colour's red is how thick the grass stands there, from the draw's `GrassSettings.Density` times its density map (bare outside the map), and green is its kind.
Where two grounds overlap, the higher one's look wins.
Both faces draw, so a mesh wound either way counts.

Third, `grass_scatter.comp` runs one workgroup per square.
Each of the square's 32² points of the finest lattice keeps a blade only if its level is at least the square's level.
Level L holds every 2^L-th point along both axes, so each ring keeps a quarter of the blades of the one inside it.
A kept point is jittered within its own cell of its level, so a far blade doesn't move when the finer ones fade in round it.
The shader reads the ground's height and density bilinearly, so the density's edges are slopes the blades' thresholds fray, rather than steps a texel wide.
It reads the kind from the nearest texel, and drops the point where any texel has no ground.

### Clumps and density

The density is scaled by 0.75 to 1.2 by smooth noise six clumps across, so a field's edge wanders.
Each blade finds its clump as the nearest of the Voronoi middles scattered one per `ClumpSize` cell, and takes its lean, height and shade from the clump's shared hash.

`bladeStands` decides whether the blade grows.
Where the density is 0.8 or more, each blade's own hash is compared with it.
As the density falls toward 0.2, the comparison blends to the blade's squared distance from its clump's middle (over `GRASS_CLUMP_DISC`, the disc a clump covers).
So thin grass keeps the blades near each clump's middle and grows in tufts, with about the same share standing either way.
A tuft's blades are tallest in its middle and splay out from it.

Blades shrink away over the last 30% of their ring (`GrassField.FadeShare`).
They widen by 2 to the power of the summed fades of the rings they're past, so the width grows smoothly rather than stepping at each ring.
They never grow wider than half their height, which keeps a short, fading blade from lying as a wide flake that catches the light.
A last sphere test against the planes drops blades out of view.

### Levels of detail

Blades that survive are sorted into three details by their distance across the ground:

- In full inside `GrassField.FullDetailShare` (three quarters) of the first ring.
- With two rows out to the second ring.
- As one triangle past it.

The distances are `GrassField.DetailDistances`, in the `details` uniform.
Each detail has its own region of the blades buffer (`GrassField.DetailBlades`: 32,768, 131,072 and 131,072, starting at `DetailStart`, in the `regions` uniform) and its own 16 bytes of indirect args.
A blade is appended with an atomic on its detail's count; past the region's room the add is undone and the blade dropped.
`GrassStage.RecordBlades` makes one indirect draw per detail, passing the detail in the push constants so `grass.vert` reads its region and its vertex count.

### Blade shape

Each blade is 48 bytes: root and height, the way it faces with its width and bend, the way out from its clump's middle, its tint and its kind.
The tint is `packUnorm4x8` of four values:

- Brightness, from the clump, the blade and the patch noise.
- Yellowing, from noise three clumps across and the clump.
- Dryness, from thin grass.
- The density round it.

`grass.glsl` turns a blade in full into seven points, two at each of three rows and the tip, drawn as five triangles from 15 vertices with no vertex buffer.
With two rows it is five points and three triangles from 9 vertices, and with one, a single triangle (`grassRows`).

The spine is a quadratic curve from the root, up, to a tip bent over by `Bend` and swayed by the same wind noise `wind.glsl` gives meshes.
It's kept to the blade's length, so the wind bends the blade rather than stretching it.
Seen edge on, the ribbon turns toward the camera and widens by up to 30%, so it never thins to nothing.
Further off it turns fully, since a far blade stands for the ground round it.
Its normal is rounded across it and leans out from the clump's middle, so a clump shades as one tuft.
Further off the normal leans further up, so far blades shade like a lawn rather than glinting one by one.
`grass.vert` works out the blade at this frame's time and at last frame's for the motion vectors, so anti-aliasing keeps swaying grass steady.

### Shading and shadows

`grass.frag` writes the G-buffer as surfaces do.
The colour runs from `BaseColor` at the root to `TipColor` at the tip, yellowed, faded toward straw by dryness and scaled by the tint's brightness, with the top quarter brightened.
The root's colour is darkened by up to `GRASS_ROOT_DARK`, and its occlusion lowered where the blades round it stand thick.

The translucency goes, negated, into the clearcoat channel through the same `foliageChannel` foliage uses, from `gbuffer_marks.glsl`.
So the lighting lets a low sun behind the grass shine through it.
For foliage, `shade()` in `lighting_shade.glsl` adds a forward-scattering term: `FOLIAGE_SCATTER` times the view's alignment with the sun to the power `FOLIAGE_SCATTER_POWER`.
That makes leaves and blades seen against a low sun glow most.

The blades draw two-sided, in a pass of their own over the G-buffer right after its own draws, loading what they left, so the ground is already in the depth buffer.
The GPU timer calls that pass "Grass blades".
After the sun's cascades are drawn, `SunShadows.Finish` draws the blades of the two nearer details over cascades 0 and 1 (`GrassStage.ShadowDetails` and `ShadowCascades`).
That's one pass per cascade, loading what the casters left, timed as "Grass shadows".
Further cascades and the one-triangle blades cast no shadow, as it would be under a texel.
Only blades in the camera's view were scattered, so a blade just off screen casts no shadow.

### Buffers and the GPU layer

The descriptor set holds the uniforms, the planned squares, the blades, the indirect args and the two ground maps, written through `Descriptors`.
The uniforms and squares sit in one buffer the CPU writes per frame in flight.
The blades and args are one device buffer shared by the frames.

`Record` resets the args by copying them from `ArgsStart`, a small buffer holding each detail's vertex count and no instances, since WebGPU can't write a buffer from inside a command encoder.
The copy waits for last frame's indirect draws, and this frame's draws wait on the scatter's dispatch, so the grass places no barriers of its own.

The grass draws through the GPU layer.
`GrassPipelines` makes its three draw pipelines through the layer, with the frame's group and the materials' layout adopted, and the grass's own group layout made by the layer.
It makes the scatter a `ComputePass` with the same.
Each ring slot has a bind group of its own, made from that layout once the ground map is made.
Every grass pipeline sets groups 0 to 2 itself, since its constants differ from the scene's, and Vulkan won't keep sets bound across layouts that differ.
`GrassTargets` makes the blades, the args, `ArgsStart` and the two ground maps through the layer, which moves the maps in and out of their passes and leaves them ready to sample.
The ground map is a pass with both maps cleared first.

### Settings

With `RenderEffects.Grass` off, or no grass in the frame, `Active` is false and every step and draw returns at once, so a frame without grass costs nothing.
`RenderSettings.GrassDetail`, from `MinGrassDetail` (0.25) to `MaxGrassDetail` (2), scales `GrassField.BaseRadii` (16, 36, 80 and 160 metres) and with them the detail distances.

On the Super side, a `Grass` component reaches the view through `WorldFrame` as `ModelOptions.Grass`.
`DressedDraws` makes a `GrassDraw` for each shown part of the model, with its `GrassMap`'s texture looked up on the GPU, and `FrameMaker` leaves them out when the switch is off.
The frame's buffers are reused, so grass allocates nothing per frame.

## Custom shaders

A surface shader is a game's own fragment shader for the G-buffer pass.
It decides what a surface is made of (colour, metalness, roughness, normal, glow), and lighting, shadows and post-processing treat the result like any other surface.
A shader can't change how light behaves, which keeps every material consistent and keeps the benefits of deferred rendering.

```glsl
#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"

void main() {
    Surface surface = materialSurface();
    surface.emissive += materials[draw.material].shaderParameters[0].rgb * sin(frame.time);
    writeSurface(surface);
}
```

`materialSurface()` gives the surface the material's textures and values describe, so a shader only changes what it cares about.
A shader can also read `inUv`, `inPosition` and `frame`.

`surface.glsl` holds `materialSurface()` and `writeSurface()`, and includes the rest, so a shader only ever includes it:

- `surface_layers.glsl`: world variation, and the wear and dirt from a material's baked masks.
- `surface_puddles.glsl`: the frame's puddles and their ripples.
- `surface_parallax.glsl`: parallax through a height map.
- `surface_light.glsl`: what a shader can ask of the lighting, such as `lightSurfaceAt` and `takeDaylight`.
- `surface_baked.glsl`: the baked light and shadow mask a lightmapped or chunked surface writes.

Each material carries:

- Eight `vec4`s in `shaderParameters`.
- Four textures, read with `shaderTexture(slot, uv)`.
- Four texture arrays, read with `shaderLayer(slot, uv, layer)`, where a fractional layer blends two layers.

Unset slots read white.
A texture array comes from `Renderer.Assets.CreateTextureArray`, which stacks same-sized images with the same mip count.
Terrain uses this: one array of ground colours, one of their normal maps, a splat texture in a slot and thresholds in the parameters, as `examples/Terrain/Shaders/terrain.frag` shows.

A game compiles the shader with `glslc`, with `src/Rendition/Shaders` on the include path.
Importing `src/Shaders.targets` does the compiling.
The game passes the result to `Renderer.Assets.CreateSurfaceShader`, then sets `Material.Custom.Shader`.
`src/Rendition.Sample/Shaders/glow_bands.frag` is a working example, shown by `--glow`.

Each shader adds a pair of pipelines to the G-buffer pass, built while loading.
Picking one in `Render` is an array lookup, so it allocates nothing.

A shader that includes `channels.glsl` reads a generated mesh's channels at input locations 11 to 14.
`ShaderLayout.HighestInput` finds that in the SPIR-V, and its pipelines are built with `gbuffer_channels.vert` and `SceneDraws.ChannelVertices` instead.
That vertex shader is `gbuffer.vert` with `SURFACE_CHANNELS` defined: both include `gbuffer_vertex.glsl`, so positions match the depth-only pass to the bit.
The channels are a second vertex buffer of 64 bytes a vertex, `Mesh.ChannelBuffer`, bound at slot 1 whenever a mesh that has one is bound.
They stay out of `Vertex`, so meshes without them, shadows and ray tracing pay nothing.
Only meshes drawn with such a shader need them, which `ItemUploads` checks through `SurfaceShaderHandle.ReadsChannels`.
On the web, the four outputs bring the scene's inter-stage variables to 15 of WebGPU's default 16.

A shader's vertex part, `name.surface.vert`, includes `surface_vertex.glsl` and defines `vertexOffset`.
That include pulls in the engine's own vertex shader, `gbuffer_vertex.glsl` or with `SURFACE_SHADOW` `shadow_vertex.glsl`, which calls the function after skinning, placing and wind, so a moved caster and its surface share one source.
The build compiles it three times (plain, channels, shadow), and `SurfaceVertexCode` carries the three.
The G-buffer pass makes its pipelines with them, and the shadow pass numbers its casters' pipelines as the G-buffer numbers shaders, repeating the standard pair for shaders without a vertex part.
It only picks by number for materials that move (`MaterialFacts.Moves`), since glass numbers its shaders in another table.
A moving material is left out of depth-first drawing, whose depth pipelines are shared, and its casters redraw their shadow tiles every frame.
A frame can hold a shader still (`FrameShaderInputs.Still`, from `ViewShaderInputs.Still`): `MovingShaders` then counts its materials as not moving, so `ShadowTileCache` hashes their casters and keeps their tiles.
The tile is drawn with the vertex part as before, once when the shader stops, since a tile with a moving caster is never remembered.
The bindless set is visible to the vertex stage so the function can read its material.
The shadow variant's vertex attributes are read from its SPIR-V, as the compiler drops the ones the function leaves unused.
`src/Rendition.Sample/Shaders/wave.surface.vert` is a working example, shown by `--wave 0.25`.
A vertex part that defines `SURFACE_VERTEX_UVS` also defines `vertexUvs`, which both vertex shaders call after the move to set `outUv` and, in the G-buffer's, `outUv2`.
A glass shader's vertex part goes to `TransparentPass.AddShader`, which builds its pipeline with it in place of `gbuffer.vert`.
Its handle doesn't say it moves (`SurfaceShaderHandle.MovesVertices`), so the shadow pass, which numbers only the solid shaders, draws its caster unmoved.

A shader the game lists as a `SurfaceMirror` is built once more with `SURFACE_MIRROR`, as `name.mirror.frag`, and `ItemReads.LoadMirrorPart` reads it beside the shader.
Under the define `surface.glsl` writes two outputs, the colour lit by `mirror_light.glsl` and the height over the plane, as `mirror.frag` does, and keeps the G-buffer's outputs as plain variables, so a shader that writes them still builds.
`MirrorPipeline` numbers its pipelines as the G-buffer numbers shaders, repeating `mirror.frag`'s for shaders without a mirror part, so a material picks its own through `SceneDraws.Record`.
A mirror part draws with `mirror_surface.vert`, `gbuffer_vertex.glsl` with `SURFACE_MIRROR`, which places it with `frame.mirrorViewProjection` and hands the surface shader every input the G-buffer's vertex shader does.
`MaterialAssets.CreateShader` makes the mirror's pipelines before the G-buffer's and adds them after, as it does the shadow casters', so a part that can't be built grows no list.
Live shader reload builds the part again with its shader: a `mirrors=` line of the `.sources` file names the mirrored shaders.
A shader with a vertex part can't have one, since its vertex code places it with the camera's own view-projection.

A shader the game lists as a `SurfaceShadow` is built once more with `SURFACE_SHADOW`, as `name.shadow.frag`, and `ItemReads.LoadShadowPart` reads it beside the shader.
Under the define `surface.glsl` has no outputs: the G-buffer's are plain variables, `writeSurface` only applies the draw's distance fade, and `frameNoise` is `shadow.frag`'s fixed pattern, so a dithered edge doesn't crawl in a cached tile.
`CasterShaders.Make` gives such a shader one set of pipelines, used for its materials with and without cut-outs, since the code decides every pixel.
They draw with `shadow_surface.vert`, or `shadow_surface_channels.vert` when the part reads channels: `gbuffer_vertex.glsl` with `SURFACE_CASTER`, which places the vertex with the light's matrix, picked by `draw.cascade` as `shadow.vert` picks it, and hands over every input the G-buffer's vertex shader does.
The handle says so (`SurfaceShaderHandle.CutsShadows`) and `MaterialFacts.CutsShadows` carries it to `SceneDraws.PipelineFor`, which otherwise gives the shadow maps a shader's own pipelines only when it moves its vertices.
Unlike a moving shader, a cut one keeps its own pipelines in a pass drawn at rest, such as the probes' sun shadow.
`MovingShaders` counts it as moving, so a cached tile with such a caster is drawn every frame unless the game holds the shader still: `MaterialFacts.ShadowShape` doesn't cover the parameters the holes may depend on.
A shader with a vertex part can't have one, since `name.surface.shadow.vert` hands the fragment stage only what `shadow.frag` reads, and neither can a transparent shader; `MaterialAssets.MakeShader` and `CasterShaders.Make` throw.
The `.sources` file names the shadowed shaders in a `shadows=` line.

`shaderFrameData` reads binding 16 of the frame group, one buffer of `FrameShaderInputs.MaxDataBytes` that `FrameSlots` owns and every slot's group binds.
A frame that gives data (`FrameShaderInputs.Data`) copies the game's storage buffer into it after the game's dispatches, so no group is made again when the game's buffer changes.
One buffer serves every slot because only the GPU writes it, in the order the frames are recorded.

## Height and detail maps

A height map makes grooves, such as the mortar between bricks, look deep without extra geometry.
`materialSurface()` moves the UV by the height map before it reads anything, using parallax occlusion mapping.
It steps along the view ray in tangent space until the ray drops below the height field, then interpolates between the last two steps to find where it crossed.
Grazing views take more steps, from 8 looking straight on to 32 edge on.
The view's slope is clamped at 0.1 so the slide can't run off to infinity at the horizon.

`HeightDepth` is in metres.
The shader turns it into UV units with the surface's UV density, found from the screen derivatives of `inPosition` and `inUv` (`uvPerMetre` in `surface_parallax.glsl`).
So a box and a plane with the same texture density sink the same depth whatever their size.

Every texture read after the shift uses `textureGrad` with the derivatives of the original UV.
The shifted UV jumps at the edges of the grooves, and plain `texture` would pick the wrong mip there, which shows as a speckled outline.
The derivatives are taken before any branch, as GLSL needs them in uniform control flow.

The effect fades out between 15 and 25 metres from the camera.
Past that a groove is a pixel or two and the normal map carries it, so the steps would cost texture reads for nothing.
A material without a height map gets white and a depth of 0, and returns at once.

A graph material's height map is its graph's own `Height`, `Depth` deep, so its mortar and grooves sink in without a rule naming a texture.
A detail graph is run like the main one.
Its normal map goes in as the detail normal, and its colour as a grey detail colour: each pixel's linear brightness divided by the image's average and scaled to 128, which the shader reads as 1.
`DetailScale` defaults to the main graph's `Width` over the detail's.

The detail colour divides by 128/255, so mid grey is neutral and the detail can lighten as well as darken.
The detail normal is laid over the surface's normal with reoriented normal mapping (`blendNormals`), which keeps the detail following the larger bumps instead of averaging them flat.
Unset detail textures are a mid grey built-in texture (`Grey` in `MaterialDefaults`) and the flat normal, and a `DetailScale` of 0 on the GPU skips the reads.

## Mask bakes

Mask bakes let a material show wear on its edges and dirt in its hollows and at its foot.
`MaskBaker` in `Super.Cook.Models` bakes a material's wear and dirt masks while its model cooks.

The cooker gathers every triangle of the material, across all its meshes, into one `MeshData`.
It's laid out by the second UV set (`Vertex.Uv2`): the file's `TEXCOORD_1` when it's fit for a lightmap, or one the cooker [unwrapped](lightmaps.md#lightmap-uvs).
The bake goes into one RGBA texture, compressed as BC7.
It is `maskSize` pixels across, 512 (`MaskBaker.DefaultSize`) unless the rule says, and the size is checked as a graph's is, with `MaterialGraphs.SizeProblem`.
The size is in the step cache's key for the masks, so a rule that changes it bakes them again.
The first UV set can't hold masks, because graph materials tile it in metres and many places share a texel.

Before baking, `MaskBaker.Problem` rasterizes the UV set and stops the cook at the first texel two triangles cover, or a UV outside 0 to 1.
A set that passed the lightmap check passes this too, so it's a guard rather than a message a user sees.
The check counts only texels well inside a triangle, so neighbours that share an edge don't count as overlapping.

The bake then rasterizes again.
For each covered texel it works out the point on the mesh and its face normal, and traces rays against a `Bvh`, a bounding volume hierarchy over the triangles.
`BvhBuilder` splits each box where the two halves' surface areas times their triangle counts add up to least, trying 16 slices along each axis, so a ray passes by most of the mesh, and the same triangles always give the same tree.
The sky rays go eight at a time through `BvhPackets`, which tests a box or a triangle against all eight with one `Vector256`, or in two halves on a machine without 256-bit vectors, with the same answers.
A ray in a packet is only tested against the leaves whose box it enters, so its answer never depends on the rays it travels with.
The 64 sky directions are worked out once (`MaskBaker.SkyRays`) and turned per texel.
Each channel holds one thing:

- Red is curvature. 16 rays run along the surface in every direction, once from 1 mm below it and once from 1 mm above. A ray from below that leaves through another face has found a convex edge, and one from above that meets another face has found a concave corner. Each hit counts more the closer it is, out to 2.5 cm, so a worn band is about 1 to 2 cm wide once the shader's threshold cuts its tail. How much the face turns counts from 20 degrees, fully at 45, so the shallow folds between a rough face's triangles, or a flat quad's diagonal, don't read as edges. The texel is 0.5 plus half of the strongest convex hit less the strongest concave one. Tracing tells a stave's edge from its flat face whatever the mesh's normals are, where comparing vertex normals would miss a flat-shaded or split edge.
- Green is the share of the sky the point sees: 64 cosine-weighted Hammersley rays, turned by a hash of the texel so neighbours don't band, out to 0.5 m against the material's meshes and the rest of the model. Only triangles of the rest whose bounds come within 0.5 m of the material's bounds go into its `Bvh`, so a small material in a big model doesn't trace against all of it.
- Blue is the height above the lowest point of the texel's own mesh (one node and material), over 0.3 m or the mesh's own height if that is less, up to 1. So each crate, stone and barrel gets dirt at its own foot, and a 10 cm stone darkens towards its base rather than all over.
- Alpha is the wear breakup: two octaves of value noise over the position, in cells of 8 cm, pushed apart by a smoothstep from 0.35 to 0.65, so an edge is rubbed in patches and its two faces agree. It's baked rather than worked out in the shader, which has no object-space position.

Texels no triangle covers read as flat, open, high and fully broken up, (128, 255, 255, 255), which is clean.
Eight rings around each island take the average of their covered neighbours, so bilinear filtering and the first mips at an island's edge read the island.
Each texel is independent, so rows run in parallel.

The texture is sampled with the clamp sampler of the `BindlessSet` the table writes its slots into, so an island at the border never filters in the opposite side.
The sampler belongs to the texture, not the material.
`CreateModel` creates mask textures with `TextureEdges.Clamp`, and the slot's descriptor is written once, so a texture another material tiles is never changed under it.

### Applying the masks

`applyLayers()` in `surface_layers.glsl` runs inside `materialSurface()` after world variation, and returns at once when `RenderEffects.WearAndDirt` is off.
Wear is `smoothstep(0.55, 0.8, red)` times alpha and its amount.
Dirt is the larger of the hollowness, `smoothstep(0.25, 0.75, 1 - green)`, and the nearness to the foot, `1 - blue`, times its amount and `1 - wear`.
The hollowness threshold keeps a face that only stands beside a wall, such as the barrel's back, from greying all over.

Each layer tints rather than covers.
The colour mixes towards `clamp(colour * layer * 2, 0, 1)`, so the grain under it stays, with the layer colour turned from the rule's sRGB to linear by the cook.
Its roughness mixes in unless that is negative.
A material without masks has amounts of 0 and returns before reading the texture.

The cook ignores `bakeMasks` on a transparent material, with a warning, since the transparent pass doesn't apply the layers.
The masks are in the model's `.rmodel` as `MaterialMasks`.
In `GpuMaterial` they're `MaskTexture`, `WearRoughness`, `DirtRoughness`, `Wear` and `Dirt`, each layer a `vec4` of colour and amount.
`gbuffer.vert` passes `Uv2` on at location 4.

## Occlusion maps

A material's occlusion texture (`Material.Textures.Occlusion`) darkens the ambient light in creases the model's artist baked.
It rides the channel the G-buffer already has for occlusion: the alpha of RT1.
`lighting.frag` multiplies it into the screen-space occlusion as `ao` before that darkens the environment, the probes and the bake, and feeds `specularOcclusion`.
Puddle water writes `WATER_SIDE` there instead and wins, since water lies open over the hollows.
Direct light never reads it.

`materialSurface(uv)` reads the texture's red into the global `surfaceOcclusion`, the way `applyPuddles` sets `puddleWater`, and `waterSide()` in `writeSurface` writes it.
It's a global rather than a `Surface` field so that every surface shader that builds its `Surface` by hand (Terrain, and any game's) keeps compiling and writes 1.
A new struct field would be left undefined there.

With `MaterialFlags.OcclusionOnUv2` (bit 128, `MATERIAL_OCCLUSION_UV2`) it reads `inUv2` with its own derivatives, which the height map doesn't shift, since that layout isn't the colour's.
Otherwise it reads the parallax-moved `uv` like the other textures.
The flag comes from the draw's material, so the branch is uniform and its derivatives are safe.
With materials off the clay writes 1.
A material without the texture reads the white one, one extra fetch of a 1x1 texture.

`GpuMaterial.OcclusionTexture` is one of a material's own texture slots in `MaterialTable`, so destroying the material frees it.

### Occlusion in cooked models

`ModelData.MaterialOcclusion` holds each material's occlusion texture, -1 for none, and is empty when no material has one, like `MaterialShaders` and `MaterialMasks`.
It isn't a field of `ModelMaterial`, which the file writes as a raw array.
Instead it's an optional section after the textures: a byte (`OcclusionSection`, 1) and the array.
A model without occlusion leaves it out, and the reader takes the end of the stream to mean there is none.
So a model without occlusion keeps its bytes, and a cooked model's bake id, the hash of its file, stays the same.
A generated mesh's `BakeIdentity` likewise hashes the occlusion texture only when there is one.
`EdgesOf` clamps an occlusion texture on the second UV set, which is an atlas of islands like the masks, and leaves one on the first set repeating.

The model cooker asks Assimp for a glTF material's occlusion as its `Lightmap` texture, which is where Assimp's glTF importer files `occlusionTexture`, with the UV set Assimp reports.
`OcclusionWanted` settles the file, the set and a rule's `occlusion`, `occlusionUv` and `noOcclusionMap` while the materials import.
The texture is only added once `LightmapUvs.Make` has settled each material's second set.
`LightmapUvs.Make` returns the materials whose set it made (unwrapped or recalled).
`AddOcclusion` leaves out, with a warning, an occlusion texture on the second set of one of those, so the image is never cooked for nothing.
`TextureCompression.Compress` takes the occlusion textures as BC4 in its `extra` list, beside the masks as BC7, since they're named outside `ModelMaterial`.

A generated mesh's `WithLightmapUvs` throws rather than replace a `Uv2` its surface reads occlusion through.
That also covers `content.Mesh(..., isStatic: true)`.

## Toon shading and outlines

A toon or outlined pixel has to tell the deferred lighting which material it is, and the G-buffer has no room for a shading-model id.
Subsurface pixels already write their material's index plus `SUBSURFACE_MARK` in RT2's alpha.
So `writeSurface` marks toon (`MATERIAL_TOON`) and outlined (`MATERIAL_OUTLINE`) materials the same way, and `lighting.frag` reads the flags of the marked material.
Toon wins, and a pixel is subsurface only when the material has a radius and subsurface isn't off.
This is why a toon material loses clearcoat, foliage and subsurface.
`MATERIAL_TOON` is bit 16, set by `GpuMaterials` from `Material.Toon` rather than from `MaterialFlags`, so a material can't be marked toon without its settings.

The toon fields in `GpuMaterial` are `GpuToon`: `Steps`, `Ramp`, a padding word and `Rim` (a `vec4`).
The ramp is one of the material's own texture slots.
`Steps` is 0 when there is a ramp.

### Toon light

In the light loops the visibility (shadow map, contact shadow, mask) is worked out as usual.
Then `toonLight()` replaces `shade()`'s diffuse and specular with banded ones that already hold it, and the visibility is set to 1 so it isn't applied twice.
The bands are `floor(k) - 1 + smoothstep(0, TOON_EDGE, fract(k))` with `k = arriving * steps + 1 - TOON_FIRST_BAND`.
So the first band starts just past the terminator, and each edge is softened over 4% of a band.
The softness is fixed, since derivatives aren't defined inside the light loops, which `continue`.
A ramp is read at `arriving`, kept half a texel inside its ends.

The spot is where GGX's distribution, scaled to 1 at its peak (`D * pi * alpha^2`), times the arriving light passes 0.5, faded out between roughness 0.65 and 0.75.
A toon pixel takes the `Graphics.Lighting.Specular` off path: no environment reflection, metal drawn in its colour, f0 of 0.
Its soft light is read for the normal (0, 1, 0), so the environment adds one flat colour.

### Outlines

The outline is worked out in `lighting.frag` too, for marked pixels whose material has `MATERIAL_OUTLINE`, before the underwater and fog code so both apply to it.
`outlineCoverage` looks at eight pixels `frame.outline.w` scene pixels away.
It draws the line where one of them is the sky, lies more than 6% further from the camera, or has a normal more than about 41° off (cosine 0.75).
Distances come from each tap's position rebuilt through `inverseViewProjection`, so it holds for any projection.
Testing only further neighbours keeps the line on the outlined surface's side of the silhouette.

`Outlines.Pack` turns the view's thickness from the picture's pixels to the scene's (`GBuffer.Extent.Width / FrameView.Width`).
Reflection probe captures draw no outlines.
The two uniforms, `outline` and `outlineFade`, sit after `flatReflection` in the frame block.

### Toon in cooked models

A cooked model keeps toon settings in a second optional section after the textures (`ToonSection`, 2, after the occlusion's).
It's an array of `(steps, ramp, rim)`, with 0 steps for a material that isn't toon.
The outline goes in `ModelMaterial.Flags`.
So a model with neither keeps its bytes and its bake ids.
The reader reads sections until the stream ends.
A generated mesh's `BakeIdentity` hashes toon and outline only when the surface has them.

## Texture mips, roughness and compression

This section covers what the cooker does to a texture between the source image and the GPU: building mips, keeping cut-outs from vanishing, widening roughness, and block compression.
It also covers the runtime pieces that go with them: mip bias, world variation, dithering, puddles and wind.

### Mips

`TextureData.FromPixels` builds a texture's mips one level from the next with a separable Kaiser-windowed sinc (radius 2 pixels of the smaller level, alpha 4), in `MipChain`.
A 2x2 box would soften a little more at every level, so a distant wall would blur sooner than it needs to.
The filter wraps at the edges, as tiling textures do, filters colour in linear light, and clamps the slight overshoot its negative lobes give at sharp steps.
Normal maps are renormalised after each level.

### Keeping cut-out coverage

Filtering averages a thread a pixel wide with the clear pixels beside it, so a few levels down its alpha is under the cutoff and it vanishes.
A cobweb breaks into dots a few metres away, and grass tips thin out.
So a cut-out's colour texture, and a surface texture its rule names, keep their alpha coverage with `CutoutCoverage.Keep`, after Castaño's coverage-preserving mipmaps, as in The Witness.

For each smaller level the cook scales alpha by the factor that makes the share of pixels at or above the cutoff nearest the full-size level's share.
The share only grows with the factor, so a binary search over 0 to 255 finds it.
The two ends it closes on are compared at the end, since the share moves in whole pixels, and 1 wins a tie.
Counting goes through a 256-bin histogram of the level's alpha bytes, with the same rounding the scaled bytes get, so the search is cheap and the result deterministic.
Each level is scaled from its filtered alpha, not from the scaled level above, so the error doesn't build up.
Colour and level 0 are left alone.

The cutoff a texture keeps is the material's cutoff over its colour's alpha (`BaseColor.W`), since the shader cuts by the product.
Only materials with an `alphaCutoff`, from the rule or a glTF `MASK`, get it.
Blended, dithered and opaque textures keep the filter's mips byte for byte, and so does a texture with no pixel past the cutoff, or none below it.
It's its own phase, `keep alpha coverage`, in `--timings`.
The cutoff is part of the shared-texture memo's key and of each model's texture key, so one image cut at two cutoffs is two textures.

When the colour texture and the rule's surface texture both have alpha under 1 somewhere, the shader cuts by their product.
Each keeping its own coverage doesn't keep the product's: over a surface alpha of 0.63, a thread the colour kept at just over a half falls under a cutoff of a half.
`ModelTextures.CutoutPartner` sees that both carry partial alpha, and then only the colour is scaled, by the overload of `CutoutCoverage.Keep` that takes a partner, while the surface keeps the filter's mips.
Its search is the same, but it counts pixels whose product passes.
For each partner byte p, the least colour byte that passes is `ceil(cutoff * 255 * 255 / p)`.
A 256 by 257 table of running counts, by colour byte and by that threshold, answers how many pass at a scale with one look per colour byte.
The partner is read at the level that covers the same part of the surface, at the nearest pixel, so the two may be different sizes.
When either texture is opaque, the product is the other's alpha and each keeping its own is exact.
The surface's file hash is part of the colour's memo and texture keys.

![The cobweb in --leaves from about 6 m: left, filtered mips leave one dot of the web and thin the dry grass; right, mips that keep their coverage keep the threads and the grass](../media/alpha-coverage-mips.webp)

### Widening roughness

The model cooker then widens each surface texture's roughness by its normal map (`RoughnessWidening.Widen`, after Toksvig 2004 and the vMF form of Han et al. 2007).
Without this, a distant wall turns smooth and shiny as its normals average flat, instead of keeping the broad highlight its bumps gave it up close.
Each level's normals are the plain average of the full-size normals they cover, left unnormalised, and the shorter that average, the more the bumps under the pixel disagree.
The length gives a von Mises-Fisher sharpness `κ = (3r - r³) / (1 - r²)`, whose slope variance `2/κ` adds to the GGX alpha squared.
Level 0 is left as it is, and a surface texture used with two normal maps is widened by the first.

### Block compression

Last of all, after the checks that read pixels, `TextureCompression` block-compresses every texture a material points to:

- Normal maps as BC5.
- Height maps and occlusion as BC4.
- Colour, surface, glow, detail colour and baked masks as BC7.

`TextureData.Format` carries the format through `ModelData` and the shared `RTEX` objects to `GpuTexture`, which picks the Vulkan format (sRGB for BC7 colour) and sizes each level by 4x4 blocks.

Before it compresses, `BlockSize.Fit` scales a texture whose width or height isn't a multiple of 4 to the nearest one (halfway goes down, so 4098 is 4096, and nothing is under 4).
Vulkan takes any size, but WebGPU refuses a BC texture whose first level isn't whole blocks.
The texture then fails, the bind group holding it fails, and every frame's commands with it, so the whole picture goes black.
Each level is scaled bilinearly from the level of the same number, not rebuilt from the first, so what was done to the levels, such as a cut-out's kept coverage, carries over.
The step cache's reads check against the fitted size.
Uncompressed textures keep their size and pixels.

The scaling is `PixelScale.Bilinear` in `Super`, which the game also uses.
An interface image is laid out at the cooked texture's `SourceWidth` and `SourceHeight`, and `DecodePixels` scales its decoded pixels back to that size.
So a 6 by 3 icon stays 6 by 3 on screen and in `ReadPixels`.

BC4 and BC5 go through BCnEncoder.NET at its `Fast` quality, which is within a hair of `Balanced` on normal and height maps.
BC7 goes through the cook's own `Bc7Encoder`, since BCnEncoder.NET's BC7 searches every mode and is far too slow for a cook.
`Bc7Encoder` tries each 4x4 block in mode 6, one RGBA line with 16 steps.
The endpoints start at the ends of the block's principal axis (power iteration on the covariance).
Each endpoint's shared low bit is picked from the four pairs, and two rounds of least squares refit the endpoints to the indices chosen.
A block whose alpha isn't all 255 is also tried in mode 5, with each of its four rotations, which puts one channel on a line of its own, since a mask's four channels vary apart.
The one with less squared error is written.
A fully opaque block keeps alpha 255 exactly.
It runs block rows in parallel and is deterministic, at about 1 dB below BCnEncoder.NET's `Balanced` and a hundred or more times the speed.
`Bc7Encoder.Version` goes up whenever its output changes, which misses the step cache.

`TextureCompression` and `Bc7Encoder` live in `Super.Cook`, in `Textures/`, so the models cooker, the material cooker (`Super.Cook.Materials`) and the plain `TextureCooker` share them.
The material and texture cookers build the full mip chain with `TextureData.FromPixels` and compress each level.
A graph's `#color` (sRGB) and `#surface` go as BC7, `#normal` as BC5 and `#height` as BC4, red only.
A plain texture goes as BC7, or BC5 for a normal map.
A plain texture cooked with `filter` set to `nearest` stays one uncompressed level marked nearest, and so do a model's textures when the model is cooked so: `DecodedTextures` builds no mip chain for them, and `TextureCompression` leaves them alone.
Neither keeps cut-out coverage nor widens roughness as the models cooker does, since neither knows a cutoff or a normal map to widen by.
Their versions fold in `Bc7Encoder.Version`, and their `compressTextures` setting is in the cook key like any other.

### Compression and cut-outs

Compression would undo a cut-out's kept coverage.
A few levels down, the filter leaves much of a thin cut-out's alpha just either side of the cutoff, and BC7 moves alpha by a few steps, so a strand pattern can lose every passing pixel on a small level.
So `TextureCompression` hands each cut-out texture its cutoff (the material's cutoff over `BaseColor.W`, as above), and compresses every level but the full-size one through `CutoutEncoder`.

The encoder is told the alpha byte the cutoff falls on.
It picks between mode 6 and mode 5, and among mode 5's rotations, by how many pixels' decoded alpha lands on the other side of the cutoff first, and by squared error second.
Mode 6 ties alpha to the colour's line, and a colour gradient across a block drags it across the cutoff.

The level is then decoded with BCnEncoder.NET's decoder and its passing pixels counted.
When the count is more than 1% of the level's pixels from the uncompressed count, or more than one pixel on a level under 100 pixels, the alpha is stretched away from the cutoff.
The stretch is 2, 4, 8 and then 16 times each byte's distance from the cutoff, encoded again each time, and the first stretch near enough is kept, else the nearest.
The stretch keeps each byte on its side of the threshold, so which pixels pass is unchanged, and so is where the cut falls between two pixels as the sampler blends them, unless a byte hits 0 or 255.
Only how far each byte sits from the cutoff grows, past what BC7's error can carry back.
The full-size level is left as it was.
`TextureCompressionTests` checks a strand pattern at cutoffs of 0.3 and 0.5 from 128 by 128 down to 4 by 4: each level's passing pixels stay within 1% of the uncompressed count, or 2 pixels on the small levels.
The cutoff is part of the compressed-texture memo's key and the step cache's key.

A material whose colour and surface both carry alpha keeps its product's coverage through compression too.
`CoverageClaims` sees both textures' partial alpha and leaves the surface whole, so its alpha is encoded plainly and never stretched.
It hands the colour the uncompressed surface as its partner.
Each pixel of the colour's level then has its own threshold, `ceil(cutoff * 255 * 255 / p)` over the partner byte p under it, and the stretch is about each pixel's own cutoff, so it keeps which products pass.
The encoder's hint knows one threshold only, so it's left out over a partner.
Stretching the surface instead would move the product: at a cutoff of 0.5, a colour alpha of 0.8 over a surface of 0.6 fails (0.48), but the surface stretched twice from the cutoff reads 0.7 and the product passes.
The partner's pixels go in the step cache's key.

When two cut-out materials want different coverage from one texture, the first one's is kept and the cook warns, since one compressed texture can keep only one.
The models cooker gives each cutoff its own texture, so only a hand-built `ModelData` can do it.

### Memo and sharing

Compressing is memoised on the shared `TextureData` it starts from, so an atlas a kit shares is compressed once per process and its compressed copy is written and hashed once.
A failed compression isn't kept, so a watch cook tries it again.
The memo goes by object, so it misses textures each model makes for itself: a surface texture `WidenRoughness` widened, graph textures and baked masks.
Those are compressed once per model.
Copies that come out the same are still stored once, since objects go by the hash of their bytes.

### The cooked texture file

The material and texture cookers write cooked texture (`STEX`) version 2.
It holds a magic, the version, width, height, kind, a normal-map byte, the `TextureFormat`, the number of levels, then each level largest first, sized by `TextureData.LevelSize`.
Version 3 is the same, sampled nearest.
A texture scaled to whole blocks (see `BlockSize` above) adds 2 to the version and puts the width and height of the image it was cooked from after the level count, as `SourceWidth` and `SourceHeight`.
Only such a texture writes them, so every other cooked texture keeps its bytes, and light bakes that hash a model's shader textures stay fresh.

An RGBA8 texture has exactly one level, and `CookedTexture.ToTextureData` builds its mips with `FromPixels` when it loads.
A compressed one has the whole chain and is handed to the renderer as it is.
Reading the header checks the version, the format, the level count and that the length is exactly what they add up to.
An older or cut-short file says `<name> is not a current cooked texture. Cook again.`

Readers on the CPU decode instead.
`CookedTexture.DecodePixels` runs level 0 through BCnEncoder.NET's decoder, copies BC4's red to green and blue, and rebuilds a BC5 normal map's blue from red and green as the shaders do.
`GameImage.ReadPixels` uses it, and so does `ItemReads.LoadImage`, because interface images build alpha-weighted mips with `ImageMips` that the cooked mips don't have.
So a compressed interface image is smaller on disk only, and is uploaded as RGBA8.
The cooker can't tell an image from a texture, since that depends on the code that loads it, so UI images are compressed by default.
A game turns `compressTextures` off for them with a rule, as Crafting does for `icons/**`.

On the GPU a BC5 texture samples blue as 0, and a BC4 one green and blue as 0.
BC5 keeps only red and green, so shaders rebuild the normal's z from them with `normalFrom` in `surface.glsl`, for every normal map, compressed or not.
The built-in shaders read heights from red.
A surface shader that reads a cooked normal map must use `normalFrom` too; reading `.xyz * 2.0 - 1.0` turns the surface dark.
The plain texture cooker can't keep cut-out coverage, because a cutoff belongs to a model's material and a `Surface` has none.

### Material texture slots

Each material owns ten texture slots in `MaterialTable` (`MaterialSlots.OwnTextures`), then its four shader textures:

1. Colour.
2. Normal.
3. Surface.
4. Emissive.
5. Height.
6. Detail colour.
7. Detail normal.
8. The [wear and dirt masks](#mask-bakes).
9. Occlusion.
10. Toon ramp.

`GpuMaterial` is 352 bytes.
On the C# side it groups the first 48 bytes as `GpuSurface`, the wear and dirt layers as `GpuLayers` and the toon fields as `GpuToon`.
Every field is four-byte aligned, so the groups move no offset.
`GpuMaterialTests` checks the offsets field by field against the std430 layout of `Material` in `material.glsl`, so the two can't drift.

### Mip bias and sharpening

While TAA is on, the frame block's `mipBias` (`FrameUniforms.CountBlock.MipBias`) is -0.75 and every material read is biased by it.
`textureGrad` derivatives are scaled by `exp2(mipBias)` in `surface.glsl`, and plain `texture` reads in surface shaders and glass take it as the bias argument.
Each frame alone would shimmer at that level, but TAA's jittered blend settles it.
While FSR draws the picture it uses FSR's own rule instead, log2(scene width / window width) - 1: -1 at a render scale of 1 and about -1.58 at 0.67.
Probe captures and frames with anti-aliasing off use 0.

The finish pass's sharpening is contrast-adaptive, after AMD's CAS.
Each neighbour's negative weight is the post `Sharpen` times 0.2 times `sqrt(min(low, 1 - high) / high)` per channel, where `low` and `high` are the darkest and brightest of the cross.
The result is then normalised and clamped to that range.
Faint detail is sharpened most, and strong edges hardly at all.

### World variation and dithering

`MaterialFlags.WorldVariation` breaks up the repeat of a tiled texture.
It multiplies the colour by a blend from `(0.8, 0.77, 0.74)` to `1.1`, and the roughness by 1.08 down to 0.94, by two octaves of value noise over `inPosition` (about 3 m and 0.8 m).
So the variation never repeats with the UVs.

`MaterialFlags.Dithered` discards G-buffer pixels whose opacity is at or below a per-pixel interleaved gradient noise threshold that moves each frame.
`shadow.frag` does the same against its 4x4 ordered pattern, so TAA and the shadow filter average both into a soft fade.
A dithered surface writes its own normal and roughness where it draws, so the surface behind loses its bumps there.
A projected [decal](#decals) blends into what's under it instead.

### Puddles

`MaterialFlags.Puddles` runs `applyPuddles` at the end of `materialSurface(uv)`, so custom surface shaders that start from it get wet too.
It does nothing unless `frame.puddles.z` is 1, which the renderer writes only when the view set a level and `RenderEffects.Puddles` is on; the shader also checks `OFF_PUDDLES`.

The surface height is `inPosition.y + (height - 1) * heightDepth`, with the height map read at the parallax-shifted uv (white when the material has no `heightDepth`).
With `below = level - surfaceHeight`, water is `saturate(below / 0.003)`, so the shore is 3 mm soft, and damp is `saturate(1 + below / band)`.
Damp mixes the colour towards its square and the roughness towards half.
Water then mixes in roughness 0.03, metalness 0 and a rippled up normal.
It also mixes the colour towards a turbid near-black brown, `PUDDLE_TURBID` (0.01, 0.0085, 0.006), by `saturate(below / 0.04)`, so deep water hides the ground under it and what it reflects reads on a dark sheet.

The ripples are two layers of the same value noise `worldVariation` uses, over x, z and time: 0.3 m across at 0.4 Hz and 0.11 m at 0.9 Hz, each drifting a wavelength a cycle.
Their slopes come from forward differences and are scaled to a 1 mm wave.

In the lighting pass, water's f0 is `WATER_F0` (0.02, in `common.glsl`) rather than the dielectric 0.04.
Its colour is multiplied by `1 - fresnelSchlick(nDotV, f0)` before any light, so the body shows only through what the reflection leaves.
The direct light's own `1 - F(v·h)` then stands for the light getting in.
The reflection is only about a quarter of the light from a standing eye (nDotV near 0.25), so the body has to be this dark, or sunlit silt outshines the mirror and the puddle reads as a grey lid.

`Passes/Puddles.cs` does the height and wetness sums, plus `WaterFresnel` and `WaterBody`, for the tests.
`PuddleTests` reads `surface_puddles.glsl`, `common.glsl` and `lighting.frag` to check the shader's constants and sums match it.

The G-buffer gets the wet surface, so screen-space reflections, the reflection probes and the sky give the water its mirror with no extra pass.
The depth buffer holds the ground under the water, though, and a reflection traced from there runs into the sides of its own hollow and comes back as dark wet mud.
So a pixel that is at least half water sets `puddleWater`, and `writeSurface` writes `WATER_SIDE` (2) in RT1's w, where 1 or -1 says which side faces the camera.
The lighting pass reads w above 1.5 as water.
It moves the pixel's position up its view ray to the level (`onWaterSurface`, which unprojects a second, nearer point at the same uv so it works under any projection).
It also takes the screen-space occlusion and bent normal as open, since the occlusion pass also saw only the hollow.
Shadows, lights, the trace, the probe's parallax and fog then all work from the water's surface.
With `RenderEffects.Materials` off, `writeSurface` runs `applyPuddles` on the plain clay with no height map, so the clay still gets wet.

### Wind

Wind moves vertices, so it lives in `wind.glsl`, which `gbuffer.vert` and `shadow.vert` both include.
The shadows sway with the mesh because the same sum runs in both.

The frame block's `wind` holds the way the wind blows, flattened onto the ground and scaled by its strength, in xyz, and the gustiness in w.
`Passes/Wind.cs` packs it, and sends all zeros with no wind, a calm or `RenderEffects.Wind` (bit 17) off; the shader also checks `OFF_WIND`.

A draw's push constants carry the material's sway share (`DrawConstants.WindSway`, at 48) and its part's lowest point in model space (`WindBase`, at 44, from `PartDetail.MinY`, which `MeshDetail` keeps from the part's bounds).
`DrawConstants` is 52 bytes of fields rounded up to 64, so the vec4 the probe capture adds after it starts where its shader's block puts it.
A share of 0, which every material has unless it asks, skips the sum.

`windSwayPlaced` puts the vertex's x and z with the base's y through the copy's model matrix to find the foot in the world.
So a copy that is moved, turned about the vertical or scaled sways from its own foot.
The height above the foot, clamped to 1 m, is `h`.
It takes this frame's time; `windSwayPlacedAt` takes any time, and `gbuffer.vert` asks it at `frame.previousTime` too, for where the vertex was last frame.

The lean is `downwind * strength * share * h² * gust`, with `gust = 1 - 0.8g + 0.8g * noise`.
The noise is the same value noise as above but hashed with a PCG step, so the C# and GLSL agree bit for bit, over 3 m cells of x and z that scroll downwind at 0.15 m/s.
The flutter, `0.02 * h * min(strength / 0.25, 1) * sin(2π * 0.4 * time + dot(p, (3.1, 2.3, 2.7)))`, runs along the diagonal between downwind and up, so a leaf bobs as well as sways.
The flutter doesn't scale with the share.
The sway is worked out from the world position before it moves, so it doesn't feed back into itself.
The normal isn't bent, since at these leans the lighting can't tell.
`Wind.cs` does the same sums for `WindTests`, which also reads `wind.glsl` to check its constants and lines match.

A vertex can move no further than `strength * share` at a gust's peak plus the 0.02 m of flutter.
So culling grows a swaying draw's ball by that much, in world metres after its scale.
The renderer makes this `WindReach` each frame from `Wind.Strength` (0 with the switch off) and `MaterialTable.SwayOf`.
`DrawBalls` adds it to the ball a view tests for being seen, and to the shadow casters' balls, which are the same ones, but not to the radius that picks a simpler version.
The glass bounds in `TransparentPass` add it too.
