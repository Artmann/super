# Surface design

Rendition's materials and surfaces: glass, decals, particles, grass, custom shaders and textures.

## Paint and glass

Clearcoat adds a second, very smooth reflection on top of the surface, like the
lacquer on a car, and dims what's underneath by the light it reflects. Its roughness
and strength of reflection are fixed in `lighting.frag`, so the G-buffer stores only
how much coat a surface has.

The G-buffer holds one surface per pixel, so glass can't go through it. Glass is
shaded as it's drawn, after lighting, and tests against the depth of the opaque scene
without writing to it. Its reflection, from the reflection probes where they cover it and
the studio elsewhere, stays at full strength however clear the glass is, and only its own
colour is scaled by opacity.

`TransparentPass` draws glass and particles in one render pass, in the order
`TransparentPlan` gives: glass sorted furthest first by the middle of its bounds along
the view, with runs of the already sorted particles between. Particles are depth
tested by hand in their shader, so their pipeline keeps the depth attachment format
but always passes the test (`CompareFunction.Always`, without writes), and depth is in
`DepthReadOnlyOptimal` throughout each pass, both attached and sampled. The layer moves it back
to rest between passes, ready to sample, so the passes after read it as any other texture.

Glass sees what's behind it through `GBuffer.SceneColor`, a copy of HDR with up to 7
mips, each drawn from the one before. `MipDraws` copies HDR into the first mip with a draw
and halves it down the rest, and is made again when the targets are. Frosted glass reads a blurrier mip, about 8
mips per unit of roughness. The rendering pauses for a copy before the first glass
that can use one, and again before glass whose screen rectangle overlaps anything
drawn since the last copy, so a pane sees the panes and dust behind it. Rectangles come
from the draw's bounds sphere, or the whole screen when that reaches behind the eye.
After `TransparentPlan.MaxCopies` (4) copies, overlapping glass falls back to
premultiplied blending without bending. That fallback, and see-through ghosts, which
never copy, set the push constant `tint.w` to 0. Glass that sees the copy adds it,
times what its coverage lets through, and writes alpha 1.

Bending is one refraction at the near surface, `refract(-v, n, 1/ior)`, followed to
the opaque surface behind or half a metre, whichever is nearer, then projected to the
screen. A lookup that would land on something in front of the glass uses the straight
line instead. Glass casts a dithered shadow: `shadow.frag` drops a share of its texels
from a 4x4 ordered pattern, as much as `(1 - opacity) * 0.75`, and the soft shadow
filter and TAA average the pattern into a lighter shadow.

## Subsurface scattering

Skin, wax and jade follow Jimenez et al., "Separable Subsurface Scattering" (2015): the
lighting pass writes the diffuse light of subsurface pixels to a second target, `Scatter`,
and leaves it out of the HDR colour. Two passes of `sss_blur.frag` then spread it across
the screen and down it, the second adding the result onto the HDR colour with a
premultiplied blend whose alpha is 0. Specular light and glow stay sharp.

The G-buffer has no room for another channel, so a subsurface pixel puts its material
index, plus 2, where clearcoat goes. Clearcoat stays within 0 and 1 and foliage is
negative, so the three can't be mistaken for one another, and half floats hold whole
numbers exactly up to 2048, beyond the 1024 materials. The lighting pass and the blur
bind the material table as set 2 to read the spread and transmission. `Scatter` carries
the index plus 1 in its alpha, 0 for every other pixel.

Each tap is weighed by a Gaussian of the distance between the two points in the world,
per colour channel, with a standard deviation of half the spread. Distance in the world
rather than on screen keeps the blur the same size at any range and stops light from
bleeding across a silhouette to whatever is behind, so there is no halo. The taps reach
three standard deviations of the widest colour, at most 96 pixels, and shift a little
every frame so anti-aliasing turns the gaps between them into smooth grain. When no
material has subsurface both blur passes are skipped. With `RenderEffects.Subsurface` off, `writeSurface()` marks
no surface and the blur is skipped, so the surface is lit as plain matte.

## Decals

A decal is a box. `view.Effects.Decal` takes its matrix, a `Surface` made of textures and a
`DecalBlend`, and refuses a box that can't be inverted, a weight outside 0 to 1, a surface
shader and a 257th decal before anything is drawn. `DecalMaterials` turns each surface into
a material of its own once (colour, normal and surface textures, no flags) and hands the
renderer `FrameView.Extras.Decals`. It keeps those materials, with the frame each was last used,
until content unloads; past `MaxDecalMaterials` (512, twice what a frame can use) it lets go
of every one the current frame didn't use, so a new `Surface` value each frame can't fill the
material slots. `Renderer.Assets.DestroyMaterial` holds the slot until the frames in flight finish. `DecalBatch.Pack` checks them again and packs each one into a
160-byte `GpuDecal`: the box, its inverse, the four weights and the material index.
`DecalPass` keeps those in a vertex buffer the CPU writes for each frame in flight, read as
per-instance attributes, so the frame group is unchanged, and draws all of them in one
draw of 36 vertices per instance, through the GPU layer. `decal.vert` builds the cube from
`gl_VertexIndex` and swaps two corners of every triangle when the box is mirrored, so its
winding stays the same.

`DecalPass` runs right after `GBufferPass`, before ambient occlusion, so AO, lighting,
reflections and everything after see the decals as part of the surfaces. Its pipeline culls
front faces and has no depth attachment, so a box draws its back faces even with the camera
inside it. Nothing in front of a decal needs testing: it lands on whatever the depth
buffer holds, which is the nearest surface.
`decal.frag` reads the depth, rebuilds the world position from `inverseViewProjection`,
takes it into the box with the inverse, and discards it outside the box or at the far
plane. A pixel at the far plane has no finite position, so it is moved just outside the
box first, before its neighbours' derivatives can pick up an infinity from it. The UV is
the box's local x and -z mapped from -0.5..0.5 to 0..1. Its derivatives
are taken before any discard and clamped to four times what a flat surface at that depth
would give, so the mip doesn't jump to the smallest at a depth edge, and they're scaled by
the frame's mip bias, so render scale and TAA sharpen decals as they do the rest.

