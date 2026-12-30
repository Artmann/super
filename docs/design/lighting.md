# Lighting design

How Rendition lights a surface: the BRDF, the environment and sky, fog, clouds and reflections.
Light probes, lightmaps and ray tracing have pages of their own: [probes](probes.md), [lightmaps](lightmaps.md) and [ray tracing](ray-tracing.md).

## The lighting pass and its parts

`lighting.frag` lights every pixel of the G-buffer in one full-screen pass.
`main()` reads the G-buffer and adds up the light; its larger parts live in files of their own:

- `lighting_bindings.glsl`: the G-buffer, frame and material bindings and the outputs.
- `lighting_shade.glsl`: the `Surface` the pass lights, occlusion helpers and `shade()`, one light's share.
- `lighting_atmosphere.glsl`: `nothingDrawn()` for the background, `throughAtmosphere()` for fog, haze and clouds over a lit pixel, and `underClouds()`.
- `sun_shadows.glsl`: the cascades, the soft shadow and the contact shadow.
- `lighting_reflections.glsl`: the probes', the planar mirror's and the traced reflection.
- `screen_occlusion.glsl`: reading back the ambient occlusion and its bounce.
- `toon.glsl`: cel shading and outlines.

Every part also checks at run time whether the frame uses it, but a branch that is never taken still costs registers, so fewer pixels are lit at once.
So `lighting_cuts.glsl` declares one specialization constant per part, and `LightingStage` builds a pipeline for each mix of them the frames ask for, keyed by `LightingParts`, through the shared [shader parts](rendition.md#shader-parts).
`LightingCuts.Kept` drops a part when the frame's switches leave it nothing to do: `SunShadows`, `ContactShadows`, `LocalLights`, `LightShadows`, `AmbientOcclusion`, `Specular`, `MultiscatterSpecular`, `Reflections`, `PlanarReflections`, `Haze`, `AerialPerspective`, `Clouds`, `Underwater`, `LightProbes`, `BakedLighting`, `EnvironmentLight` and `Puddles` each drop their own, the fog goes when both `Fog` and `VolumetricFog` are off, and the screen bounce with either `ScreenBounce` or `AmbientOcclusion`.
`soft_light.glsl` and `light_data.glsl` are read by shaders without parts too, so they take the constants only where `lighting_cuts.glsl` came before them.
Subsurface, toon shading and outlines are dropped while no live material has them (`MaterialTable.Looks`).
Without subsurface the pass writes nothing to the scattered light's target (`FullscreenPass`'s `written`), as writing a target as big as the picture costs memory traffic.
The target stays bound, since the shader still has the output.
The light response is dropped while the frame has no light limit and no daylight fade, and the area lights while it has none (`LocalLightShadows.InView`).
A view no point, spot or area light reaches is lit without any of the local lights' parts (`LightingCuts.WithoutLocalLights`).
Lights come into view and leave it all the time, so `LightingStage` makes that pipeline and the one with the lights together, and no frame waits as the first light appears.
A picture camera's own switches can't drop the light probes, the bakes or the puddles, which are settled once for the frame (`LightingCuts.ForPicture`).
The parts gain more together than one by one, as what counts is the most registers any path through the shader needs.
On a GTX 1650 at 1920x1080, a daylit frame with no light in view and no bounce, probes, bakes, environment light or puddles went from 2.04 to 0.87 ms without their parts, where leaving out any one of them gained at most 0.11.
Each constant is ANDed with the runtime check it guards, so the pipeline with every part kept is the shader as it was, and one without a part lights every pixel the same.
The one exception is `SoftShadows`: without it the suns' and the lights' shadows take a fixed filter instead of the soft one (see [Shadows](rendition.md)), passed to `shadowVisibility` and `localShadow` as their `soft` argument, since the other shaders that include `local_shadows.glsl` have no constants.
The first frame with a new mix waits while its pipeline is built, whether a switch, a material, an area light or a light response brought it.
The pipelines are kept until the renderer goes: a game sees only a few mixes, so none is let go.

Plain glass (`transparent.frag`) and particles (`particle.frag`) include `lighting_cuts.glsl` too, and guard the parts of it they have.
Glass has the local lights, specular light, multiscatter, fog and air; particles have the local lights, the view from under water, fog, haze and air.
`LightingCuts.ForGlass` and `ForParticles` keep every other part, so frames that differ only in parts a shader hasn't share its pipeline.
`TransparentPass` swaps the plain glass pipeline, shader 0, for the frame's mix before it draws, and `ParticlePass.Bind` takes the mix to pick its own.
Glass shaders a game adds have no constants, so they are built once.

### The local lights' shared sums

Every pixel works out every point and spot light in its cluster, or as many as a light limit lets through, so where many lights overlap the lighting costs lights times pixels.
At `LocalLightResolution.Half`, `shared_light.frag` runs before `lighting.frag`, into `LightingTargets.SharedLight`, half the scene's size each way, rounded up.
Each of its pixels stands for a block of four on screen and sums the lights for the block's first pixel, as `localDiffuseLight` in `shared_light.glsl`: each light's brightness there times the share its angle takes, wrap and shadow included, before the surface's colour and the screen's occlusion.
A light with a shadow map takes the direct share of the occlusion and one without takes all of it, so the two kinds are summed apart.
The target holds all of the light in rgb and, in alpha, the share of it by brightness that came from lights without a shadow map, which splits lights of one colour exactly and gives the two kinds the colour of the whole where they differ.
Alpha is -1 where nothing was drawn and on a lightmapped pixel, which weighs each light by its baked shadow mask.
The shadow filters take still noise there (`sharedShadowNoise`), since the pixels that share a sum change together and moving noise would make each block flicker.
The blend keeps the lights without a shadow map apart from the whole, as a cell's share is by its own brightness and shares of cells of different brightness don't average.

Foliage also takes light through it from behind, which a light limit doesn't count, so a cell of foliage sums that light in with the rest and holds two shares in alpha, from 2 up: in whole steps of a seventh the share from lights without a shadow map, and in the half above each step the share that is on its face.
A pixel of foliage takes only a cell of foliage as translucent as itself, and no other pixel takes one.
Under a light limit the pass fades the lights out and stops summing a cell as their own light on its face passes `lightLimitStop`, where the limit has bent most of the way to its most.
`lighting.frag` and `overhead_light.frag` fade and stop their own loops by the same count, the lights' light with its shadows and before occlusion, so the three agree.
A frame that fades its lights in daylight stops nothing, since the sums are made without the fade and couldn't count it, and neither does a cell of foliage, whose light from behind the limit doesn't count.
The fade to the stop is never narrower than the limit's most, so a limit with a knee of 1 shows no edge either.

`lighting.frag` shares the sums in `sharedLocalLight`, for a pixel that takes nothing of a light but its diffuse light, or that and the light through foliage: no specular, and not toon, subsurface, lightmapped or water.
A cell of foliage is only taken by foliage, and the other cells only by the rest.
It looks at the four cells round it, and reads where each cell's pixel is lit and its normal back from the G-buffer.
A cell lit within `SHARED_SAME_PLACE` of the pixel, facing the same way, has the pixel's own light, and the first one found is taken as it is.
That holds only for a surface lit somewhere other than where it is: one lit where it is has a place to every pixel, and close to the camera several cells fall within that distance, so there only the pixel's own cell is taken whole (`SHARED_OWN_CELL`) and the rest are blended, or the light would be a pixel out in blocks of four.
That is every pixel of a surface lit texel by texel (`lightSurfaceAt`) while a texel is at least two pixels wide, since a texel that wide always holds one of the four.
Failing that, the cells on the same surface within a pixel and a half are blended by how near they are, which is where a flat surface lit at its own place gets its light.
Facing the same way means within `SHARED_NORMAL`, a twelfth of a degree, which is what the normal target's rounding leaves between two pixels of a flat surface.
It can't be looser: a light that skims a surface changes fast with the normal, and at two and a half degrees a normal-mapped floor came out a tenth darker with dotted edges.
So a curved or normal-mapped surface shares nothing, and costs what it did at `Full`.
A pixel with no such cell, at an edge or beside something thin, falls through to the loop over the lights, as every pixel does at `Full`.