A decal fades where the surface under it turns away from the box's +Y, with a smoothstep
from `AngleFade` up to halfway to 1, and over the last fifth of its depth either way, so a
box that pokes through a corner doesn't end in a hard line. Its strength is the material's
opacity (base colour alpha times the surface texture's alpha) times that fade. Base colour
is alpha-blended, by that strength times `Color`, into RT0, with metallic left alone.

RT1 is written whole, without blending, while RT0 blends, which needs the device feature
`independentBlend`. `VulkanDevice.RequireFeatures` checks it before the device is made
and names it when it's missing. A normal can't be blended as a colour:
the decal's normal map is laid over the normal underneath with reoriented normal mapping
(RNM), so the brick's bumps show through the damp. The pass must read the normal it
writes, and a colour attachment can't be sampled while it's drawn to, so `OpaqueStage.RecordDecals`
copies RT1 into `GBuffer.NormalCopy` with `CommandList.Copy` first and the shader reads the
copy. The RNM runs in the box's frame, set up the way a mesh's is: the
tangent is the box's +X, the way u rises, the bitangent its +Z, the way v falls, and the
normal its +Y. The bitangent comes from the box's own Z rather than a cross product, so a
mirrored box still reads its normal map the right way up. The result is mixed in by strength times `Normal`, roughness by strength times
`Roughness`, and RT1's w is copied through. The copy is skipped when a frame has no
decals. The pass samples depth, which the layer leaves resting ready to sample between passes.

`RenderEffects.Decals` (bit 14) works on the CPU and has no shader flag: `DecalMaterials`
hands over no decals and the renderer packs none, so the copy and the pass are both
skipped. With `RenderEffects.Materials` off, `decal.frag` discards every pixel, so the
plain clay stays plain.

Neither reflection probe captures nor light probe updates draw decals, so a decal shows in no
reflection probe and doesn't tint the bounced light.

What it doesn't do yet:

- Decals that overlap don't stack their normals and roughness: each reads the same copy
  of the G-buffer's normals, so the later one replaces the earlier one's where both draw.
  Their colours do stack.
- Metallic and emissive aren't blended. A decal can't make a surface metal or make it glow.
- Detail textures, height maps and world variation on the decal's surface are ignored.
- The angle fade uses the bumpy G-buffer normal, so a strongly bumped surface fades in
  specks near the limit.
- `NormalCopy` costs a full scene-size RGBA16F image, kept even in frames with no decals.
- The pass has no GPU timer mark of its own: it is recorded before the G-buffer's mark, so
  its time counts toward the G-buffer in the profiler.

## Particles

A particle is a plain 44-byte struct: middle, width, linear colour and opacity, a turn,
a variant that picks its lumpy outline and a glow, its own light as a share of its colour. `FrameView.Extras.Particles` hands the renderer
up to `Particle.MaxPerFrame` (32,768) a frame; more are dropped. `ParticlePass` sorts
them furthest first along the view direction on the CPU, into the frame's own
vertex buffer, one of `FrameBuffers`, with scratch arrays made once, so nothing allocates. Each
particle is one instance of a six-vertex square facing the camera. With `RenderEffects.Particles` off, `Upload` gets an
empty span, so none is drawn.

They're drawn after lighting, sorted together with glass (see Paint and glass), so
glass covers dust behind it and dust covers glass behind it. They aren't depth
tested by the pipeline. The fragment shader reads the depth buffer itself and
thins a puff over half its width as it nears the surface behind, so dust melts into the
ground instead of showing a hard line where it crosses it. It also thins puffs the
camera is about to pass through.

Lighting is cheap but matches the scene. Each corner of the square looks up the
shadow map in the vertex shader, five filtered taps, so a puff is shaded where a tree's
shadow falls on it without any per-pixel shadow cost. The fragment shader lights a
pseudo-sphere normal, bent toward the camera, with the sky's irradiance and wrapped
sunlight, so a puff is brighter on its sunny side but never dark like a solid ball.
Point and spot lights from the pixel's cluster are wrapped the same way, with no
shadows. A glowing puff adds its colour times its glow, which can go past 1 for bloom.
Fog, haze and the underwater fade are the same as for surfaces. Colour is premultiplied.

On the Super side, a `ParticleEmitter` is an immutable list of nodes, built like a
Unity or Unreal particle graph but always a chain, never a graph with branches. The
calls that add nodes are extension methods grouped by stage: `ParticleSpawning` for the
birth time and spawn shape, which an emitter keeps one of each in its `ParticleSettings`
with the count, lifetime and seed, `ParticleMotion` for speeds, forces and motions, and
`ParticleLooks` for looks. `ParticleChecks` holds the range checks they share.
`ParticleStages` sorts the nodes into stages and every particle runs through them in a
fixed order: birth time, spawn shape, start speeds (summed), forces, motions (in
turn), then looks (in turn, multiplying from one metre, white and solid). Every node
must be a closed-form function of the particle's age, because nothing is stepped
or kept between frames. That's why forces can't be arbitrary: drag, gravity and wind
fold into one drag `k` and one steady pull `g`, wind adding `k` times its speed, so
travel is `v(1 - e^-kt)/k` and the pull adds `g(t - that)/k`. A new force has to fit
that form; anything else goes in as a motion node that moves the finished position.

Randomness comes from an integer hash. The key and the emitter's place in its
`ParticleEffect` make a seed, mixed with the emitter's own `Seed` and the particle's
number. Each node rolls its own dice, salted by its place in the list, so adding a
node doesn't change what the nodes before it roll. An effect is a list of emitters,
each with a delay and an offset; the delay is taken off the age. Spawn shapes, speeds
and offsets go through the call's transform; the from/to call stretches only the x of
shapes and offsets, so speeds keep their size. A `ParticlePlacement` carries the
transform, offset and stretch to each emitter, with the middle and upright axis that
motions turn round. Gravity, wind, sizes and colours stay
in the world. An emitter drawn alone turns into an effect once and keeps it, so a
frame allocates nothing.

## Grass

`FrameView.Extras.Grass` holds a `GrassDraw` for each ground draw: the `DrawItem` it grows on,
its `GrassSettings` and an optional `GrassDensity` map. `GrassStage` owns everything else:
`GrassPlan` is the CPU side, `GrassPipelines` holds the pipelines and the layout of the grass's group, and `GrassTargets`
holds the buffers, the ground map and each slot's bind group, made the first frame with grass. Nothing about a blade is
kept from frame to frame. Every blade comes from a hash of its point on a lattice fixed to the world, so each frame grows the same blades and they never crawl as the
camera moves. The technique follows the usual GPU grass recipe (Ghost of Tsushima's talk is the
best reference): a compute pass scatters blades per frame into a buffer, and indirect draws,
one for each detail, draw them.

Each frame has three steps, recorded between the sky and the shadow maps, under the "Grass
scatter" GPU timer:

1. `Prepare`, on the CPU, checks every draw, gives each different look a kind (at most
   `GrassField.MaxKinds`, 8; a ninth throws), and plans the squares of the lattice the camera
   sees. `GrassField.Plan` walks the 4-metre squares inside the last ring, keeps the finest
   level each square's nearest point is inside, and culls each against the camera's five
   planes, taken as tall as the last ring round the camera's height and grown by 2 metres for
   a blade's reach, since the ground's height isn't known on the CPU. At most 16,384 squares are
   kept (`GrassField.MaxTiles`), row by row, and any past that are left bare.
2. The ground map. Each ground draw's mesh is drawn from straight above into a 1024² depth
   target and a 1024² RGBA8 target that cover the last ring plus a square, centred on the
   camera and snapped to whole texels so the heights don't shimmer as it moves. Depth is the
   height, 0 meaning no ground and the greater test keeping the highest surface; the colour's
   red is how thick the grass stands there, from the draw's `GrassSettings.Density` times its
   density map (bare outside the map), and green is its kind. Where two grounds overlap, the
   higher one's look wins. Both faces draw, so a mesh wound either way counts.
3. `grass_scatter.comp` runs one workgroup per square. Each of the square's 32² points of
   the finest lattice keeps a blade only if its level is at least the square's level: level L
   holds every 2^L-th point along both axes, so each ring keeps a quarter of the blades of the
   one inside it. A kept point is jittered within its own cell of its level, so a far blade
   doesn't move when the finer ones fade in round it. It reads the ground's height and density
   bilinearly, so the density's edges are slopes the blades' thresholds fray rather than steps a
   texel wide, and its kind from the nearest texel, and drops the point where any texel has no
   ground. The density is scaled by 0.75 to 1.2 by smooth noise six clumps across, so a field's
   edge wanders. It finds its clump as the nearest of the Voronoi middles scattered one per
   `ClumpSize` cell, and takes its lean, height and shade from the clump's shared hash.
   `bladeStands` decides whether the blade grows: where the density is 0.8 or more each blade's
   own hash is compared with it, and as the density falls toward 0.2 the comparison blends to
   the blade's squared distance from its clump's middle (over `GRASS_CLUMP_DISC`, the disc a
   clump covers), so thin grass keeps the blades near each clump's middle and grows in tufts,
   with about the same share standing either way. A tuft's blades are tallest in its middle and
   splay out from it. Blades shrink away over the last 30% of their ring
   (`GrassField.FadeShare`), and widen by 2 to the power of the summed fades of the rings
   they're past, so the width grows smoothly rather than stepping at each ring, but never past
   half their height, which keeps a short, fading blade from lying as a wide flake that catches
   the light. A last sphere test against the planes drops blades out of view.

Survivors are sorted into three details by their distance across the ground: drawn in full
inside `GrassField.FullDetailShare` (three quarters) of the first ring, with two rows to the
second ring, and as one triangle past it (`GrassField.DetailDistances`, in the `details`
uniform). Each detail has its own region of the blades buffer (`GrassField.DetailBlades`:
32,768, 131,072 and 131,072, starting at `DetailStart`, in the `regions` uniform) and its own
16 bytes of indirect args, and a blade is appended with an atomic on its detail's count; past
the region's room the add is undone and the blade dropped. `GrassStage.RecordBlades` makes one
indirect draw a detail, passing the detail in the push constants so `grass.vert` reads its
region and its vertex count.

Each blade is 48 bytes: root and height, the way it faces with its width and bend, the way out
from its clump's middle, its tint and its kind. The tint is `packUnorm4x8` of its brightness
(from the clump, the blade and the patch noise), its yellowing (from noise three clumps across
and the clump), its dryness (from thin grass) and the density round it. `grass.glsl` turns a
blade in full into seven points, two at each of three rows and the tip, drawn as five triangles
from 15 vertices with no vertex buffer; with two rows it is five points and three triangles
from 9 vertices, and with one, a single triangle (`grassRows`). The spine
is a quadratic curve from the root, up, to a tip bent over by `Bend` and swayed by the same
wind noise `wind.glsl` gives meshes, kept to the blade's length so the wind bends rather than
stretches it. Seen edge on, the ribbon turns toward the camera and widens by up to 30% so it
never thins to nothing, and further off it turns fully, as a far blade stands for the ground
round it. Its normal is rounded across it and leans out from the clump's middle, so a clump
shades as one tuft, and further off it leans further up, so far blades shade like a lawn rather
than glinting one by one. `grass.vert` works out the blade at this frame's time and at last
frame's for the motion vectors, so anti-aliasing keeps swaying grass steady.

`grass.frag` writes the G-buffer as surfaces do: the colour runs from `BaseColor` at the root to
`TipColor` at the tip, yellowed, faded toward straw by dryness and scaled by brightness from
the tint, with the top quarter brightened. The root's colour is darkened by up to
`GRASS_ROOT_DARK` and its occlusion lowered where the blades round it stand thick. The
translucency goes negated into the clearcoat channel through the same
`foliageChannel` foliage uses, from `gbuffer_marks.glsl`,
so the lighting lets a low sun behind the grass shine through it. For foliage, `lighting.frag`
adds a forward-scattering term to that, `FOLIAGE_SCATTER` times the view's alignment with the
sun to the power `FOLIAGE_SCATTER_POWER`, so leaves and blades seen against a low sun glow
most. The blades draw two-sided, in a pass of their own over the G-buffer right after its own
draws, loading what they left, so the ground is already in the depth buffer. The marks before
and after that pass time it as "Grass blades". After the sun's cascades are drawn,
`SunShadows.Finish` draws the blades of the two nearer details over cascades 0 and 1
(`GrassStage.ShadowDetails` and `ShadowCascades`), one pass for each that loads what the
casters left, timed as "Grass shadows". Further cascades and the one-triangle
blades cast none, as their shadows would be under a texel. Only blades in the camera's view
were scattered, so a blade just off screen casts no shadow.

The descriptor set holds the uniforms, the planned squares, the blades, the indirect args and
the two ground maps, written through `Descriptors`. The buffers and maps are made the first
frame with grass and kept. The uniforms and squares sit in one buffer the CPU writes per frame in
flight; the blades and args are one device buffer shared by the frames. `Record` resets the
args by copying them from `ArgsStart`, a small buffer holding each detail's vertex count and no
instances, since WebGPU can't write a buffer from inside a command encoder. The copy waits for
last frame's indirect draws, and the scatter's dispatch is waited on by this frame's, so the
grass places no barriers of its own.

The grass draws through the GPU layer. `GrassPipelines` makes its three draw pipelines through
the layer, with the frame's group, the materials' layout, adopted, and the grass's own group layout
made by the layer, and makes the scatter a `ComputePass` with the same. Each ring slot has a bind group
of its own, made from that layout once the ground map is made, and every grass pipeline sets groups 0 to 2 itself, since its constants differ from
the scene's and Vulkan won't keep sets bound across layouts that differ.
`GrassTargets` makes the blades, the args, `ArgsStart` and the two ground maps through the layer, which moves the maps
in and out of their passes and leaves them resting ready to sample. The ground map is a pass with both maps cleared first.

`RenderEffects.Grass` off, or no grass in the frame, leaves `Active` false and every step and
draw returns at once, so a frame without grass costs nothing. `RenderSettings.GrassDetail`, from
`MinGrassDetail` 0.25 to `MaxGrassDetail` 2, scales `GrassField.BaseRadii` (16, 36, 80 and 160
metres) and with them the detail distances. On the Super side, a `Grass` component reaches the view through `WorldFrame` as
`ModelOptions.Grass`, `DressedDraws` makes a `GrassDraw` for each shown part of the model, with
its `GrassMap`'s texture looked up on the GPU, and `FrameMaker` leaves them out when the switch is
off. The frame's buffers are reused, so grass allocates nothing per frame.

## Custom shaders

A surface shader is a game's own fragment shader for the G-buffer pass. It decides
what a surface is made of (colour, metalness, roughness, normal, glow), and lighting,
shadows and post-processing treat the result like any other surface. A shader can't
change how light behaves, which keeps every material consistent and keeps the benefit
of deferred rendering.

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

`materialSurface()` gives the surface the material's textures and values describe, so
a shader only changes what it cares about. A shader can also read `inUv`, `inPosition`
and `frame`. Each material carries eight `vec4`s in `shaderParameters`, four textures
read with `shaderTexture(slot, uv)` and four texture arrays read with
`shaderLayer(slot, uv, layer)`, where a fractional layer blends two layers. Unset slots
read white. A texture array comes from `Renderer.Assets.CreateTextureArray`, which stacks
same-sized images with the same mip count. Terrain uses this: one array of ground
colours, one of their normal maps, a splat texture in a slot and thresholds in the
parameters, as `examples/Terrain/Shaders/terrain.frag` shows. A game compiles
the shader with `glslc`, with `src/Rendition/Shaders` on the include path, and passes
the result to `Renderer.Assets.CreateSurfaceShader`, then sets `Material.Custom.Shader`. Importing
`src/Shaders.targets` does the compiling. `src/Rendition.Sample/Shaders/glow_bands.frag`
is a working example, shown by `--glow`.

Each shader adds a pair of pipelines to the G-buffer pass, built while loading. Picking
one in `Render` is an array lookup, so it allocates nothing.

A shader that includes `channels.glsl` reads a generated mesh's channels at input locations 11 to 14.
`ShaderLayout.HighestInput` finds that in the SPIR-V, and its pipelines are built with `gbuffer_channels.vert` and `SceneDraws.ChannelVertices` instead.
That vertex shader is `gbuffer.vert` with `SURFACE_CHANNELS` defined: both include `gbuffer_vertex.glsl`, so positions match the depth-only pass to the bit.
The channels are a second vertex buffer of 64 bytes a vertex, `Mesh.ChannelBuffer`, bound at slot 1 whenever a mesh that has one is bound.
They stay out of `Vertex`, so meshes without them, shadows and ray tracing pay nothing.
Only meshes drawn with such a shader need them, which `ItemUploads` checks through `SurfaceShaderHandle.ReadsChannels`.
On the web, the four outputs bring the scene's inter-stage variables to 15 of WebGPU's default 16.

## Height and detail maps

`materialSurface()` moves the UV by the height map before it reads anything, using
parallax occlusion mapping: it steps along the view ray in tangent space until the ray
drops below the height field, then interpolates between the last two steps to find where
it crossed. Grazing views take more steps, from 8 looking straight on to 32 edge on, and
the view's slope is clamped at 0.1 so the slide can't run off to infinity at the horizon.
`HeightDepth` is in metres, so the shader turns it into UV units with the surface's UV
density, found from the screen derivatives of `inPosition` and `inUv` (`uvPerMetre` in
`surface.glsl`). A box and a plane built with the same `uvPerMetre` then sink the same
depth whatever their size. Every texture read after the shift uses `textureGrad` with the
derivatives of the original UV, because the shifted UV jumps at the edges of the grooves
and plain `texture` would pick the wrong mip there, which shows as a speckled outline.
The derivatives are taken before any branch, as GLSL needs them in uniform control flow.

The effect fades out between 15 and 25 metres from the camera: past that a groove is a
pixel or two and the normal map carries it, and the steps would cost a full-screen pass
of texture reads for nothing. A material without a height map gets white and a depth of
0, and returns at once.

A graph material's height map is its graph's own `Height`, `Depth` deep, so its mortar
and grooves sink in without a rule naming a texture. A detail graph is run like the main
one. Its normal map goes in as the detail normal, and its colour as a grey detail colour,
each pixel's linear brightness divided by the image's average and scaled to 128, which the
shader reads as 1. `DetailScale` defaults to the main graph's `Width` over the detail's.

## Mask bakes

`MaskBaker` in `Super.Cook.Models` bakes a material's wear and dirt masks while its model
cooks. The cooker gathers every triangle of the material, across all its meshes, into one
`MeshData`, laid out by the second UV set (`Vertex.Uv2`: the file's `TEXCOORD_1` when it's
fit for a lightmap, or one the cooker [unwrapped](lightmaps.md#lightmap-uvs)), and bakes it into
one 1024-pixel RGBA texture, compressed as BC7. The first UV set can't hold masks, because
graph materials tile it in metres and many places share a texel.

Before baking, `MaskBaker.Problem` rasterizes the UV set and stops the cook at the first
texel two triangles cover, or a UV outside 0 to 1. A set that passed the lightmap check
passes this too, so it is a guard rather than a message a user sees. The check counts only texels well inside
a triangle, so neighbours that share an edge don't count as overlapping. The bake then
rasterizes again, and for each covered texel works out the point on the mesh and its face
normal, and traces rays against a `Bvh`, a median-split bounding volume hierarchy over the
triangles:

- Red is curvature. 16 rays run along the surface in every direction, once from 1 mm below
  it and once from 1 mm above. A ray from below that leaves through another face has found
  a convex edge, and one from above that meets another face a concave corner. Each hit
  counts more the closer it is, out to 2.5 cm, so a worn band is about 1 to 2 cm wide once
  the shader's threshold cuts its tail. How much the face turns counts from 20 degrees,
  fully at 45, so the shallow folds between a rough face's triangles, or a flat quad's
  diagonal, don't read as edges. The texel is 0.5 plus half of the strongest convex hit
  less the strongest concave one. This tells a stave's edge from its flat face whatever
  the mesh's normals are, where comparing vertex normals would miss a flat-shaded or split
  edge, or see every vertex of a smooth one alike.
- Green is the share of the sky the point sees: 64 cosine-weighted Hammersley rays, turned
  by a hash of the texel so neighbours don't band, out to 0.5 m against the material's
  meshes and the rest of the model. Only triangles of the rest whose bounds come within
  0.5 m of the material's bounds go into its `Bvh`, so a small material in a big model
  doesn't trace against all of it.
- Blue is the height above the lowest point of the texel's own mesh (the cooker's part,
  one node and material), over 0.3 m or the mesh's own height if that is less, up to 1. So
  each crate, stone and the barrel get dirt at their own foot, whatever stands lower in the
  same material, and a 10 cm stone darkens towards its base rather than all over.
- Alpha is the wear breakup: two octaves of value noise over the position, in cells of
  8 cm, pushed apart by a smoothstep from 0.35 to 0.65, so an edge is rubbed in patches
  and its two faces agree. It's baked rather than worked out in the shader, which has no
  object-space position.

Texels no triangle covers read as flat, open, high and fully broken up, (128, 255, 255, 255),
which is clean. Eight rings around each island take the average of their covered neighbours,
so bilinear filtering and the first mips at an island's edge read the island. The texture
is sampled with a clamp-to-edge sampler (the clamp sampler of the `BindlessSet` the table writes its slots into), so an island
at the border never filters in the opposite side. The sampler belongs to the texture, not the
material: `CreateModel` creates mask textures with `TextureEdges.Clamp`, and the slot's
descriptor is written once, so a texture another material tiles is never changed under it. Each texel is independent, so rows run
in parallel.

`applyLayers()` in `surface.glsl` runs inside `materialSurface()` after world variation, and
returns at once when `RenderEffects.WearAndDirt` is off. Wear is
`smoothstep(0.55, 0.8, red)` times alpha and its amount, and dirt is the larger of the
hollowness, `smoothstep(0.25, 0.75, 1 - green)`, and the nearness to the foot, `1 - blue`,
times its amount and `1 - wear`. The hollowness threshold keeps a face that only stands
beside a wall, such as the barrel's back, from greying all over. Each tints rather than covers: the colour mixes towards
`clamp(colour * layer * 2, 0, 1)`, with the layer colour turned from the rule's sRGB to
linear by the cook, so the grain under it stays, and its roughness mixes in unless that is
negative. A material without masks has amounts of 0 and returns before reading the
texture. The cook ignores `bakeMasks` on a transparent material, with a warning, since the
transparent pass doesn't apply the layers. The masks are in the model's `.rmodel` as
`MaterialMasks`, and in `GpuMaterial` as `MaskTexture`, `WearRoughness`, `DirtRoughness`,
`Wear` and `Dirt`, each layer a `vec4` of colour and amount. `Vertex` grew from 56 to 64 bytes for `Uv2`, which `gbuffer.vert` passes
on at location 4.

## Occlusion maps

A material's occlusion texture (`Material.Textures.Occlusion`) rides the channel the G-buffer
already had for it: the alpha of RT1, which `lighting.frag` multiplies into the screen-space
occlusion as `ao` before it darkens the environment, the probes and the bake and feeds
`specularOcclusion`. Before, every surface wrote 1 there, or `WATER_SIDE` for puddle water,
which still wins, since water lies open over the hollows. Direct light never reads it.

`materialSurface(uv)` reads the texture's red into the global `surfaceOcclusion`, as
`applyPuddles` sets `puddleWater`, and `waterSide()` in `writeSurface` writes it. A global
rather than a `Surface` field keeps every surface shader that builds its `Surface` by hand
(the Archer clearing, Terrain, and any game's) compiling and writing 1, where a new struct
field would be left undefined. With `MaterialFlags.OcclusionOnUv2` (bit 128,
`MATERIAL_OCCLUSION_UV2`) it reads `inUv2` with its own derivatives, which the height map
doesn't shift, since that layout isn't the colour's; otherwise it reads the parallax-moved
`uv` like the other textures. The flag comes from the draw's material, so the branch is
uniform and its derivatives are safe. With materials off the clay writes 1. A material
without a texture reads the white one, one extra fetch of a 1x1 texture.

`GpuMaterial.OcclusionTexture` goes after `dirt`, at byte 320, since the padding after
`MaskTexture` holds the glass's `softEdge`. std430 rounds the struct up to a whole 16 bytes,
so it grew from 320 to 336, and `GpuMaterial` pads the last 12 by hand (`EndPadding`). It's
the tenth of a material's own texture slots in `MaterialTable`, so destroying the material
frees it. On the C# side the first 48 bytes, the wear and dirt layers and the toon fields are
grouped as `GpuSurface`, `GpuLayers` and `GpuToon`; every field is four-byte aligned, so the
groups move no offset, which `GpuMaterialTests` checks field by field.

`ModelData.MaterialOcclusion` holds each material's occlusion texture, -1 for none, and is
empty when no material has one, like `MaterialShaders` and `MaterialMasks`. It isn't a field
of `ModelMaterial`, which the file writes as a raw array, and the file's version stays 14:
the occlusion is an optional section after the textures, a byte (`OcclusionSection`, 1) and
the array, which a model without occlusion leaves out. The reader takes one more byte after
the textures, and the end of the stream means there is none. A cooked model's bake id is the
hash of its file, so every model cooked before keeps its bytes, its ids and its bake. A
generated mesh's `BakeIdentity` likewise only hashes the occlusion texture when there is one.
`EdgesOf` clamps an occlusion texture on the second set, which is an atlas of islands like
the masks, and leaves one on the first set repeating.

The model cooker asks Assimp for a glTF material's occlusion as its `Lightmap` texture,
which is where Assimp's glTF importer files `occlusionTexture`, with the UV set from
`GetMaterialTexture`'s `uvindex`. `OcclusionWanted` settles the file, the set and a rule's
`occlusion`, `occlusionUv` and `noOcclusionMap` while the materials import, but the texture
is only added once `LightmapUvs.Make` has settled each material's second set. `LightmapUvs.Make` returns
the materials whose set it made (unwrapped or recalled), and `AddOcclusion` leaves out, with a
warning, an occlusion texture on the second set of one of those, so the image is never cooked
for nothing. `TextureCompression.Compress` takes the occlusion textures as BC4 in its `extra`
list, beside the masks as BC7, since they're named outside `ModelMaterial`.

A generated mesh's `WithLightmapUvs` throws rather than replace a `Uv2` its surface reads
occlusion through, which also covers `content.Mesh(..., isStatic: true)`.

## Toon shading and outlines

A toon or outlined pixel has to tell the deferred lighting which material it is, and the
G-buffer has no room for a shading-model id. Subsurface pixels already write their material's
index plus `SUBSURFACE_MARK` in RT2's alpha, so `writeSurface` marks toon (`MATERIAL_TOON`) and
outlined (`MATERIAL_OUTLINE`) materials the same way, and `lighting.frag` reads the flags of
the marked material: toon wins, and a pixel is subsurface only when the material has a radius
and subsurface isn't off. This is why a toon material loses clearcoat, foliage and
subsurface. `MATERIAL_TOON` is bit 16, set by `GpuMaterials` from `Material.Toon` rather than
from `MaterialFlags`, so a material can't be marked toon without its settings.

`GpuMaterial` grew from 336 to 352 bytes: `toonSteps`, `toonRamp` and a padding take the 12
bytes std430 left after `occlusionTexture`, and `toonRim` is a `vec4` after them. The ramp is
the tenth of a material's own texture slots. `toonSteps` is 0 when there is a ramp.

In the light loops the visibility (shadow map, contact shadow, mask) is worked out as before,
then `toonLight()` replaces `shade()`'s diffuse and specular with banded ones that already hold
it, and the visibility is set to 1 so it isn't applied twice. The bands are
`floor(k) - 1 + smoothstep(0, TOON_EDGE, fract(k))` with `k = arriving * steps + 1 -
TOON_FIRST_BAND`, so the first band starts just past the terminator and each edge is softened
over 4% of a band; a fixed softness, since derivatives aren't defined inside the light loops,
which `continue`. A ramp is read at `arriving`, kept half a texel inside its ends. The spot is
where GGX's distribution, scaled to 1 at its peak (`D * pi * alpha^2`), times the arriving
light passes 0.5, faded out between roughness 0.65 and 0.75. A toon pixel takes the
`Graphics.Lighting.Specular` off path (no environment reflection, metal drawn in its colour, f0 0), and
its soft light is read for the normal (0, 1, 0), so the environment adds one flat colour.

The outline is worked out in `lighting.frag` too, for marked pixels whose material has
`MATERIAL_OUTLINE`, before the underwater and fog code so both apply to it. `outlineCoverage`
looks at eight pixels `frame.outline.w` scene pixels away and draws the line where one is the
sky, lies more than 6% further from the camera, or has a normal more than about 41° off
(cosine 0.75). Distances come from each tap's position rebuilt through `inverseViewProjection`,
so it holds for any projection. Testing only further neighbours keeps the line on the
outlined surface's side of the silhouette. `Outlines.Pack` turns the view's thickness from the
picture's pixels to the scene's (`GBuffer.Extent.Width / FrameView.Width`). Reflection probe
captures draw no outlines. The two uniforms, `outline` and `outlineFade`, sit after
`flatReflection` in the frame block.

A cooked model keeps toon settings in a second optional section after the textures
(`ToonSection`, 2, after the occlusion's), an array of `(steps, ramp, rim)` with 0 steps for a
material that isn't toon, and its outline in `ModelMaterial.Flags`, so a model with neither
keeps its bytes and its bake ids. The reader reads sections until the stream ends. A generated
mesh's `BakeIdentity` hashes toon and outline only when the surface has them.

## Texture mips, roughness and compression

`TextureData.FromRgba` builds a texture's mips one level from the next with a separable
Kaiser-windowed sinc (radius 2 pixels of the smaller level, alpha 4), not a 2x2 box. A
box softens a little more at every level, so a distant wall blurs sooner than it needs to.
The filter wraps at the edges, as tiling textures do, filters colour in linear light, and
clamps the slight overshoot its negative lobes give at sharp steps. Normal maps are
renormalised after each level.

A cut-out's colour texture, and a surface texture its rule names, then keep their alpha
coverage (`CutoutCoverage.Keep`, after Castaño's coverage-preserving mipmaps, as in
The Witness). Filtering averages a thread a pixel wide with the clear pixels beside it, so a
few levels down its alpha is under the cutoff and it vanishes: a cobweb breaks into dots a
few metres away, and grass tips thin out. For each smaller level the cook scales alpha by
the factor that makes the share of pixels at or above the cutoff nearest the full-size
level's share. The share only grows with the factor, so a binary search over 0 to 255
(32 halvings) finds it, and the two ends it closes on are compared at the end, since the
share moves in whole pixels; 1 wins a tie. Counting goes through a 256-bin histogram of
the level's alpha bytes, with the same rounding the scaled bytes get, so the search is
cheap and the result deterministic. Each level is scaled from its filtered alpha, not from
the scaled level above, so the error doesn't build up. Colour and level 0 are left alone.

The cutoff a texture keeps is the material's cutoff over its colour's alpha
(`BaseColor.W`), since the shader cuts by the product. Only materials with an
`alphaCutoff`, from the rule or a glTF `MASK`, get it: blended, dithered and opaque
textures keep the filter's mips byte for byte, and a texture with no pixel past the cutoff,
or none below it, is left as it is. It's its own phase, `keep alpha coverage`, in
`--timings`. The cutoff is part of the shared-texture memo's key and of each model's
texture key, so one image cut at two cutoffs is two textures. The compressed-texture
step's key hashes every level's pixels, so a new cutoff misses it, and the model cooker's
version went to 16 so every model with a cutoff cooks again.

When the colour texture and the rule's surface texture both have alpha under 1 somewhere,
the shader cuts by their product, and each keeping its own coverage doesn't keep the
product's: over a surface alpha of 0.63 a thread the colour kept at just over a half falls
under a cutoff of a half. `ModelTextures.CutoutPartner` sees that both carry partial alpha,
and then only the colour is scaled, by the overload of `KeepAlphaCoverage` that takes a
partner, while the surface keeps the filter's mips. Its search is the same, but it counts
pixels whose product passes. For each partner byte p the least colour byte that passes is
`ceil(cutoff * 255 * 255 / p)`, and a 256 by 257 table of running counts, by colour byte
and by that threshold, answers how many pass at a scale with one look per colour byte. The
partner is read at the level that covers the same part of the surface, at the nearest
pixel, so the two may be different sizes. When either texture is opaque the product is the
other's alpha, and each keeping its own is exact, so that path is unchanged. The surface's
file hash is part of the colour's memo and texture keys, and the cooker's version went to 17.

![The cobweb in --leaves from about 6 m: left, filtered mips leave one dot of the web and thin the dry grass; right, mips that keep their coverage keep the threads and the grass](../media/alpha-coverage-mips.webp)

The model cooker then widens each surface texture's roughness by its normal map
(`RoughnessWidening.Widen`, after Toksvig 2004 and the vMF form of Han et al. 2007).
Each level's normals are the plain average of the full-size normals they cover, left
unnormalised, and the shorter that average, the more the bumps under the pixel disagree.
The length gives a von Mises-Fisher sharpness `κ = (3r - r³) / (1 - r²)`, whose slope
variance `2/κ` adds to the GGX alpha squared. A distant wall keeps the broad highlight
its bumps gave it up close, instead of turning smooth and shiny as the normals average
flat. Level 0 is left as it is, and a surface texture used with two normal maps is
widened by the first.

Last of all, after the checks that read pixels, `TextureCompression` block-compresses
every texture a material points to: normal maps as BC5, height maps as BC4, and colour,
surface, glow, detail colour and baked masks as BC7. `TextureData.Format` carries
the format through `ModelData` (which gained it in version 9) and the shared `RTEX` objects
(version 2) to `GpuTexture`, which picks the Vulkan format (sRGB for BC7 colour) and sizes
each level by 4x4 blocks.

Before it compresses, `BlockSize.Fit` scales a texture whose width or height isn't a multiple
of 4 to the nearest one (halfway goes down, so 4098 is 4096, and nothing is under 4). Vulkan
takes any size, but WebGPU refuses a BC texture whose first level isn't whole blocks; the
texture then fails, the bind group holding it fails, and every frame's commands with it, so
the Reef drew black because of the tuna's 4098-pixel eye and normal maps. Each level is
scaled bilinearly from the level of the same number, not rebuilt from the first, so what was
done to the levels, such as a cut-out's kept coverage, carries over. The step cache's reads
check against the fitted size. Uncompressed textures keep their size and pixels. The scaling
is `PixelScale.Bilinear` in `Super`, which the game also uses: an interface image is laid out
at the cooked texture's `SourceWidth` and `SourceHeight`, and `DecodePixels` scales its
decoded pixels back to that size, so a 6 by 3 icon stays 6 by 3 on screen and in `ReadPixels`.

BC4 and BC5 go through BCnEncoder.NET at its `Fast` quality, which measured within 0.05 dB of
`Balanced` on the Courtyard's normal and height maps. BC7 goes through the cook's own
`Bc7Encoder`, since BCnEncoder.NET's BC7 searches every mode and ran at under half a million
pixels a second, about 90% of a cold Courtyard cook. `Bc7Encoder` tries each 4x4 block in mode 6,
one RGBA line with 16 steps: the endpoints start at the ends of the block's principal axis
(power iteration on the covariance), each endpoint's shared low bit is picked from the four
pairs, and two rounds of least squares refit the endpoints to the indices chosen. A block
whose alpha isn't all 255 is also tried in mode 5, with each of its four rotations, which
puts one channel on a line of its own, since a mask's four channels vary apart. The one
with less squared error is written. A fully opaque block keeps alpha 255 exactly. It
runs block rows in parallel and is deterministic. On the Courtyard it is about 1 dB below
BCnEncoder.NET's `Balanced` for colour and surface textures (51.2 against 52.2 dB on the
bricks), and up to 1.5 dB below on masks' colour and 3.5 dB on their alpha, at a hundred or
more times the speed.
`Bc7Encoder.Version` goes up whenever its output changes, which misses the step cache.

`TextureCompression` and `Bc7Encoder` live in `Super.Cook`, in `Textures/`, so the models
cooker, the material cooker (`Super.Cook.Materials`) and the plain `TextureCooker` share
them. `Super.Cook` is the one project all three reference; a project of its own would only
have added a reference. The material and texture cookers build the full mip chain with
`TextureData.FromPixels`, the same Kaiser filter in linear light the game used to run at load,
and compress each level: a graph's `#color` (sRGB) and `#surface` as BC7, `#normal` as BC5 and
`#height` as BC4, red only, and a texture as BC7, or BC5 for a normal map. Neither keeps cut-out
coverage nor widens roughness, as the models cooker does, since neither knows a cutoff or a
normal map to widen by. Their versions fold in `Bc7Encoder.Version`, and their
`compressTextures` setting is in the cook key like any other.

They write cooked texture (`STEX`) version 2: magic, version, width, height, kind, a
normal-map byte, the `TextureFormat`, the number of levels, then each level largest first,
sized by `TextureData.LevelSize`. Version 3 is the same sampled nearest. A texture scaled to
whole blocks (see `BlockSize` below) adds 2 to the version and puts the width and height of
the image it was cooked from after the level count, as `SourceWidth` and `SourceHeight`. Only
such a texture writes them, so every other cooked texture kept its bytes, and the light bakes
that hash a model's shader textures stayed fresh. An RGBA8 texture has exactly one level, and
`CookedTexture.ToTextureData` builds its mips with `FromPixels` when it loads, as before; a
compressed one has the whole chain and is handed to the renderer as it is. Reading the header
checks the version, the format, the level count and that the length is exactly what they add up to,
so a version 1 file, or a cut-short one, says `<name> is not a current cooked texture. Cook
again.` The readers on the CPU decode instead: `CookedTexture.DecodePixels` runs level 0
through BCnEncoder.NET's decoder (which `Super` now references), copies BC4's red to green
and blue, and rebuilds a BC5 normal map's blue from red and green as the shaders do.
`GameImage.ReadPixels` uses it, and so does `ItemReads.LoadImage`, because interface
images build alpha-weighted mips with `ImageMips` that the cooked mips don't have. So a
compressed image is smaller on disk only, and is uploaded as RGBA8. The cooker can't tell an
image from a texture, since which one a file is depends on the code that loads it, so UI
images aren't left uncompressed by default; a game turns `compressTextures` off for them
with a rule, as Crafting does for `icons/**`.

On the GPU a BC5 texture samples blue as 0 and a BC4 one green and blue as 0. The built-in
shaders read normals through `normalFrom` and heights from red, and a surface shader that
reads a cooked normal map must use `normalFrom` too; the Archer clearing's ground did
`.xyz * 2.0 - 1.0` and went dark until it did. The plain texture cooker can't keep cut-out
coverage, because a cutoff belongs to a model's material and a `Surface` has none.

Compression would undo a cut-out's kept coverage. A few levels down, the filter leaves much
of a thin cut-out's alpha just either side of the cutoff, and BC7 moves alpha by a few
steps, so before this a strand pattern at a cutoff of 0.3
went from 20% passing to none on its 8 by 8 level, and a grid lost a tenth of its pixels at
64 by 64. So `TextureCompression` hands each cut-out texture its cutoff, the material's
cutoff over `BaseColor.W` as above, and compresses every level but the full-size one
through `CutoutEncoder`. The encoder is told the alpha byte the cutoff falls on, and
picks between mode 6 and mode 5, and among mode 5's rotations, by how many pixels' decoded
alpha lands on the other side of it first and by squared error second, since mode 6 ties
alpha to the colour's line and a colour gradient across a block drags it across the
cutoff. The level is then decoded with BCnEncoder.NET's decoder and its passing pixels
counted. When the count is more than 1% of the level's pixels from the uncompressed count,
or more than one pixel on a level under 100 pixels, the alpha is stretched away from the
cutoff, 2, 4, 8 and then 16 times its distance from it in bytes, encoded again, and the
first stretch near enough is kept, else the nearest. The stretch is about the cutoff itself
and keeps each byte on its side of the threshold, so which pixels pass is unchanged, and
so is where the cut falls between two pixels as the sampler blends them, unless a byte
hits 0 or 255. Only how far each byte sits from the cutoff grows, past what BC7's error
can carry back. The full-size level is left as it was, and its drift measured under 0.5%.
`TextureCompressionTests` checks the strand pattern at cutoffs of 0.3 and 0.5 from 128 by
128 down to 4 by 4: each level's passing pixels stay within 1% of the uncompressed count,
or 2 pixels on the small levels. The cutoff is part of the compressed-texture memo's key and
the step cache's key, and the model cooker's version went to 18.

A material whose colour and surface both carry alpha (above) keeps its product's coverage
through compression too. `CoverageClaims` sees both textures' partial alpha,
leaves the surface whole, so its alpha is encoded plainly and never stretched, and hands
the colour the uncompressed surface as its partner. Each pixel of the colour's level then
has its own threshold, `ceil(cutoff * 255 * 255 / p)` over the partner byte p under it, read
as `KeepAlphaCoverage` reads it, and the stretch is about each pixel's own cutoff in bytes,
so it keeps which products pass. The encoder's hint knows one threshold only, so it's left
out over a partner. Stretching the surface about the cutoff, as before, moved the product:
at a cutoff of 0.5, a colour alpha of 0.8 over a surface of 0.6 fails (0.48), but the surface
stretched twice from the cutoff reads 0.7 and the product passes. The partner's pixels go
in the step cache's key, and the model cooker's version went to 19. When two cut-out
materials want different coverage from one texture, the first one's is kept and the cook
warns, since one compressed texture can keep only one. The models cooker gives each cutoff
its own texture, so only a hand-built `ModelData` can do it.

Compressing is memoised on the shared `TextureData` it starts from, so an atlas a kit shares
is compressed once per process and its compressed copy is written and hashed once. A failed
compression isn't kept, so a watch cook tries it again. The memo goes by object, so it
misses textures each model makes for itself: a surface texture `WidenRoughness` widened,
graph textures and baked masks. Those are compressed once per model. Copies that come out
the same are still stored once, since objects go by the hash of their bytes. BC5 keeps only red and green,
so shaders rebuild the normal's z from them (`normalFrom` in `surface.glsl`) for every
normal map, compressed or not.

While TAA is on, the frame block's `mipBias` (`FrameUniforms.CountBlock.MipBias`) is -0.75 and every material read is biased by
it: `textureGrad` derivatives are scaled by `exp2(mipBias)` in `surface.glsl`, and plain
`texture` reads in surface shaders and glass take it as the bias argument. Each frame
alone would shimmer at that level, but TAA's jittered blend settles it. While FSR draws the
picture it is FSR's own rule instead, log2(scene width / window width) - 1: -1 at a render
scale of 1 and about -1.58 at 0.67. Probe captures
and frames with anti-aliasing off use 0. The finish pass's sharpening is
contrast-adaptive (after AMD's CAS): each neighbour's negative weight is the post
`Sharpen` times 0.2 times `sqrt(min(low, 1 - high) / high)` per channel, where `low` and
`high` are the darkest and brightest of the cross, then the result is normalised and
clamped to that range. Faint detail is sharpened most, and strong edges hardly at all.

`MaterialFlags.WorldVariation` multiplies the colour by a blend from `(0.8, 0.77, 0.74)`
to `1.1`, and the roughness by 1.08 down to 0.94, by two octaves of value noise over
`inPosition` (about 3 m and 0.8 m), so the variation never repeats with the UVs.
`MaterialFlags.Dithered` discards G-buffer pixels whose opacity is at or below a per-pixel
interleaved gradient noise threshold that moves each frame, and `shadow.frag` does the
same against its 4x4 ordered pattern, so TAA and the shadow filter average both into a soft fade. A dithered
surface writes its own normal and roughness where it draws, so the surface behind loses its
bumps there. A projected [decal](#decals) blends into what's under it instead.

`MaterialFlags.Puddles` runs `applyPuddles` at the end of `materialSurface(uv)`, so custom
surface shaders that start from it get wet too. It does nothing unless `frame.puddles.z` is 1,
which the renderer writes only when the view set a level and `RenderEffects.Puddles` is on;
the shader also checks `OFF_PUDDLES`. The surface height is `inPosition.y + (height - 1) *
heightDepth`, with the height map read at the parallax-shifted uv (white when the material has
no `heightDepth`). With `below = level - surfaceHeight`, water is `saturate(below / 0.003)`, so
the shore is 3 mm soft, and damp is `saturate(1 + below / band)`. Damp mixes the colour towards
its square and the roughness towards half; water then mixes in roughness 0.03, metalness 0, the
colour towards a turbid near-black brown, `PUDDLE_TURBID` (0.01, 0.0085, 0.006), by `saturate(below / 0.04)`,
so deep water hides the ground under it and what it reflects reads on a dark sheet, and a rippled up normal. The
ripples are two layers of the same value noise `worldVariation` uses, over x, z and time, 0.3 m
across at 0.4 Hz and 0.11 m at 0.9 Hz, each drifting a wavelength a cycle, whose slopes come
from forward differences and are scaled to a 1 mm wave. In the lighting pass water's f0 is
`WATER_F0` (0.02, in `common.glsl`) rather than the dielectric 0.04, and its colour is multiplied
by `1 - fresnelSchlick(nDotV, f0)` before any light, so the body shows only through what the
reflection leaves. The direct light's own `1 - F(v·h)` then stands for the light getting in.
The reflection is only about a quarter of the light from a standing eye (nDotV near 0.25), so
the body has to be this dark: at the old 0.045 the sunlit silt outshone the mirror several times over
and the puddle read as a grey lid. `Passes/Puddles.cs` does the height and wetness sums and
`WaterFresnel` and `WaterBody` for the tests, and `PuddleTests` reads `surface.glsl`,
`common.glsl` and `lighting.frag` to check the shader's constants and sums match it. The G-buffer gets the wet surface, so screen-space reflections, the
reflection probes and the sky give the water its mirror with no extra pass. The depth buffer
holds the ground under the water, though, and a reflection traced from there runs straight into
the sides of its own hollow and comes back as dark wet mud. So a pixel that is at least half
water sets `puddleWater`, and `writeSurface` writes `WATER_SIDE` (2) in RT1's w, where 1 or -1
says which side faces the camera. The lighting pass reads w above 1.5 as water: it moves the
pixel's position up its view ray to the level (`onWaterSurface`, which unprojects a second,
nearer point at the same uv so it works under any projection), and takes the screen-space
occlusion and bent normal as open, since the occlusion pass also saw only the hollow. Shadows,
lights, the trace, the probe's parallax and fog then all work from the water's surface. With
`RenderEffects.Materials` off, `writeSurface` runs `applyPuddles` on the plain clay with no
height map, so the clay still gets wet.

Wind moves vertices, so it lives in `wind.glsl`, which `gbuffer.vert` and `shadow.vert` both
include: the shadows sway with the mesh because the same sum runs in both. The frame block's
`wind` holds the way the wind blows, flattened onto the ground and scaled by its strength, in
xyz, and the gustiness in w; `Passes/Wind.cs` packs it, and sends all zero with no wind, a
calm or `RenderEffects.Wind` (bit 17) off, and the shader also checks `OFF_WIND`. A draw's push
constants carry the material's sway share (`DrawConstants.WindSway`, at 48) and its part's
lowest point in model space (`WindBase`, at 44, from `PartDetail.MinY`, which `MeshDetail` keeps
from the part's bounds). `DrawConstants` is 52 bytes of fields rounded up to 64, so the vec4 the
probe capture adds after it starts where its shader's block puts it. A share of 0, which every material has
unless it asks, skips the sum. `windSwayPlaced` puts the vertex's x and z with the base's y
through the copy's model matrix to find the foot in the world, so a copy that is moved, turned about the vertical
or scaled sways from its own foot, and the height above it, clamped to 1 m, is `h`. It takes
this frame's time; `windSwayPlacedAt` takes any time, and `gbuffer.vert` asks it at
`frame.previousTime` too, for where the vertex was last frame. The lean is
`downwind * strength * share * h² * gust`, with `gust = 1 - 0.8g + 0.8g * noise`, where the noise
is the same value noise as above but hashed with a PCG step so the C# and GLSL agree bit for
bit, over 3 m cells of x and z that scroll downwind at 0.15 m/s. The flutter, `0.02 * h *
min(strength / 0.25, 1) * sin(2π * 0.4 * time + dot(p, (3.1, 2.3, 2.7)))`, runs along the
diagonal between downwind and up, so a leaf bobs as well as sways, and doesn't scale with the
share. The sway is worked out from the world position before it moves, so it doesn't feed back
into itself, and the normal isn't bent: at these leans the lighting can't tell. `Wind.cs` does
the same sums for `WindTests`, which also reads `wind.glsl` to check its constants and lines
match.

A vertex can move no further than `strength * share` at a gust's peak plus the 0.02 m of
flutter, so culling grows a swaying draw's ball by that much, in world metres after its scale
(`WindReach`, which the renderer makes each frame from `Wind.Strength`, 0 with the switch off,
and `MaterialTable.SwayOf`). `DrawBalls` adds it to the ball a view tests for being seen, and to
the shadow casters' balls, which are the same ones, but not to the radius that picks a simpler
version. The glass bounds in `TransparentPass` add it too.

The detail colour divides by 128/255, so mid grey is neutral and the detail can lighten as
well as darken. The detail normal is laid over the surface's normal with reoriented normal
mapping (`blendNormals`), which keeps the detail following the larger bumps instead of
averaging them flat. Unset detail textures are a mid grey built-in texture (`Grey` in
`MaterialDefaults`) and the flat normal, and a `DetailScale` of 0 on the GPU skips the reads.

Each material owns eight texture slots now: colour, normal, surface, emissive, height,
detail colour, detail normal and the [wear and dirt masks](#mask-bakes), then the shader textures. `GpuMaterial` grew to 320
bytes; `GpuMaterialTests` checks the offsets against the std430 layout of `Material`
in `material.glsl`, so the two can't drift. The `.rmodel` format and the model cook version
are the ones in the asset pipeline section above, so existing models cook again.