The sum carries no highlight, so the pass runs only for a frame with `Specular` off and `LocalLights` on, and `FrameTargets` makes the target the first time such a frame comes, one pixel big until then.
With specular off `shade()` still gives a light a sheen where it and the view both skim the surface, from the Fresnel term at a zero f0, and that depends on the view, so the sum leaves it out.
Where a rough wall mirrors the camera onto the light it is a large share of what the light gives; seen from above it is nothing.
A pixel that works its lights out must match the ones beside it that took a sum, so `lighting.frag` lights it as if seen from straight on (`surface.v = n`), where the term is nothing.
The lighting's part is the `SharedLocalLights` constant, which `LightingStage` cuts for a view without the sums, and the pass that sums them is built for the frame's mix of `LightShadows`, `SoftShadows` and `AreaLights`.
It doesn't run while no light reaches the view.
`GpuTimer` counts the pass as part of "Lighting".
Picture cameras and probe captures have no sums, and glass and particles light themselves as before.

## The BRDF

The BRDF is the formula for how much light a surface sends towards the eye.
`brdf.glsl` holds the one that `lighting.frag` and `transparent.frag` share.
For textured surfaces, `materialSurface` broadens base highlights where normals vary across a pixel.
It estimates slope variance from the two screen derivatives of the mapped world normal, assuming a one-pixel box filter.
The addition to squared GGX alpha is capped at 0.008 to limit softening on sharp bends.
This happens before puddles replace the normal and roughness and leaves the separate clearcoat lobe alone.

Each light uses GGX for the highlight's shape, height-correlated Smith visibility and Schlick Fresnel.
The environment uses a Lazarov and Karis curve fit (`environmentBrdf`), which gives a scale and a bias on f0, so no lookup texture is needed.

GGX only counts light that leaves after one bounce, so rough surfaces come out too dark.
`multiscatterCompensation` gives that light back, after Fdez-Agüera (2019).
The share a white surface reflects in one bounce is Ess = scale + bias, and specular is multiplied by 1 + f0 · (1 − Ess) / Ess.
Rough metals gain the most (up to about twice at full roughness), and dielectrics a few percent.
In this curve fit Ess comes to 1 − 0.55 · roughness at every angle, so the compensation doesn't change with the view.
A lookup texture of the true Ess would add that, and lift grazing angles a little more.
Both passes apply it to every light and to the environment reflection.
The clearcoat isn't compensated, since at its fixed 0.06 roughness Ess is close to 1.
`RenderEffects.MultiscatterSpecular` (bit 9, `OFF_MULTISCATTER_SPECULAR`) turns it off, from Super's `Graphics.Lighting.MultiscatterSpecular`.

## Environment lighting

The environment is the light that comes from all around: the sky, or a studio's walls.
`Renderer.SetEnvironment` describes it as colour bands plus up to eight glowing panels, and `EnvironmentMap` turns that into two cube maps.
One holds a blurred reflection per roughness step, and the other the soft light on matte surfaces.
Lighting then needs a single lookup per pixel.
The environment is generated rather than loaded from a photo, so a game can describe its own space and the softboxes can line up with the lights.

Panels appear only in reflections.
The direct lights already give their diffuse light, and baking it in too would count it twice and overexpose the scene.

### Drawing the cubes

`EnvironmentMap.Record` writes a whole update into a command buffer, with barriers on both sides, so it can go in a frame without waiting for the GPU.
`EnvironmentPrefilter` records the draws and filters, each through a `CubeShader`.

`environment.comp` draws three cubes directly:

- A private 256² source cube: the bands or the clear sky, with the panels, but without the sun's disc or the clouds.
- Mip 0 of the reflection cube, with the disc and the clouds.
- The 64² `Sky` cube: no panels and no disc, but with the clouds, so the soft light greys under them.

The source and sky cubes get their mips from `MipDraws`, which halves each mip from the one above (see [Mips by drawing](gpu-layer.md#mips-by-drawing)).
`environment_filter.comp` then filters the rest from those mip chains by filtered importance sampling (Colbert and Křivánek).
Each sample reads its source at `lod = max(0.5 · log2(Ωs / Ωp), 0)`, where `Ωs = 1 / (N · pdf)` is the sample's share of the sphere and `Ωp = 4π / (6 · size²)` a source texel's.
So a few samples read pre-blurred texels instead of many reading sharp ones.
The paper adds 1 to the lod, but against a 4096-sample reference that over-blurred the rough mips, so the bias here is 0.
Reflection mips 1 to 5 use GGX with V = N at roughness `mip / 5` and `pdf = D / 4`.
They take 32 samples at mip 1, doubling each level to 512 at mip 5, since rougher lobes cover more of the sphere and the smaller mips cost the same in all.
The irradiance cube takes 256 cosine-weighted samples of the sky cube, `pdf = cos θ / π`.
Because the rough reflections are filtered from the source cube, they have no clouds (see "Clouds" below).

### Spreading an update over frames

A whole update costs about twice what a frame can spare, so a frame doesn't redraw it all.
After a change, `RecordFrame` draws everything but the rough reflections, plus the first of three slices of them: mip 1, then mips 2 to 4, then mip 5, which cost about the same.
`RoughSlices` keeps track of whose turn it is, and each later `RecordFrame` draws the next slice from the source cube the change drew.
A sky that changes every frame keeps the slices turning, so each rough mip is at most three frames old.
The lag doesn't show in practice, since the scene under a moving sky changes very little from one frame to the next.

The renderer keeps the description and the clear sky, marks the environment pending when either changes, and records `RecordFrame` in the next frame's command buffer, right after the GPU timer starts, as the "Sky" pass.
While the sky holds still, each frame records the next slice until all three are done.
A change still pending at the very first frame records every level at once instead, so a sky set before the first frame, and a screenshot of it, never show the default studio in the rough reflections.
The bake slice and chunk copies recorded earlier in that frame still read the previous sky, a frame behind.

`Bake` is `SetDescription` plus `Record`, every level at once, in a submit that waits; tests use it.
Paths that draw outside a frame (a blocking bake, the constructor) call `EnvironmentSky.Flush`, which records the whole update in its own submit and waits when anything is pending or slices are left.
`Flat` trails a frame or two, since it reads what the GPU last finished, and its reflection half reads mip 5, so it can trail the last slice.
`Sky` is a view of the sky cube's first mip only, which is what the light probes, reflection probe captures and `SkySh` read.
A reflection probe capture is recorded after the frame's sky update, so it sees the new sky.

Super keeps one set of bands (from water first, then the sky, then the plain studio) and sets them again only when they change.
So a steady sky costs nothing per frame, and a sky animated every frame costs one slice a frame, with no wait.

### The background

`FrameView.Environment.ShowAsBackground` draws the reflection cube, times `Environment.Intensity`, as the background instead of the flat `Background.Radiance`.
The distance fade then mixes towards the cube in the direction of the view, so a far hill melts into the sky just behind it rather than into one grey.
Super's `view.Surroundings.Sky` turns it on, unless `view.Surroundings.Background` sets a colour too; the studio and underwater views leave it off.
A `Background.FadeColor` overrides both backgrounds.
`Background.FadeOrigin` measures the fade across the ground from that point instead of from the camera, so a tall tree fades no sooner than the ground it stands on.
The direction used to look up the cube still comes from the camera.

### The clear sky

`FrameView.Environment.Sky.Turbidity` above zero swaps the bands above the horizon for a physical sky.
It follows Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique" (2020), in `Shaders/atmosphere.glsl`.
Distances are in kilometres: a planet of 6360 km with 100 km of air, Rayleigh scattering falling off over 8 km, ozone in a tent 15 km either side of 25 km, and an aerosol falling off over 1.2 km.
Turbidity is how hazy the air is, and it sets the aerosol.
Ångström's β = 0.04608T − 0.04586, as Preetham relates them, gives the optical depth at 550 nm τ = β·0.55^-1.3, spread so straight up has that depth, nine tenths of it scattering.

`Vulkan/SkyAtmosphere.cs` draws three rgba16f tables, each with its own compute shader:

- The transmittance (256 × 64), redrawn only when the turbidity changes.
- The light scattered many times (32 × 32), also redrawn only when the turbidity changes.
- The sky seen from 50 m up (192 × 108, Hillaire's sky-view table with its horizon packed tight), redrawn on every sky change.

The tables stay in the `General` layout.
`environment.comp` reads the sky-view table through binding 2 of the cube shaders' layout, which every cube has, and adds `NIGHT_GLOW`, a faint blue that keeps night from going black.
`SOLAR_STRENGTH` (13) is the sun at the top of the air in the renderer's units, where a sun light of about 8 is the real 100 klux.
It was chosen so a turbidity-3 sky with the sun 60° up keeps the average brightness the examples' exposures were tuned for.
`Passes/Atmosphere.cs` holds the transmittance and the aerosol in C#, so tests can check them against hand-worked values.

`Passes/SkyModel.cs` picks the sun: the shadow-casting light among the frame's first `MaxLights`, else the first light.
It skips a light aimed at `AnalyticSky.Moon` (a dot product above 0.99999), and falls back to the first light when every light is, so a game's moonlight casting the night's shadows doesn't move the sky.

`SkyModel.Tinted` multiplies that sun's radiance by `Atmosphere.SunTint`: its transmittance through the air divided by the transmittance at 60° up, faded out over the disc's radius as it sets.
The renderer's public `Render`, `Bake` and `BakeChunk` pass the tinted view on, so the lighting, shadows, probes, bakes and disc all see one sun.
The copy lives in a buffer the renderer keeps, so it allocates nothing per frame.
The lighting hashes need nothing new, since the tint follows from the turbidity, the light and `LightAngle`, which they already cover.
Below the horizon the bake fades from the sky at the horizon into the floor band.
`EnvironmentUniforms.Floor.W` scales that band by `Atmosphere.GroundLight`: the tinted sun on a level floor plus a quarter as much from the sky, 1 at 60° up and never under 0.002, so `Ground` darkens through dusk.

#### Aerial perspective

Far surfaces fade into the air through `throughAir()` in `sky.glsl`, in closed form for air of one density, the ground's, all the way.
The result is the surface times exp(−σd), plus the sun's light and the sky's average (`flatIrradiance` times the environment intensity) scattered towards the eye times (1 − exp(−σd))/σ.
The frame uniforms carry it as `airExtinction` (per metre, and the aerosol's scattering) and `airSun` (the sunlight reaching the air from `Atmosphere.Air`, and w = 1 when the fade is on).
`SkyModel.AirShows` turns it off under a view's own haze, which takes precedence even while `RenderEffects.Haze` hides it, and with `RenderEffects.AerialPerspective` off.
The gradient sky has no air.
Reflection probe captures leave it out, as they leave out the haze.
The lighting pass, glass and particles apply it after the height fog.

#### The sun's disc

The disc is `LightAngle` across (a diameter), and as bright as the light's radiance spread over its solid angle, 4π sin²(r/2) for radius r.
It is held at `SkyModel.MaxDiscRadiance` (30000) because the render targets are half floats and bloom adds to it.
A short smoothstep edge keeps it from aliasing.

The bake adds the disc only to mip 0 of the reflection cube.
The rough mips, the irradiance cube and `EnvironmentMap.Sky` keep the glow round the sun but not the disc, because the direct light already gives its highlight and diffuse light.
A disc there would count it twice and turn into specks in the prefiltered mips.
`reflection_sky.comp`, which fills a reflection probe capture's sky, leaves it out for the same reason.
The background reads `EnvironmentMap.Background`, the prefilter's source cube, which has no disc, and adds the disc per pixel from `sunDisc`.
So the disc stays sharp at any resolution and sinks behind the horizon with the sun.
What hazy surfaces, fog and particles fade into, `skyBehind()`, is that same cube, since mip 0's disc would show through a distant hill as a hot spot for bloom to spread.
`SkyModel.Sun` holds a turbidity above zero to 1.7 to 10, the range `SkySettings` takes.

The frame uniforms carry `skySun` (towards the sun, and the turbidity) and `sunDisc` (its radiance, and the cosine of its radius).
Each frame the renderer compares `SkyModel.Sun` with what it last baked, and on a change marks the environment pending with the same bands.
So moving the sun under a clear sky updates the sky every frame without waiting.
That doesn't bump the environment version, since the lighting hashes that decide when probes recapture already cover the turbidity, the lights and `LightAngle`.
The uniforms take `skySun` and `sunDisc` from the baked `SkySun`, not from the view being drawn, so a frame drawn again without a baked sun keeps the sky's sun (see [Each frame's bakes](bakes.md#each-frames-bakes)).

#### The moon and stars

The moon and the stars are drawn only in the background, per pixel in `nothingDrawn()` (`lighting_atmosphere.glsl`) next to the disc.
They are never baked into the environment's cubes, so they cost nothing in reflections or probes and changing them rebuilds nothing.

`SkyModel.Night` fills three frame uniforms after `airSun`:

- `moon`: towards it, and w = 1 when there is one.
- `moonRadiance`: `SkyModel.MoonRadiance` times `Atmosphere.SunTint` for the moon's direction, so it reddens low and goes out below the horizon like the sun.
- `stars`: x is the brightest star's peak, `SkyModel.StarBrightness` faded in by a smoothstep on the sun's elevation from −`StarsAppear` to −`StarsFull`, and y is the rotation.

All three are zero under a gradient sky, and reflection probe captures draw none of them.
`HideStars` and `RenderEffects.Stars` zero only x.

`moonDisc()` in `sky.glsl` treats the moon as a ball of radius `MOON_RADIUS`, which must match `SkyModel.MoonAngularRadius`.
It is lit by `skySun` with a little earthshine, and has three soft dark seas fixed to its face.
`starLight()` turns the direction about y and cuts the sky into a 120-per-unit grid of cells, and a hashed 4% of cells hold one star kept off the cell's edges.
Each star is a Gaussian at least 0.7 pixels wide whose peak drops as it widens, so its total light, and its look, holds as the view zooms or moves.
The pixel's width comes from the direction one pixel over, since `fwidth` is undefined in a branch only some pixels take.

### Photographed skies

`Super.Cook/Cookers/SkyCooker.cs` turns an equirectangular `.hdr` into `SkyImageData`, a data part: six faces 256 texels across with every mip.
`FromEquirect` makes them as rgba16f, and `Compress` then encodes every level with `Bc6hEncoder`, the encoder the light bakes use, unless the sky's `compressTextures` is off.
That takes a sky from 4.2 MB to 0.5 MB, on disk and on the GPU.
A BC6H level is whole 4 × 4 blocks, so the 2 and 1 texel levels sit in the top left corner of one block, where the GPU reads them, with their last row and column repeated to fill it.
`EnvironmentSky.Create` takes faces that are all rgba16f or all BC6H.
The faces are laid out like `cubeDirection` in `environment.comp` (`SkyImageData.FaceDirection`), with the picture's middle towards −Z.
Each face texel averages a 4 × 4 grid of bilinear reads of the picture.

Before that, the cooker finds the sun, so it can be drawn as a sharp disc and lit as a direct light.
It takes the brightest texel, if it is over 20 times the picture's mean, and every texel within 5° of it that is over 10 times the mean.
The patch's light above the mean of the ring out to 7° becomes a disc as wide as the patch, spread evenly over it (clamped to 65504 for half floats).
The disc's direction is the centre of that light, and the patch is cut down to the ring's level.
`SkyImageData.ReadSunDirection` reads only the header, so `content.Sky` knows the sun's direction without loading the faces.

`EnvironmentSky` keeps each `CreateSkyImage` cube in its list of images with its sun and an XxHash64 of its texels, and frees them only when it is disposed.
`SkyModel.Photographed` gives a `SkySun` with turbidity 0, the sun turned by the rotation, its disc scaled by 2^exposure and clamped to 30000, and the image, rotation and scale.
`EnvironmentUniforms` writes these to the Environment block's `image` (1, cos, sin, scale).

The cube sits in binding 3 of every cube shader's layout.
While no image is set, `EnvironmentPrefilter` binds `_noImage`, a one-texel black cube, so the layout never changes.
Binding 4 holds the clouds' weather map, which `SceneLighting` makes first, in a `CloudNoise`, and hands to `EnvironmentSky` (see "Clouds" below).
Swapping the image rewrites that binding, so `EnvironmentSky.Follow` waits for the device to go idle first.
Turning or brightening the image is an ordinary sky change.

`photographed()` turns the direction, reads the mip whose texels are about as wide as the target's, and adds the disc only where `draw.disc` is 1.
So the sun shows in the sharp level and, through `nothingDrawn()`, behind the scene, while the direct light gives everything else.
`EnvironmentHash`, `Reflections.LightingHash` and `ProbeLightingKey` include the content hash or handle, the rotation and the exposure, so the bakes and probes see a new picture.

### Height fog

Height fog is thick near the ground and thins with height.
`fog.glsl` holds the fog that `lighting.frag`, `transparent.frag` and `particle.frag` apply after lighting, before the haze.

The density is `d·exp(-k(y - h))`.
Along a ray between heights y₀ and y₁ over length L, the optical depth has a closed form, `d·L·(exp(-k(y₀ - h)) - exp(-k(y₁ - h)))/(k(y₁ - y₀))`.
The code takes it from the lower end y_low, as `d·exp(-k(y_low - h))·L·(1 - exp(-x))/x` with x = k|y₁ - y₀|.
That's because the plain difference breaks in floats: high above the fog both terms round badly, and far below it both overflow, giving NaN either way.
Here the share `(1 - exp(-x))/x` stays in (0, 1], so the depth is at worst 0 or infinite.
A ray with x under 1e-4 is taken as level, `d·exp(-k(y_low - h))·L`, which is off by under 0.005%.
`Passes/Fog.cs` holds the same sum in C# (`Fog.Transmittance`) for the tests.

A surface keeps its light times the transmittance T and gains the fog's colour times 1 - T.
The light held apart for the subsurface blur is dimmed by T too.
Glass adds the fog's colour times its coverage, since what shows through it was already fogged when the opaque scene was lit.
Particles add it before their premultiply.
The fog's colour is `skyBehind()` in the view direction lifted to the horizon (so no disc and no ground), plus `SunScatter` times each sun's radiance times `pow(max(dot(view, sun), 0), 8)`.
The sky background itself gets none.

The frame uniforms carry `fog` (density, height, falloff, sun scatter).
`Fog.Pack` zeroes it with `RenderEffects.Fog` off and under water, and a density of 0 makes every shader skip the fog.

Light probes and reflection probes capture clear air (`probe_capture.frag` and `reflection_capture.frag` have no fog).
Fog belongs to the view that looks through it, not to the light in the scene.
That is why the fog is in neither the light probes' lighting key nor `Reflections.LightingHash`, and changing it recaptures nothing.

Two limits follow from where the fog is drawn:

- Screen-space reflections read the previous finished frame, which is already fogged, so reflections get a little too much fog.
- The sky background gets no plain fog, so the sun's glow shows on geometry seen against the sun but not on the open sky beside it, and a silhouette can look brighter than the sky round it. With volumetric fog on, the sky does get the volume's light, so this only shows past `VolumetricDistance`.

### Fog scattering

`FogScatterPass` blurs what's seen through the fog by `FogSettings.Scattering`, standing in for light that scatters more than once.
It works on the lit HDR scene at the scene's size, after glass and particles and before anti-aliasing, in three steps:

1. `fog_scatter_gather.frag` writes a half-size image of each pixel's light times the share the fog turned aside, with that share in alpha. A share is 1 - T, where T is what `fogKept()` in `fog.glsl` lets through, plain and volumetric fog together.
2. A `BlurChain`, the same chain of halvings and regrowings bloom uses, spreads that image wide. It halves until the image is about 16 pixels high, so the blur covers the same share of the picture at any resolution.
3. `fog_scatter_combine.frag` divides the blurred light by the blurred alpha, and blends it over each pixel by `Scattering` times that pixel's own share.

Weighing the light by its share keeps a near, clear thing from bleeding into the fog behind it, and the last blend keeps the fog's blur off the near thing.
The blend replaces light instead of adding it, so an even picture stays as it is.
The sky counts as 1000 metres off.
Light is clamped at 20 before it's weighed, as in bloom, so one very bright pixel doesn't flicker.

`ViewState.TakePost` decides whether a view scatters.
It doesn't when the strength is 0, when there's no fog and no fog volume, under water, or in a debug view of plain colours.
The images are made by the first frame that scatters, so a game without it spends no memory on them.
`RenderEffects` has no bit left for a switch, so with `GraphicsAtmosphere.FogScattering` off `FrameMaker` hands the renderer a strength of 0.
Each picture camera runs the pass on its own picture, by the plain fog alone.

`GpuTimer` reports the window's pass as "Fog scattering", between "Glass and particles" and "Anti-aliasing".

### Volumetric fog

Near the camera the fog is worked out in a froxel grid instead of in closed form.
A froxel is a cell of a grid laid over the view: a few pixels across, and a slice of depth deep.
Working fog out per cell lets shadows cut shafts through it and lets lights glow in it.
`Passes/VolumetricFog.cs` holds the grid's size and what the frame uniforms get, and `Vulkan/VolumetricFogVolume.cs` the GPU side.

The grid has one cell per c×c scene pixels (after render scale, rounded up) and S slices.
c is `Renderer.Settings.VolumetricFogCellSize` (4 to 32, 8 by default) and S is `Renderer.Settings.VolumetricFogSlices` (16 to 128, 64 by default).
Slice boundary i lies at view depth `n·(f/n)^(i/S)`, where f is `VolumetricDistance` and n, where the exponential split starts, is the smaller of 1 m and f/2.
Cell 0 runs from the camera to boundary 1, and every other cell from its boundary to the next.
So the first cell is one deep block (0 to about 1.06 m at the default reach of 48 and 64 slices), and past it the slices are thin and grow with distance.
Fog within a metre of the eye is too thin to show detail, and the first cell's light is faded in linearly from the camera (see `fogInFront()` below), so one cell is enough there.

The frame uniforms carry `volumetric` (reach, n, anisotropy, and 1 when last frame's volume can be used), right after `curve`, and then `volumetricGrid` (S, c, the number of fog volumes).
The shaders read S from there; the cell size reaches them only through the images' size.
`VolumetricFog.Pack` zeroes it, which makes every shader take the plain path, in these cases:

- `RenderEffects.VolumetricFog` is off.
- The distance is 0.
- A probe is being captured.
- There is nothing to draw: neither a scene fog with density (and `RenderEffects.Fog` on) nor a fog volume (and `RenderEffects.FogVolumes` on).

Under water (see "Under water" below) the reach is `UnderwaterSettings.ShaftDistance` instead of `VolumetricDistance`, and the volume is drawn with or without fog, since it holds the water.

Three rgba16f 3D images, about 35 MB at 1600×900, stay in the general layout for good.
They are made the first time a frame draws the fog, at the scene's size, and remade with it.
A change of cell size or slice count remakes them after a device wait, which drops the history.
Turning `RenderEffects.VolumetricFog` off, or both `RenderEffects.Fog` and `RenderEffects.FogVolumes`, frees them after a device wait, and turning one on again makes them anew with no history.
Without them, binding 8 of the frame group holds a 1×1×1 texel of (0, 0, 0, 1), which lets everything through.

Two passes run after the shadow maps and the cluster lists, before the lighting pass, and the shadow maps' barriers list the compute stage among their readers.
`GpuTimer` reports the two together as "Volumetric fog", and the light lists before them as "Light clusters".
The cost grows with the cell count, so a larger `Graphics.Atmosphere.VolumetricFogCellSize` or fewer `VolumetricFogSlices` is the first thing to try when the fog is slow.
It also grows with the number of fog volumes, as each cell sums every one.

#### Injecting light

`volumetric_inject.comp` writes one of two injected volumes and reads the other as history.
For each cell it finds the view ray through the cell's centre from `inverseViewProjection` (two points unprojected, so a parallel view works too).
It picks a depth inside the cell from a 3-bit reversed counter of `frameNumber`, the base-2 van der Corput sequence of 8, so a fixed frame number gives the same points.

It stores the extinction σ in alpha, per metre, and in rgb the light scattered towards the camera per metre, σ_s·L.
σ is the height fog's `fogDensity()` plus each fog volume's density there (see "Fog volumes" below).
σ_s is the same sum with each volume's density times its colour, so height fog scatters what it stops, and a coloured volume stops every colour but scatters only its own.
When σ is 0 the cell skips the lights.

L, the light at the cell, is the sum of:

- The ambient light, `fogAmbient()`.
- Each sun's radiance times one tap of its shadow cascade times the Henyey-Greenstein phase of the angle between the view ray and the sun. The sun's shadow in air fades out with distance as the surfaces' does.
- With soft shadows and cells at most eight pixels wide, local shadow visibility averages four comparisons clamped to the tile.
  Two opposite pairs rotate over eight frames at a projected radius capped at two percent of the tile width.
  Larger cells, hard shadows and non-fog captures use a single comparison.
- Each point and spot light from the cell's cluster, times `localLightReaching()`, its shadow tile visibility (`localShadowInAir`), its `Volumetric` strength (`fade.z` in `light_data.glsl`) and the phase.

`fogAmbient()` is `probeAirLight()` from `probes.glsl`: the probe sum with its `air` flag set.
Each probe's irradiance is the mean of facing up and facing down, which is E/π, so it reads the radiance of an even sky; the air scatters the same every way, so no 1/π is needed.
Air has no surface, so the flag also drops the sum's facing weight and its push along the normal, which halves the atlas reads.
The soft light changes little across a few cells, since probes are a metre or more apart.
So each invocation lights a block of 2×2 cells (`BLOCK`, matched by `InjectBlock` in `VolumetricFogVolume`, which dispatches groups of 16×16 cells) and finds the ambient once for them, on the block's middle ray at the first cell's depth that has air to light.
It reads the probe atlases at set 1 bindings 11 and 12 (`PROBE_ATLAS_SET 1`) when the frame has a probe volume or cascades.
Where no probe answers, it falls back to the sky light `fogSkyLight()`, the plain fog's colour without its sun glow.
The probe counts are zero while a probe is captured, so the fallback covers that too, though the fog is off then anyway.
Cells that straddle a wall take light from probes on both sides, so fog touching a closed room's wall leaks a cell's width of the outside light.

Then the cell's world point is projected with `previousViewProjection`.
If it lands on screen and inside last frame's slices, the history at that spot is blended in at 90%.
Off screen, outside the slices, or on the first frame after the fog was skipped, the new value stands alone.

#### Summing along the view

`volumetric_integrate.comp` walks each column front to back.
A cell's length in metres is its depth span times the length of the ray's per-unit-depth step, and its transmittance is `exp(-σ·L)`.
It adds `kept·rgb·(1 - T)/σ`, the cell's scattered light summed through its own depth, or `kept·rgb·L` when σ is below 1e-6.
For height fog, where rgb is σ times the light, that is the plain fog's rule of colour times what is hidden.
Texel i of the result holds the light in front of, and the transmittance to, the far side of cell i.

#### Under water

Under water the volume holds the water near the camera, and the shafts of light are cells of it, so the sun's shadow cuts them.
The height fog's uniforms are zeroed under water, so σ is only the fog volumes'.
Inject adds `waterInScatter()` to every cell's rgb whatever σ is:

- The water's own light, `waterAbsorption·waterColor(towards)`, which summed through the water gives the closed form's tint.
- With `ShaftStrength` above 0 and a light, the shafts: `ShaftStrength` times the caustic pattern at `SHAFT_PATTERN_SCALE` traced up to the surface, one tap of the sun's shadow in air, `0.5 + 0.5·dot(towards, l)` and `waterAbsorbed()` over the way down, in the shallow colour.

Integrate keeps a transmittance per channel for its running light, with σ plus the water's absorption, since water stops red, green and blue differently.
It stores in alpha only the fog volumes' share, `exp(-Σσ·L)`, as readers work the water's own share out from the distance.

`throughWater()` reads the volume at the point and returns `near.rgb + near.a·(color·kept + waterColor·(keptAtReach - kept))`.
kept is `waterAbsorbed()` over the whole distance and keptAtReach over the part inside the reach, so past the reach the closed form's tint carries on from where the volume ends.
Inside the reach keptAtReach equals kept, and only the volume's light is added.
With the volume off it is the closed form, with no shafts.
`fogInFront()` takes the plain path under water, which is clear, so glass and particles look the same either way.
Particles leave out the shafts, which would be added once per puff.
With `ShaftStrength` at 0, the volume matches the closed form to within one level of 255.

#### Fog volumes

Fog volumes are shapes of fog a game places, such as mist in a hollow.
`view.Effects.FogVolume` keeps up to 64 `FogVolumeDraw`s a frame in `FrameView.Extras.FogVolumes`.
`FogVolumePack` packs them into 128-byte std430 `GpuFogVolume`s: the inverse transform, the colour and density, the shape, edge fade, noise and 1/noise size, the wind with the radius of a sphere round the centre that holds the shape (√3/2 times the longest axis), and the centre.
Set 1 of the fog passes holds them at binding 5, in one buffer the CPU writes per descriptor set (see [Buffers the CPU writes every frame](gpu-layer.md#buffers-the-cpu-writes-every-frame)).
The set a frame binds alternates with each frame that draws the fog, so the frame that last read a buffer is at least two fog frames back and its fence has been waited on before the renderer writes it again.
`volumetricGrid.z` is the count.

`fog_volumes.glsl`'s `fogVolumeDensity()` skips a volume whose bounding sphere doesn't hold the point.
Otherwise it moves the point into the unit shape and finds how far in it is, 0 on the surface and 1 at the middle:

- Box: `1 - 2·max|p|`.
- Ellipsoid: `1 - 2·|p|`.
- Cylinder: the smaller of `1 - 2·|p.xz|` and `1 - 2·|p.y|`.
- Cone: as the cylinder, with the radius `0.5·(0.5 - y)` in place of 0.5.

Outside is below 0.
The density rises linearly over the edge fade.
With noise it is multiplied by `mix(1, n, noise)`, where n is three octaves of gradient noise at `(p - centre - wind·time)/noiseSize`, in world metres, pushed apart with `smoothstep(0.25, 0.75)`.
`FogVolumePack.Density()` is the same in C# without the noise, for the tests.

#### Reading the volume

`fog.glsl`'s `fogInFront()` gives the transmittance and fog light in `lighting.frag`, `transparent.frag` and `particle.frag`.
With no volume it is exactly the plain fog.
Inside the reach it reads the integrated volume trilinearly at the surface's screen position and depth; in the first cell it fades linearly from nothing at the camera.
Past the reach it adds the plain fog from the volume's far edge to the surface, `inside.rgb + inside.a·plain`, with transmittance `inside.a·T`.
`fogOverSky()` does the same for the sky background at the reach, so shafts show against the sky.

The grid is coarse, so it has the usual limits of froxel fog:

- Light bleeds a cell, 8 pixels, across silhouettes.
- A shaft narrower than a cell blurs into its neighbours.
- The history makes a moving light or a fast camera smear for a few frames.
- Inside the volume the sun's glow comes from the phase function, not `SunScatter`, so its shape changes at the reach unless the two roughly agree.

### Clouds

The clouds follow Schneider's Horizon Zero Dawn talk (2015) and Nubis (2017): a layer of cumulus over a curved planet, shaped from tiling noise and a weather map, marched at a fraction of the screen's size and filled out over frames.
Their light is Beer's law with a two-lobed Henyey-Greenstein phase, Wrenninge's octaves of multiple scattering ("Oz: The Great and Volumetric", 2013) and Hillaire's energy-conserving step (Frostbite, 2016).
The user guide is "Clouds" in rendering.md.

`CloudModel` decides everything on the CPU.
`Tier` gives 0 (no clouds) unless the sky is physical (`SkyModel.Physical`: a turbidity and no photograph), `Weather.Clouds` has some (`Any`: coverage or cirrus) and `RenderEffects.Clouds` is on.
Then it gives 1, a flat layer, with `RenderEffects.VolumetricClouds` off, and 2, the full march, with it on.
`KeyLight` picks the light on them: the sun while it is above `SunSets` (the sine of -0.05) or there is no moon, then the light aimed at the moon (`SkyModel.IsMoon`), or none, when only the sky lights them.
`Pack` fills the frame block's `FrameCloudBlock`: the rays relative to the camera and last frame's matrix for the reprojection, the shape (coverage, density, base, depth), the light, and where the camera stands in each noise texture once the wind has carried it.
`Drifted` works that position out in doubles and wraps it to the texture's period, so a game that runs for months keeps its precision.
The cirrus drifts at twice the wind and the detail noise adds a churn of its own, so edges move even in still air.

On the GPU, `CloudStage` keeps the clouds' resources and decides each frame whether they are drawn.
`CloudNoise` holds the noise textures, `CloudTargets` the shadow map, the march, the picture and its two histories at one size, and `CloudPasses` the three compute passes and their groups, which run on the GPU layer (see [GPU layer](gpu-layer.md#gpu-layer)).
`KeepTargets` makes or frees the targets before a frame is recorded, so a resize remakes them there too.

#### Noise

`cloud_noise.glsl` holds periodic gradient and cellular noise hashed with PCG3D (Jarzynski and Olano, JCGT 2020).
`cloud_noise.comp` bakes it into three textures, each tiling across a period of the ground that `CloudModel` matches:

- A 128³ shape texture over 6000 m: a gradient noise carved by cellular noise into heaps, and three finer cellular octaves.
- A 32³ detail texture over 500 m, to fray the edges.
- A 512² weather map over 40960 m, which says where the clouds gather and holds the cirrus's streaks, read four times finer.

The weather map (2 MB) is made with `CloudNoise`, before the sky, since the sky captures read it whether or not the clouds are drawn yet.
The shape and detail textures are made the first time a frame draws clouds, with the targets, and kept from then on.
So a sky that clears and clouds over again, as a look easing in and out does, never waits for the device.
Only a new size makes the targets again, and only while the clouds are drawn.
While they're off, the frame block says so (`CloudLight.w` 0, `CloudShadow.w` -1) and the flare's visibility pass takes a flag, so nothing reads the last clouds left in the kept picture.

#### The march

`cloud_march.comp` runs at a quarter of the screen's width and height: one pixel of each 2×2 of the half-size picture per frame (`CloudFrame.x` turns through the four).
Its rays are spread over the picture's own size, from `CloudLean.zw`, since the picture rounds an odd scene up and so isn't always twice the march's size.
Each ray finds where it enters and leaves the shell between the base and the top (`cloud_layer.glsl`), from below, above or inside.
That is worked out from the difference of heights, so the planet's radius doesn't swamp single precision.
It takes `Steps` (64) steps straight up and up to 128 across, out to 80 km, with a jittered start.

A step first reads the shape alone, and reads the detail only where there is cloud.
Past 10 km the detail fades out, since it would only shimmer.
Each sample's light is the sun through `cloudDepthTowardsLight` (a few lengthening steps towards the light, the far ones without detail), the scattering octaves and a powder term that darkens the edges facing the light.
On top of that comes the sky round it, from the physical sky's sky-view table, darker at the bottoms.
The march stops once less than 1% shows through.
It also keeps the light-weighted mean distance, and the air between the camera and the clouds hazes them over that distance with the sky's extinction at the ground times `AirThinning`, so far clouds melt into the horizon.

On tier 1 a single layer at `FLAT_FRACTION` (0.15) of the way up stands in for the march: one density sample, lit the same way, with a thickness from the layer's depth.
The cirrus is a sheet at 8000 m, behind the cumulus, on both tiers.

`cloud_resolve.comp` fills the half-size picture.
The pixel marched this frame keeps half the fresh value (`FRESH`) against last frame's.
The other three take last frame's, reprojected where the clouds were and clamped to the colours the march found round them, so they follow the view without smearing.
A ray that met no cloud is taken as 1000 km off, so only turning moves it.
Without a usable history they take the march blended between its texels.
The picture is written twice, once for this frame's readers and once as the next frame's history.
rgb is the clouds' light, and alpha how much of what lies behind shows through.

The frame group holds the shadow map at binding 14 and the picture at binding 15; until the clouds are drawn, both are stand-in texels that let all the light through.
`underClouds()` in `lighting_atmosphere.glsl` puts the picture over the sky, and over a surface farther than where its ray enters the layer, so mountains standing in the clouds are hidden by them.
`GpuTimer` reports the shadow, march and resolve together as "Clouds".

#### Shadows

`cloud_shadow.comp` draws a 512² map round the camera, ±5000 m, of how much of the key light reaches the ground through ten steps of the layer towards it.
It never goes below 8%, since light the clouds scatter forwards still gets through.
`Pack` snaps its centre to a texel so it doesn't crawl as the camera moves.
`cloudShadowAt()` in `cloud_shadow.glsl` projects a point along the light to the ground and reads the map.
It does this only for the light in `CloudShadow.w`, which is -1 when `RenderEffects.CloudShadows` is off, the coverage is 0 or there is no key light.
It fades towards the clouds' average at the map's edge, so distant hills don't show its border.
`water.glsl`'s sun radiance multiplies by it, which reaches the lighting pass and the particles.
`volumetric_inject.comp` multiplies each sun's shadow in air by it, so the fog's shafts fall between the clouds.

#### In the sky captures

The environment's captures can't afford the march.
Instead `environment.comp`'s `overClouds()` draws the cirrus and a single flat layer from the weather map's puffs, lit with the same `cloud_light.glsl`, on reflection mip 0 and the `Sky` cube (`Clouds = 1`).
The puffs are cells about 1300 m wide, near the shape noise's heaps, so a mirror shows about as many clouds as the sky above it.
A puff's light is dimmed by the cloud it meets on the same six steps towards the light that the march takes, each reading the puffs where it lies and thinning them with height by `cloudProfile`.
Taking the puff as solid all the way to the layer's top made the clouds in reflections nearly black at a low sun.
The `Sky` cube feeds the soft light, so an overcast sky greys and dims what it lights.
The background leaves them out, since the lighting pass draws the real ones over it.
The source cube leaves them out too, so the rough reflections have no clouds.

`CloudModel.Capture` gives the captures their clouds:

- None when the tier is 0.
- The light divided by the environment's intensity, since the captures are scaled by it later.
- The weather position snapped to `CaptureStep` (250 m), so the wind moves the captures on in steps, about every half minute at a fair breeze, rather than redrawing them every frame.

`EnvironmentSky` hashes the view's clouds whether or not they are drawn, so switching them off doesn't make a bake stale.

## Reflections

A reflection comes from the most accurate source that can answer:

1. A ray walks through the depth buffer (screen-space reflection) and reads what it hits from the previous finished frame. Slightly rough surfaces tilt the ray at random per pixel and per frame, and temporal anti-aliasing averages that into a blur.
2. Rays that leave the screen fall back to a reflection probe.
3. Without a probe, they fall back to the environment.

### Area lights

For a rectangle or disk the local light buffer reuses the spare point light direction and cookie vectors for perpendicular half axes.
The outer cosine field stores -3 or -4 respectively, keeping the same spherical cluster bounds as points.
The centre supplies a one-sided cosine and range window.
In `lighting.frag`, four samples at plus and minus 1/sqrt(3) of each rectangular half axis or half each disk radius match the emitter's second moments.
Each sample corrects the centre cosine and softened inverse-square factor for distance.
Tag -5 places samples at four strip centres along a tube and uses the sine of the angle to its axis for projected area.
The perpendicular distance to the axis stays constant across those samples, so the same distance correction applies.
Area emitters store relative sample weights in fade.x, falloff.yz and cookie.w.
The mean emission is folded into radiance for passes that only see the centre.

### Screen-space reflections

The rays are traced in a pass of their own, `reflections.frag`, between the occlusion blur and the lighting, which `GpuTimer` reports as "Reflections".
It writes `LightingTargets.Traced` (RGBA16F): the colour each ray found, with alpha how far to trust it, or -1 where the surface is too rough to trace or nothing was drawn.
`lighting.frag` reads it at set 1 binding 15 and blends it over the probe's reflection.
`screen_trace.glsl` holds what the two shaders share: `traceStrength`, which says whether a surface is traced at all, and which pixel of a block is traced this frame.

At `ReflectionResolution.Half`, the default, the target is half the scene's size each way, rounded up.
Each of its texels traces one pixel of a 2 × 2 block: the corner `tracedCorner()` picks from the frame number, which goes round all four in four frames.
The traced pixel uses its own depth, normal and random numbers, so over four frames every pixel gets exactly the ray it would have traced at `Full`.
The lighting gives a pixel the four traced pixels round it, weighted by how near they are, how close their depth is (`TRACED_DEPTH_FALLOFF`) and how far their normal agrees (`TRACED_NORMAL_POWER`), so a reflection doesn't leak across an edge.
Fade hits whose refined depth still lies 2.5 to 25 cm behind a silhouette and reject hits behind the previous camera.
At half resolution, reduce confidence when fewer than two taps agree with the receiving surface.
This keeps a lone matching ray on narrow metal from taking over the probe reflection as the traced corner rotates.
Rays that found nothing lower the trust without darkening the colour.
At `Full` the target is the scene's size and each pixel reads its own texel.
The lighting tells the two apart by comparing the target's size with the depth buffer's.
A change of `Renderer.Settings.ReflectionResolution` rebuilds the targets, as a change of render scale does.

`LightingStage.RecordReflections` (`src/Rendition/LightingStage.cs`) leaves the pass out when nothing would be traced: with `RenderEffects.Reflections` or `Specular` off, or with no last frame to read.
It still moves the target to a readable layout, since the lighting binds it, and `traceStrength` is 0 in the same cases, so it is never read.

#### Hardware reflection fallback

On Vulkan devices with ray queries, `RayReflections` runs `trace_reflections.comp` after the screen pass for the main view.
`TraceImagePass` shares a per-frame descriptor set and the scene with the trace debug view, which replaces normal lighting and cannot dispatch in the same frame.
The target transitions from sampled to storage and back before lighting.
One thread owns each cell, including at the clamped edges of odd half-resolution targets.
Untraced cells and hits with confidence at least 0.95 keep their screen result.
The fallback uses the same rotating corner and surface reconstruction as the screen pass.
It fades from a stable mirror ray to stochastic scattering between roughness 0.06 and 0.14.
The missing share fades to zero between roughness 0.22 and 0.32 except on clearcoat.
On a hit, `trace_light.glsl` evaluates the same direct light, visibility, indirect light and emission as a traced probe.
Confidence weights the two radiances before the usual probe and planar composition.
The Reflections timer includes both passes, while building the scene happens before the pass timers.

### Reflection probes

A reflection probe is a cube map captured from one spot in the scene, then blurred per roughness step.
Each probe has a box for the space it describes, and a reflected ray runs on to that box before the lookup.
So reflections line up with where they really land, instead of sliding as the camera moves.
The lookup lives in `reflection_probes.glsl` (`probeReflection`), shared by `lighting.frag` and `transparent.frag`, so glass reflects the probes the same way lit surfaces do.
The glass pass binds the probe cube array at set 2, binding 4.
Glass sees no screen-space reflection.

The probes live in one cube map array (`ProbeCubes`), RGBA16F with 128 × 128 faces and six mips, about 1 MB a probe.
`ReflectionProbes` keeps which probe each cube holds, a line of probes waiting for a capture, and the blur.
`Renderer.Reflections.Add` takes a cube and puts the probe at the back of the line.
`Reflections.Update` puts it in line again with a new placement, keeping its place if it's already waiting.
The array starts with room for 8 and doubles, up to 64 (`ReflectionProbeOrder.MaxProbes`), when a probe is added with no cube free.
Growing waits for the GPU and copies every cube into the bigger array with the layer's `CommandList.Copy`, a mip at a time, so each probe keeps its place.
The renderer then makes the lighting group and glass's environment group again with the new view.
A probe keeps its cube until `Reflections.Remove` frees it for the next one added, so removing one leaves the rest as they are.
`Reflections.Clear` frees them all.

#### Capturing a probe

Each frame captures at most one probe, the one at the front of the line, and nothing waits for the GPU.

`FrameReflectionCapture.Plan` takes the probe before the uniforms are written.
It has `ReflectionCapturePass.Plan` keep the draws within 100 m (`ReflectionCapturePass.Reach`) that `ProbeCapturePass.Captures` allows, and plan a sun shadow map of its own.
That map is a 1024² `ProbeSunShadow` centred on the probe's box, reaching twice its half-diagonal, whose matrix goes to `FrameUniforms.SunBlock.ReflectionSunMatrix`.

`FrameReflectionCapture.Record` runs after the light probes' update, inside the frame's command buffer.
It draws the shadow map, then the scene round the probe into the six faces of a 128² capture cube, as the light probes' capture does.
It uses the shared `ProbeCapturePass.CapturePipelines` and `CubeCapture`, in a multiview pass for every two faces or a pass a face, but with culled one-sided pipelines and `reflection_capture.frag`.
That shader lights each surface with `probeDirectLight` from `probe_light.glsl` (the suns through the capture's map, every local light through `localShadowInAir`) over π.
It adds `softLight` from `soft_light.glsl`, which the lighting pass uses too: the bake's probes, the live light probes, then the sky.
A metal takes its colour times the soft light.
The faces are drawn into a texture of their own, not the cube, and texels nothing covered keep alpha 0.
`reflection_sky.comp` writes the faces into the cube's sharpest level, with the sky behind them where alpha is 0, as the lighting pass draws it, without the sun's disc.
The faces are read from their own texture because WebGPU reads and writes no `rgba16float` storage in one shader without `texture-formats-tier2`.
`MipDraws` then halves the capture into a full chain of eight mips.

`ReflectionProbes.RecordFilter` blurs the capture into the probe's six mips with `ReflectionFilter`, which runs `reflection_probe.comp`.
It takes 64 GGX samples a texel, each read from the capture's mip whose texels cover about as much of the sphere as the sample stands for (filtered importance sampling, Křivánek and Colbert, 2008).
So the rough levels are smooth without hundreds of reads.
The blur runs through the GPU layer, with a bind group for each mip of each probe's cube, made the first time it is filtered and again when the cubes grow.
Growing frees the old views, and a new view can get a freed one's handle, so the filter forgets every group's views then rather than trusting the handles to differ.
The layer's barriers wait for earlier frames' reads of the cube before the blur writes it, and the frame's own lighting waits for the blur, so the frame shows the new picture.

The probe's placement is stored then, so a probe shows from the frame of its first capture.
A frame that throws between planning and recording puts the probe back at the front (`PutBack`).
`Reflections.CapturesDrawn` and `GpuWaits.WaitIdleCount` (`VulkanContext.Waits`) let tests and `--profile` check that captures happen without stopping.
The GPU timer shows the capture and blur as the "Reflection probes" pass, after "Light probes".

#### Choosing probes for a pixel

Each frame `ReflectionProbeOrder` picks the probes whose box the view can see and sorts them.
Higher `ReflectionProbe.Priority` comes first, then the smaller box, then the lower cube, so a room's probe goes before the yard's round it.
It writes them in that order to the frame's probe buffer (frame group binding 13, `GpuReflectionProbe`, whose `BoxMin.w` is the probe's cube in the array).
The depths their boxes span widen the clusters' slices (`LocalLights.Prepare`'s `cover`).
`cluster.comp` then marks, in two words a cluster, the probes whose box touches the cluster's piece of the view.
The clusters are built whenever there are local lights or probes in view.
`probeReflection` walks the pixel's cluster's bits from the lowest, which is the probe trusted most, and blends at most four (`BLENDED_PROBES`).
Each takes what the ones before it left, fading out over its `blend` towards its box's sides, and the environment fills what's left.

#### When a probe is captured again

`Renderer.Reflections.LightingHash` sums up what lights every probe's picture:

- The light probes' `RendererReflections.ProbeLightingKey`: the suns, the environment's version and intensity, the clear sky, whether sun shadows are drawn, and the `SunShadows`, `Materials`, `LightShadows`, `Emissive` and `Underwater` switches.
- The `LocalLights` and `EnvironmentLight` switches.
- The light probe box.
- Whether the light probes are in use and have settled at least once since their storage was made.
- The bakes drawn, and whether one is still fading in (see [Each frame's bakes](bakes.md#each-frames-bakes)).

So a probe captured while the light probes fill in is redone once they first settle.
The live `ProbesSettled` isn't used, because it turns false whenever the camera crosses a cell of the two finest cascades or a light changes.

`RendererReflections.LightsHash` adds, per probe, the point and spot lights that reach its box: their keys, ranges, cones, cookies and shadow switches.
Their colours and positions are left out, so a flickering candle or a swinging lantern doesn't keep probes busy.
The camera and the view's shadow settings are out of both, since a capture frames the sun on its own box.

Super places probes with `view.Indirect.ReflectionProbe`.
Before each frame's `Render`, `ReflectionProbeUpdater.Update` asks `ReflectionProbeSchedule.ShouldCapture` about each key.
A new key, or a request that differs from the last one (moved, a new box, version or update mode), always asks for a capture.
Otherwise `ProbeUpdate.OnChange` asks when the two hashes combined differ from the last, `OnRequest` never asks, and `Always` asks whenever the renderer isn't still waiting to draw its last capture, so every `Always` probe takes its turn in the line.
Those asks are marked as repeats, so a window that [draws on demand](engine.md#drawing-on-demand) doesn't wait for a line that never empties.
The updater adds new keys and updates the rest, and only then tells the schedule with `Asked`, so a call that throws leaves the two in step.
A key missing from a frame is removed alone, and the rest keep their pictures.
With the `Reflections` switch off, Super wants no probes, so it removes them and glass falls back to the environment.
A screenshot renders one more frame per probe after the light probes settle, since each waits in line at most once.

### Planar reflections

A planar reflection is a true mirror image for flat surfaces such as water and wet floors.
`PlanarStage` (`src/Rendition/PlanarStage.cs`) draws the scene a second time from the camera mirrored in one level plane.
The lighting pass lays that picture over the traced reflection on surfaces that lie in the plane.
`PlanarStage.Plane` picks the plane: `FrameExtras.ReflectionPlane` when the frame has one, else the puddles' level while `RenderEffects.Puddles` is on, and none at all with `RenderEffects.PlanarReflections` off.
Super fills `FrameExtras.ReflectionPlane` from `view.Surroundings.ReflectionPlane`, which the newest `MirrorPlane` component sets.

#### The mirrored camera

`MirrorView.TryMake` (`src/Rendition/MirrorView.cs`) builds the mirror's matrices from the camera's.
The view is the camera's view times the reflection in the plane, and a flip of x afterwards keeps the triangles' winding, so the ordinary culled pipelines draw it.
The near plane is then swapped for the mirror plane itself with Lengyel's oblique clip (Lengyel, "Oblique View Frustum Depth Projection and Clipping", 2005), in reversed-Z.
So nothing below the water is drawn, and no clip plane is needed in the shaders.
Leaning the near plane squeezes depth, so the z row is scaled to keep the plane's farthest corner of the view in front of the far plane (`DepthReach`, 0.999).
Under an orthographic camera w is 1 everywhere and the view ends at its far plane, so depth falls with height alone, and the z row is scaled to the highest of the eight corners of the box it sees instead (`Highest`).
The camera must stand at least `MirrorView.LowestCamera`, 1 cm, above the plane, or the frame has no mirror; level with it, the oblique plane would hold the eye.

#### Drawing the mirror's picture

The picture, `MirrorTargets`, is half the scene's size each way, in two layers of one RGBA16F array with up to seven mips (`MaxMips`), and a depth buffer.
`MirrorPipeline` draws into it through `SceneDraws.Record`.
`mirror.vert` places the camera's own draws, with their morph targets, skinning, swimming and wind.
`mirror.frag` lights them as a reflection probe's capture does: `probe_light.glsl` for the suns, through the frame's own cascades in one comparison, and the local lights, then `soft_light.glsl`.
The local lights are every one of the frame's, as the mirrored camera has no clusters, so a light is read past its position and range only where it reaches the point.
That lighting is `mirror_light.glsl`, which a surface shader's mirror part shares; see "Custom shaders" in [surfaces.md](surfaces.md).
The light leaves each point towards the mirrored eye, which is where the real camera sees it from through the plane.
Layer 0 takes the colour with a coverage of 1, and layer 1 how high the surface stands over the plane; both are cleared to 0.
`MipDraws`, which the glass pass's copy of the picture shares, then halves both layers down the chain, so each mip holds the coverage-weighted average of what was drawn.

`FrameDrawPicker.SelectMirror` picks the draws with the mirrored view's frustum and level of detail.
The mirror's set (set 2) holds the light probes' atlases, the sun's cascades and the environment's irradiance, made as a layer group by `LitCaptureGroup`, which `ReflectionCapturePass` shares.
`GpuTimer` reports it as "Planar reflection", after "Reflection probes".
While no frame wants a mirror, `KeepTargets` shrinks the picture to one texel, and each change of size waits for the GPU once.

#### The reflection-source capture

A `ReflectionPlane` with a `SourceCaptureHeight` asks for a capture for custom transparent shaders in place of the standard mirror.
`MirrorTargets` is then that many pixels high, as wide as the viewport's aspect ratio makes it, with one mip.
`FrameDrawPicker.KeepReflectionSources` keeps only the mirror's draws whose material has `MaterialFlags.ReflectionSource`.
`PlanarStage.Plan` redraws it when the mirrored view changes, and otherwise every `RefreshInterval` frames; between them the picture keeps the last capture, which still lines up because the view hasn't moved.
`PlanarStage.Record` skips a redraw with no draws while `MirrorTargets.Empty` says the picture already holds nothing, since an empty redraw of a full-screen picture measured about 3 ms on a mid-range GPU.
A `ReflectionPlane.Region` limits the capture to a part of the screen.
`PlanarStage.Plane` drops it from a standard mirror, whose blur reads around each point.
`MirrorView` flips clip x, so the region is turned left for right (`PlanarRegion.Mirrored`) before it becomes the scissor rectangle `MirrorPipeline.Draw` sets.
`PlanarStage.Select` also multiplies the mirror's view-projection by `PlanarRegion.Crop`, which stretches the region over clip space, so the frustum planes cull what reflects outside it.
`PlanarStage.Write` sets `frame.mirrorPlane.y` to -1, so the lighting pass leaves it out and `transparentPlanarReflection` reads it, at set 2 binding 7.
When the plane goes away, the capture's targets are kept, so panning water out of view and back doesn't wait for the GPU.
Switching `PlanarReflections` off frees them.

#### Reading the mirror

`planarReflection` in `lighting_reflections.glsl` reads the picture at set 1 binding 18.
A surface takes it within `PLANAR_NEAR` (1 cm) of the plane, fading out by `PLANAR_FAR` (5 cm), facing up and with roughness under 0.8, and it fades towards the picture's edges.
The point is projected with the mirror's view-projection; a bumpy normal moves it by the difference between its reflected ray and the flat plane's, times `PLANAR_BEND`.

The blur works the way contact hardening does for a soft shadow.
A ray spreads by about the GGX alpha (roughness squared) for each metre it goes, and it goes as far past the plane as the thing it meets stands above it.
So the spread on the mirror's picture is `w · alpha · h / (h + c)`, where `h` is that height, `c` the camera's height above the plane and `w` the picture's pixels per unit of tangent.
An orthographic camera's rays are parallel, so the spread is `w · alpha · h` with `w` the picture's pixels per metre; `PlanarStage.Write` marks that case by writing -1 for `c`.
The spread picks the mip.
The height is read from layer 1 at a mip as wide as the widest blur could reach, so a point beside a post, where nothing was drawn, still blurs it over.
It is then read again only as wide as the blur that gave, so the post's foot comes back sharp.
The colour is divided by its coverage, and by the environment's intensity, since the lighting multiplies every reflection by it again.
The reflection is mixed over the traced one by its weight times the coverage, and over the clear coat's reflection too, at the base roughness.

The mirror leaves out:

- Grass, the marched clouds, glass, particles, decals and fog, since they draw in passes of their own after the lighting.
- Every pass after the lighting, such as ambient occlusion, bloom, depth of field and paint.
- Its surfaces' shine, and the traced, probe and planar reflections on them.
- The sky behind its surfaces, which is left as coverage 0, so the probes and the traced reflection fill it.
- Ghosts and dithered fades, which are drawn solid.

`PlanarReflectionGpuTests` checks that a glowing panel above the camera's view shows in a smooth floor only with the switch on, and that a post on a rough floor reflects narrow at its foot and spreads further from it.
