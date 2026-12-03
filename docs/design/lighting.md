# Lighting design

Rendition's BRDF, environment lighting, skies, fog, clouds and reflections.

## The BRDF

`brdf.glsl` holds the surface response that `lighting.frag` and `transparent.frag` share:
GGX distribution, height-correlated Smith visibility and Schlick Fresnel for each light, and
for the environment a Lazarov and Karis curve fit (`environmentBrdf`) that splits what
reaches the eye into a scale and a bias on f0, so no lookup texture is needed. GGX counts
only light that leaves the surface after one bounce, so rough surfaces come out too dark.
`multiscatterCompensation` gives that back after Fdez-Agüera (2019): the share a white
surface reflects in one bounce is Ess = scale + bias, and specular is multiplied by
1 + f0 · (1 − Ess) / Ess. It depends on f0, so rough metals gain the most (up to about twice
at full roughness) and dielectrics a few percent. In this curve fit the scale plus the bias
comes to 1 − 0.55 · roughness whatever the angle, so the compensation doesn't change with the
view; a lookup texture of the true Ess would add that, and lift grazing angles a little more.
Both passes apply it to every light and to the environment reflection. The clearcoat layer
isn't compensated, since at its fixed 0.06 roughness Ess is close to 1.
`RenderEffects.MultiscatterSpecular` (bit 9, `OFF_MULTISCATTER_SPECULAR`) turns it off, from
Super's `Graphics.Lighting.MultiscatterSpecular`.

## Environment lighting

`Renderer.SetEnvironment` describes the surroundings as colour bands plus up to
eight glowing panels, and `EnvironmentMap` turns that into two cube maps. One holds
a blurred reflection per roughness step and the other the soft light on matte
surfaces. Lighting then needs a single lookup per pixel. It's generated rather than
loaded from a photo, so a game can describe its own space and the softboxes can
line up with the lights.

`EnvironmentMap.Record` writes the whole update into a command buffer, with barriers on
both sides, so it can go in a frame without waiting for the GPU. `EnvironmentPrefilter`
records the draws and filters, each through a `CubeShader`. `environment.comp` draws
three levels analytically: a private 256² source cube (bands or clear sky, with panels,
without the sun's disc or the clouds), mip 0 of the reflection cube (with the disc and the
clouds), and the 64² `Sky` cube (no panels, no disc, with the clouds, so the soft light
greys under them). The rough reflections are filtered from the source cube, so they leave
the clouds out (see "Clouds" below). The source and sky cubes get their mips by `MipDraws`, which halves each
from the one above (see [Mips by drawing](gpu-layer.md#mips-by-drawing) under the GPU layer).
`environment_filter.comp` then filters the rest from those mip chains by filtered
importance sampling (Colbert and Křivánek): each sample reads its source at
`lod = max(0.5 · log2(Ωs / Ωp), 0)`, where `Ωs = 1 / (N · pdf)` is the sample's share of the
sphere and `Ωp = 4π / (6 · size²)` a source texel's, so a few samples read pre-blurred
texels instead of many reading sharp ones. The paper adds 1 to the lod; here that blurred the
rough mips past a 4096-sample reference and pulled the floor up into the lobe, so the bias
is 0. Reflection mips 1 to 5 use GGX with V = N at roughness `mip / 5`, `pdf = D / 4`, from
32 samples at mip 1 doubling each level to 512 at mip 5, since the rougher lobes cover more
of the sphere and the smaller mips cost the same in all. The irradiance cube takes 256
cosine-weighted samples of the sky cube, `pdf = cos θ / π`. In Hamlet's frame on High, on an RTX
4060 Ti, the whole update takes about 1 ms of GPU time: the source, sharp and sky cubes with the
irradiance about 0.25 ms, mip 1 0.31 ms, mips 2 to 4 0.26 ms together and mip 5 0.21 ms.

That is twice the half millisecond a frame can spare, so a frame doesn't redraw it all.
`RecordFrame` after a change draws the sharp part, everything but the rough reflections, and
the first of three slices of them, mip 1, then mips 2 to 4, then mip 5, which even out the
cost (`RoughSlices` keeps the turn); each later `RecordFrame` draws the next slice from the
source cube the change drew. A sky that
changes every frame keeps the slices turning, so each rough mip is at most three frames
old, and a frame costs about 0.5 ms. In Hamlet's sunset the lag doesn't show: the scene below
the sky changes by under one level of brightness from one frame to the next.

`Bake` is `SetDescription` plus `Record`, every level at once, in a submit that waits, for
tests. The renderer keeps the description and the clear sky, marks the environment pending
when either changes, and records `RecordFrame` in the next frame's command buffer, right
after the GPU timer starts, as the "Sky" pass. While the sky then holds still, each frame
records the next slice until all three are done. A change still pending at the very first frame
records every level at once instead, so a sky a game sets before it, and a screenshot of it, never show the default
studio in the rough reflections. The bake slice and chunk copies recorded
before it in that frame still read the previous sky, a frame behind. The paths that draw
outside a frame (a blocking bake, the constructor) call
`EnvironmentSky.Flush`, which records the whole update in its own submit and waits when
anything is pending or slices are left. `Flat` follows a frame or two behind, since it
reads what the GPU last finished, and its reflection half reads mip 5, so it can trail the
last slice. `Sky` is a view of the sky cube's first mip only, so the light probes, reflection
probe captures and `SkySh` see one level as before. A reflection probe capture is recorded
after the frame's sky update, so it sees the new sky.

Panels appear only in reflections. The direct lights already provide their diffuse
light, and baking it too would count that light twice and overexpose the scene. A third,
small cube, `Sky`, holds the sharp studio without panels for light probe captures, for the
same reason.

`FrameView.Environment.ShowAsBackground` draws the reflection cube, times `Environment.Intensity`,
as the background instead of the flat `Background.Radiance`, and the distance fade then
mixes toward the cube in the direction of the view. A far hill melts into the sky just
behind it rather than into one grey. Super's `view.Surroundings.Sky` turns it on; the studio and
underwater views leave it off. A `Background.FadeColor` overrides both backgrounds, and
`Background.FadeOrigin` measures the fade across the ground from that point instead of
from the camera, so a tall tree fades no sooner than the ground it stands on.
The direction used to look up the cube is still taken from the camera.

Super keeps one set of bands, from water first, then the sky, then the plain studio, and
sets them again only when they change, so a steady sky costs nothing per frame and a sky
animated every frame costs the update's half millisecond each frame, with no wait.

### The clear sky

`FrameView.Environment.Sky.Turbidity` above zero swaps the bands above the horizon for a physical sky
after Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique"
(2020), in `Shaders/atmosphere.glsl`. Distances are kilometres: a planet of 6360 km with
100 km of air, Rayleigh scattering falling off over 8 km, ozone in a tent 15 km either
side of 25 km, and an aerosol falling off over 1.2 km. The aerosol comes from the
turbidity: Ångström's β = 0.04608T − 0.04586, as Preetham relates them, its optical depth
at 550 nm τ = β·0.55^-1.3, spread so straight up it has that depth, nine tenths
scattering. `Vulkan/SkyAtmosphere.cs` draws three rgba16f tables, each with its own
compute shader: the transmittance (256 × 64) and the light scattered many times
(32 × 32), redrawn only when the turbidity changes, and the sky seen from 50 m up
(192 × 108, Hillaire's sky-view table with its horizon packed tight), redrawn on every
sky change. The tables rest in the `General` layout. `environment.comp` reads the sky-view through binding 2 of the cube shaders'
layout, present for every cube, and adds `NIGHT_GLOW`, a faint blue that keeps night from
going black. `SOLAR_STRENGTH` (13) is the sun at the top of the air in the renderer's
units, where a sun light of about 8 is the real 100 klux; it gives a turbidity-3 sky with
the sun 60° up the average brightness the Preetham sky it replaced had, so the examples'
exposures held. `Passes/Atmosphere.cs` holds the transmittance and the aerosol in C#, so
tests can check them against hand-worked values, and `Passes/SkyModel.cs` picks the sun:
the shadow-casting light among the frame's first `MaxLights`, else the first, skipping a
light aimed at `AnalyticSky.Moon` (a dot product above 0.99999, under a quarter of a
degree off) and falling back to the first light when every light is, so a game's moonlight casting the night's shadows doesn't move the sky.

`SkyModel.Tinted` multiplies that sun's radiance by `Atmosphere.SunTint`, its
transmittance through the air divided by the transmittance at 60° up, faded out over the
disc's own radius as it sets. The renderer's public `Render`, `Bake` and `BakeChunk` pass
the tinted view on, so the lighting, the shadows, the probes, the bakes and the disc all
see one sun; the copy lives in a buffer the renderer keeps, so it allocates nothing per
frame. The lighting hashes need nothing new, since the tint follows from the turbidity,
the light and `LightAngle` they already cover. Below the horizon the bake fades from the
sky at the horizon into the floor band, which `EnvironmentUniforms.Floor.W` scales by
`Atmosphere.GroundLight`: the tinted sun on a level floor plus a quarter as much from the
sky, 1 at 60° up and never under 0.002, so `Ground` darkens through dusk.

Far surfaces fade into the air through `throughAir()` in `sky.glsl`, in closed form for
air of one density, the ground's, all the way: the surface times exp(−σd), plus the sun's
light and the sky's average, `flatIrradiance` times the environment intensity, scattered
towards the eye times (1 − exp(−σd))/σ. The frame uniforms carry it as `airExtinction`
(per metre, and the aerosol's scattering) and `airSun` (the sunlight reaching the air
from `Atmosphere.Air`, and w = 1 when the fade is on). `SkyModel.AirShows` turns it
off under a view's own haze, which takes precedence even while `RenderEffects.Haze` hides
it, and with `RenderEffects.AerialPerspective` off; the gradient sky has no air.
Reflection probe captures leave it out, as they leave out the haze. The lighting pass, glass and particles apply it, after the height fog.

The disc is `LightAngle` across, which is a diameter, and as bright as the light's
radiance spread over its solid angle, 4π sin²(r/2) for radius r, held at
`SkyModel.MaxDiscRadiance` (30000) because the render targets are half floats and bloom
adds to it. It has a short smoothstep edge so it doesn't alias. The bake adds it only to
mip 0 of the reflection cube. The rough mips, the irradiance cube and `EnvironmentMap.Sky`
keep the circumsolar glow but not the disc, because the direct light already gives its
highlight and its diffuse light; a disc there would count it twice and turn into specks in
the prefiltered mips. `reflection_sky.comp`, which fills a reflection probe capture's sky,
leaves it out for the same reason. The background reads `EnvironmentMap.Background`,
the prefilter's source cube, which holds the sky without the disc, and adds the disc per
pixel from `sunDisc`, so the disc stays sharp at any resolution and sinks behind the
horizon with the sun. What hazy surfaces, fog and particles fade into, `skyBehind()`, is
that same cube, since mip 0's disc would show through a distant hill as a hot spot for
bloom to spread. `SkyModel.Sun` holds a turbidity above zero to 1.7 to 10, the range
`SkySettings` takes.

The frame uniforms carry `skySun` (towards the sun, and the turbidity) and `sunDisc`
(its radiance, and the cosine of its radius). The renderer compares `SkyModel.Sun` with
what it last baked each frame and, on a change, marks the environment pending so the
frame records the update with the same bands, so moving the sun under a clear sky
updates it every frame without waiting. That doesn't bump the environment version: the lighting hashes that decide
when probes recapture already cover the turbidity, the lights and `LightAngle`. The uniforms
take `skySun` and `sunDisc` from that baked `SkySun`, not from the view being drawn, so a
frame drawn again without a baked sun keeps the sky's sun (see [Each frame's bakes](bakes.md#each-frames-bakes)).

The moon and the stars are drawn only in the background, per pixel in `lighting.frag`'s
nothing-drawn branch next to the disc, and never baked into the environment's cubes, so
they cost nothing in reflections or probes and changing them rebuilds nothing.
`SkyModel.Night` fills three frame uniforms after `airSun`: `moon` (towards it, and w = 1
when there is one), `moonRadiance` (`SkyModel.MoonRadiance` times `Atmosphere.SunTint` for
the moon's direction, so it reddens low and goes out below the horizon like the sun) and
`stars` (x the brightest star's peak, `SkyModel.StarBrightness` faded in by a smoothstep
on the sun's elevation from −`StarsAppear` to −`StarsFull`, and y the rotation). All
three are zero under a gradient sky, and reflection probe captures draw none of them; `HideStars` and
`RenderEffects.Stars` zero only x. `moonDisc()` in `sky.glsl` treats the moon as a ball
of radius `MOON_RADIUS`, which must match `SkyModel.MoonAngularRadius`, lit by `skySun`
with a little earthshine and three soft dark seas fixed to its face. `starLight()` turns
the direction about y, cuts the sky into a 120-per-unit grid of cells, and a hashed 4% of
cells hold one star kept off the cell's edges; each is a Gaussian at least 0.7 pixels
wide whose peak drops as it widens, so its total light, and so its look, holds as the
view zooms or moves. The pixel's width comes from the direction one pixel over, since
`fwidth` is undefined in a branch only some pixels take.

### Photographed skies

`Super.Cook/Cookers/SkyCooker.cs` turns an equirectangular `.hdr` into `SkyImageData`, a
data part: six rgba16f faces 256 texels across with every mip, laid out like
`cubeDirection` in `environment.comp` (`SkyImageData.FaceDirection`), with the picture's
middle towards −Z. Each face texel averages a 4 × 4 grid of bilinear reads of the picture.
Before that it finds the sun: the brightest texel, kept only if it is over 20 times the
picture's mean, and every texel within 5° of it that is over 10 times the mean. The
patch's light above the mean of the ring out to 7° becomes a disc as wide as the patch,
spread evenly over it (clamped to 65504 for half floats); its direction is the centre of
that light, and the patch is cut down to the ring's level. `SkyImageData.ReadSunDirection` reads only the
header, so `content.Sky` knows the sun's direction without loading the faces.

`EnvironmentSky` keeps each `CreateSkyImage` cube in its list of images with its sun and an XxHash64
of its texels, and frees them only when it is disposed. `SkyModel.Photographed` gives a
`SkySun` with turbidity 0, the sun turned by the rotation, its disc scaled by 2^exposure and
clamped to 30000, and the image, rotation and scale; `EnvironmentUniforms` writes these to
the Environment block's `image` (1, cos, sin, scale). The cube sits in binding 3 of every
cube shader's layout; while no image is set, `EnvironmentPrefilter` binds `_noImage`, a
one-texel black cube, so the layout never changes. Binding 4 holds the clouds' weather map,
which `SceneLighting` makes first, in a `CloudNoise`, and hands to `EnvironmentSky` (see "Clouds"
below). Swapping the image rewrites that
binding, so `EnvironmentSky.Follow` waits for the device to go idle first; turning or brightening it is an
ordinary sky change. `photographed()` turns the direction, reads the mip whose texels are
about as wide as the target's, and adds the disc only where `draw.disc` is 1, so the sun
shows in the sharp level and, through `lighting.frag`'s nothing-drawn branch, behind the
scene, but the direct light gives everything else. `EnvironmentHash`,
`Reflections.LightingHash` and `ProbeLightingKey` include the content hash or handle, the
rotation and the exposure, so the bakes and probes see a new picture.

### Height fog

`fog.glsl` holds the fog that `lighting.frag`, `transparent.frag` and `particle.frag`
apply after lighting, before the haze. The density is `d·exp(-k(y - h))`, so along a ray
between heights y₀ and y₁ over length L the optical depth has a closed form,
`d·L·(exp(-k(y₀ - h)) - exp(-k(y₁ - h)))/(k(y₁ - y₀))`. The code takes it from the lower end
y_low, as `d·exp(-k(y_low - h))·L·(1 - exp(-x))/x` with x = k|y₁ - y₀|, because the plain
difference breaks in floats: high above the fog the near term rounds to 0 and the far one
over the climb to infinity, and far below it both overflow, giving NaN either way. Here the
share `(1 - exp(-x))/x` stays in (0, 1], so the depth is at worst 0 or infinite. A ray
with x under 1e-4 is taken as level, `d·exp(-k(y_low - h))·L`, which is off by under 0.005%;
just above that, float rounding in `1 - exp(-x)` is off by up to about 0.06%. `Passes/Fog.cs` holds the same sum in C# (`Fog.Transmittance`) for the tests. A
surface keeps its light times the transmittance T and gains the fog's colour times 1 - T.
The light held apart for the subsurface blur is dimmed by T too. Glass adds the fog's
colour times its coverage, since what shows through it was already fogged when the opaque
scene was lit; particles add it before their premultiply. The fog's colour is
`skyBehind()` in the view direction lifted to the horizon, so no disc and no ground, plus
`SunScatter` times each sun's radiance times `pow(max(dot(view, sun), 0), 8)`. The sky
background itself gets none.

The frame uniforms carry `fog` (density, height, falloff, sun scatter). `Fog.Pack` zeroes
it with `RenderEffects.Fog` off and under water, and a density of 0 makes every shader skip
the fog. Light probe updates and reflection probe captures never apply fog
(`probe_capture.frag` and `reflection_capture.frag` have none). Light probes and reflection probes therefore capture clear air: fog belongs to the
view that looks through it, not to the light in the scene. That is why the fog is in neither
the light probes' lighting key nor `Reflections.LightingHash`, and changing it recaptures nothing.

Two limits follow from where the fog is drawn. Screen-space reflections read the previous
finished frame, which is already fogged, so a reflected surface gets its fog once on the way
to the mirror and again from the mirror to the camera: a little too much fog in reflections.
And since the sky background gets no plain fog, the sun's glow shows on geometry seen against the
sun but not on the open sky beside it, so a silhouette can sit brighter than the sky around it.
With the volumetric fog on, the sky does get the volume's light, so this only shows past
`VolumetricDistance`.

### Volumetric fog

Near the camera the height fog is worked out in a froxel grid instead of in closed form.
`Passes/VolumetricFog.cs` holds the grid's size and what the frame uniforms get, and
`Vulkan/VolumetricFogVolume.cs` the GPU side. The grid has one cell per c×c scene pixels
(after render scale, rounded up) and S slices, where c is `Renderer.Settings.VolumetricFogCellSize`
(4 to 32, 8 by default) and S is `Renderer.Settings.VolumetricFogSlices` (16 to 128, 64 by default).
Slice boundary i lies at view depth `n·(f/n)^(i/S)`, where f is `VolumetricDistance` and n, where the exponential split
starts, is the smaller of 1 m and f/2. Cell 0 runs from the camera to boundary 1 and every
other cell from its boundary to the next. So the first cell is one deep block, 0 to about
1.06 m at the default reach of 48 and 64 slices, and past it the slices are thin and grow with distance:
about 6 cm just past 1 m and about 2.8 m at 48 m. Fog within a metre of the eye is too thin
to show any detail, and the first cell's light is faded in linearly from the camera (see
`fogInFront()` below), so it is one cell rather than several. The frame uniforms carry `volumetric` (reach, n, anisotropy, and 1 when last frame's
volume can be used), right after `curve`, and then `volumetricGrid` (S, c, the number of
fog volumes). The shaders read S from there; the cell size reaches them only through the images' size. `VolumetricFog.Pack` zeroes it, which makes every
shader take the plain path untouched, with `RenderEffects.VolumetricFog` off, a distance of 0,
while a probe is captured, and when there is nothing to draw: neither a scene
fog with density (and `RenderEffects.Fog` on) nor a fog volume (and `RenderEffects.FogVolumes` on).
Under water (see "Under water" below) the reach is `UnderwaterSettings.ShaftDistance` instead
of `VolumetricDistance`, and the volume is drawn with or without fog, since it holds the water.

Three rgba16f 3D images, about 35 MB at 1600×900, stay in the general layout for good. They
are made the first time a frame draws the fog, at the scene's size, and remade with it, or,
after a device wait, when the cell size or slice count changes, which drops the history.
Turning `RenderEffects.VolumetricFog` off, or both `RenderEffects.Fog` and
`RenderEffects.FogVolumes`, frees them after a device wait, and turning one on again makes
them anew with no history. Without them binding 8 of
the frame group holds a 1×1×1 texel of (0, 0, 0, 1), which lets everything through. Two passes run after the shadow maps and the cluster lists, before
the lighting pass, and the shadow maps' barriers list the compute stage among their readers.
`GpuTimer` reports the two together as "Volumetric fog", and the light lists before them as
"Light clusters". At 1600×900 they take about 0.16 ms in the Courtyard. In the Crypt at
1920×1080, with its floor mist and live probes, they take about 1.3 ms, of which about 0.5 ms
is the probe light (0.8 ms with `RenderEffects.LightProbes` off), because its many lights make
the inject pass work harder. The cost grows with the cell count, so a larger `Graphics.Atmosphere.VolumetricFogCellSize`
or fewer `VolumetricFogSlices` is the first thing to try when the fog is slow, and with the number of
fog volumes, as each cell sums every one.

`volumetric_inject.comp` writes one of two injected volumes and samples the other as
history. For each cell it finds the view ray through the cell's centre from
`inverseViewProjection` (two points unprojected, so a parallel view works too) and picks
a depth inside the cell from a 3-bit reversed counter of `frameNumber`, the base-2 van der
Corput sequence of 8, so a fixed frame number gives the same points. It stores the
extinction σ in alpha, per metre, and in rgb the light scattered towards the camera per
metre, σ_s·L. σ is the height fog's `fogDensity()` plus each fog volume's density there
(see "Fog volumes" below), and σ_s is the same sum with each volume's density times its
colour, so height fog scatters what it stops and a coloured volume stops every colour but
scatters only its own. When σ is 0 the cell skips the lights. L is
the ambient `fogAmbient()`, plus each sun's
radiance times one tap of its shadow cascade times the Henyey-Greenstein phase of the angle
between the view ray and the sun, plus each point and spot light from the cell's cluster
times `localLightReaching()`, one tap of its shadow tile (`localShadowInAir`), its
`Volumetric` strength (`fade.z` in `light_data.glsl`) and the phase. The sun's shadow in air
fades out with distance as the surfaces' does. `fogAmbient()` is `probeAirLight()` from
`probes.glsl`, the probe sum with its `air` flag set: each probe's irradiance is the mean of
facing up and facing down, which is E/π, so it reads the radiance of an even sky, and the air
scatters the same every way, so no 1/π is needed. Air has no surface, so the flag also drops
the sum's facing weight and its push along the normal, which halves the atlas reads. The soft
light changes little across a few cells, since the probes are a metre or more apart, so each
invocation of the inject pass lights a block of 2×2 cells (`BLOCK`, matched by `InjectBlock` in
`VolumetricFogVolume`, which dispatches groups of 16×16 cells) and finds the ambient once for
them, on the block's middle ray at the first cell's depth that has air to light. Together these
took the probe light in the Crypt from about 2.9 ms to about 0.5 ms at 1920×1080.
It reads the probe atlases at set 1 bindings 11 and 12 (`PROBE_ATLAS_SET 1`), when the
frame has a probe volume or cascades. Where no probe answers, it falls back to the
sky light `fogSkyLight()` (the plain fog's colour without its sun glow). The probe
counts are zero while a probe is captured, so the fallback covers that too, though the
fog is off then anyway. Cells that straddle a wall take light from probes on both sides,
so fog touching a closed room's wall leaks a cell's width of the outside light. Then the cell's world point is projected
with `previousViewProjection`; if it lands on screen and inside last frame's slices, the
history at that spot is blended in at 90%. Off screen, outside the slices, or on the
first frame after the fog was skipped, the new value stands alone.

`volumetric_integrate.comp` walks each column front to back. A cell's length in metres
is its depth span times the length of the ray's per-unit-depth step, its transmittance
`exp(-σ·L)`, and it adds `kept·rgb·(1 - T)/σ`, the cell's scattered light summed through
its own depth, or `kept·rgb·L` when σ is below 1e-6. For height fog, where rgb is σ times
the light, that is the plain fog's rule of colour times what is hidden. Texel i of the
result holds the light in front of, and the transmittance to, the far side of cell i.

#### Under water

Under water the volume holds the water near the camera, and the shafts of light that
`water.glsl` used to march per pixel are cells of it, so the sun's shadow cuts them. The
height fog's uniforms are zeroed under water, so σ is only the fog volumes'. Inject adds
`waterInScatter()` to every cell's rgb whatever σ is: the water's own light,
`waterAbsorption·waterColor(towards)`, which summed through the water gives the closed
form's tint, and with `ShaftStrength` above 0 and a light, the shafts, `ShaftStrength` times
the caustic pattern at `SHAFT_PATTERN_SCALE` traced up to the surface, one tap of the sun's
shadow in air, `0.5 + 0.5·dot(towards, l)` and `waterAbsorbed()` over the way down, in
the shallow colour. Integrate keeps a transmittance per channel for its running light,
with σ plus the water's absorption, since the water stops red, green and blue apart, but
stores in a only the fog volumes' share, `exp(-Σσ·L)`, as readers work the water's own share
out from the distance.

`throughWater()` reads the volume at the point and returns
`near.rgb + near.a·(color·kept + waterColor·(keptAtReach - kept))`, where kept is
`waterAbsorbed()` over the whole distance and keptAtReach over the part of it inside the
reach, so past the reach the closed form's tint carries on from where the volume ends. Inside
it keptAtReach equals kept and only the volume's light is added. With the volume off it is
the closed form as before, with no shafts. `fogInFront()` takes the plain path under water,
which is clear, so glass and particles keep their old look; particles still leave out the
shafts, which would be added once per puff. With `ShaftStrength` at 0, the Reef's water
matches the closed form to within one level of 255 in every part of the frame.

#### Fog volumes

`view.Effects.FogVolume` keeps up to 64 `FogVolumeDraw`s a frame in `FrameView.Extras.FogVolumes`, and
`FogVolumePack` packs them into 128-byte std430 `GpuFogVolume`s: the inverse transform, the
colour and density, the shape, edge fade, noise and 1/noise size, the wind with the radius
of a sphere round the centre that holds the shape (√3/2 times the longest axis), and the
centre. Set 1 of the fog passes holds them at binding 5, in one buffer the CPU writes per
descriptor set (see [Buffers the CPU writes every frame](gpu-layer.md#buffers-the-cpu-writes-every-frame)). The set a frame binds alternates with each frame that draws the fog, so the
frame that last read a buffer is at least two fog frames back and its fence has been waited
on before the renderer writes it again. `volumetricGrid.z` is the count.

`fog_volumes.glsl`'s `fogVolumeDensity()` skips a volume whose bounding sphere doesn't hold
the point, moves the point into the unit shape and finds how far in it is, 0 on the surface
and 1 at the middle: `1 - 2·max|p|` for the box, `1 - 2·|p|` for the ellipsoid, the smaller
of `1 - 2·|p.xz|` and `1 - 2·|p.y|` for the cylinder, and for the cone the radius
`0.5·(0.5 - y)` in place of 0.5. Outside is below 0. The density rises linearly over the
edge fade, and with noise it is multiplied by `mix(1, n, noise)`, where n is three octaves of
gradient noise at `(p - centre - wind·time)/noiseSize`, in world metres, pushed apart with
`smoothstep(0.25, 0.75)`. `FogVolumePack.Density()` is the same in C# without the noise, for
the tests.

`fog.glsl`'s `fogInFront()` replaces the old transmittance and fog light in
`lighting.frag`, `transparent.frag` and `particle.frag`. With no volume it is the plain fog
exactly. Inside the reach it reads the integrated volume trilinearly at the surface's
screen position and depth; in the first cell it fades linearly from nothing at the camera.
Past the reach it adds the plain fog from the volume's far edge to the surface,
`inside.rgb + inside.a·plain`, with transmittance `inside.a·T`. `fogOverSky()` does the
same for the sky background at the reach, so shafts show against the sky.

The grid is coarse, so the limits are those of froxel fog. Light bleeds a cell, 8 pixels,
across silhouettes, and a thin shaft narrower than a cell blurs into its neighbours. The
history makes a moving light or a fast camera smear for a few frames. Inside the volume
the sun's glow comes from the phase function, not `SunScatter`, so its shape changes at the
reach unless the two roughly agree.

### Clouds

The clouds follow Schneider's Horizon Zero Dawn talk (2015) and Nubis (2017): a layer of cumulus
over a curved planet, shaped from tiling noise and a weather map, marched at a fraction of the
screen's size and filled out over frames. Their light is Beer's law with a two-lobed
Henyey-Greenstein phase, Wrenninge's octaves of multiple scattering ("Oz: The Great and
Volumetric", 2013) and Hillaire's energy-conserving step (Frostbite, 2016). The user guide is
"Clouds" in rendering.md.

`CloudModel` decides everything on the CPU. `Tier` gives 0 (no clouds) unless the sky is physical
(`SkyModel.Physical`: a turbidity and no photograph), `Weather.Clouds` has some (`Any`: coverage or
cirrus) and `RenderEffects.Clouds` is on; then 1, a flat layer, with `RenderEffects.VolumetricClouds`
off, and 2, the march, with it on. `KeyLight` picks the light on them: the sun while it is above
`SunSets` (the sine of -0.05) or there is no moon, then the light aimed at the moon (`SkyModel.IsMoon`),
or none, when only the sky lights them. `Pack` fills the frame block's `FrameCloudBlock`: the rays
relative to the camera and last frame's matrix for the reprojection, the shape (coverage, density,
base, depth), the light, and where the camera stands in each noise texture once the wind has carried
it. `Drifted` works that out in doubles and wraps it to the texture's period, so a game that runs for
months keeps its precision; the cirrus drifts at twice the wind and the detail noise adds a churn of
its own, so edges move even in still air.

On the GPU, `CloudStage` keeps the clouds' resources and decides each frame whether they are drawn:
`CloudNoise` holds the noise textures, `CloudTargets` the shadow map, the march, the picture and its
two histories at one size, and `CloudPasses` the three compute passes and their groups, which run on
the GPU layer (see [GPU layer](gpu-layer.md#gpu-layer)).
`KeepTargets` makes or frees the targets before a frame is recorded, so a resize remakes them there
too.

#### Noise

`cloud_noise.glsl` holds periodic gradient and cellular noise hashed with PCG3D (Jarzynski and Olano,
JCGT 2020), and `cloud_noise.comp` bakes it into three textures, each tiling across a period of the
ground that `CloudModel` matches: a 128³ shape texture over 6000 m (a gradient noise carved by
cellular noise into heaps, and three finer cellular octaves), a 32³ detail texture over 500 m to fray
the edges, and a 512² weather map over 40960 m that says where the clouds gather and holds the
cirrus's streaks, read four times finer. The weather map, 2 MB, is made with `CloudNoise`, before the sky, since the
sky captures read it whether or not the clouds are drawn yet; the shape and detail are made the first
time a frame draws clouds, with the targets, and kept from then on: a sky that clears and clouds over
again, as a look easing in and out does, never waits for the device. Only a new size makes the targets
again, and only while the clouds are drawn. While they're off the frame block says so (`CloudLight.w`
0, `CloudShadow.w` -1) and the flare's visibility pass takes a flag, so nothing reads the last clouds
left in the kept picture.

#### The march

`cloud_march.comp` runs at a quarter of the screen's width and height, on one pixel of each 2×2 of
the half-size picture per frame (`CloudFrame.x` turns through the four). Its rays are spread over
the picture's own size, from `CloudLean.zw`, since the picture rounds an odd scene up and so isn't
always twice the march's size. Each ray finds where it
enters and leaves the shell between the base and the top (`cloud_layer.glsl`, worked out from the
difference of heights so the planet's radius doesn't swamp single precision), from below, above or
inside, and takes `Steps` (64) steps straight up and up to 128 across, out to 80 km, with a jittered
start. A step first reads the shape alone and reads the detail only where there is cloud; past 10 km
the detail fades out, since it would only shimmer. Each sample's light is the sun through
`cloudDepthTowardsLight` (a few lengthening steps towards the light, the far ones without detail),
the scattering octaves and a powder term that darkens the edges facing the light, plus the sky around
it from the physical sky's sky-view table, darker at the bottoms. The march stops once less than 1%
shows through. It also keeps the light-weighted mean distance, and the air between the camera and the
clouds hazes them over that distance with the sky's extinction at the ground times `AirThinning`, so
far clouds melt into the horizon. On tier 1 a single layer at `FLAT_FRACTION` (0.15) of the way up
stands in for the march: one density sample, lit the same way, with a thickness from the layer's depth.
The cirrus is a sheet at 8000 m, behind the cumulus, on both tiers.

`cloud_resolve.comp` fills the half-size picture. The pixel marched this frame keeps half the fresh
value (`FRESH`) against last frame's; the other three take last frame's, reprojected where the
clouds were (a ray that met no cloud is taken as 1000 km off, so only turning moves it) and clamped
to the colours the march found around them, so they follow the view without smearing. Without a
usable history they take the march blended between its texels. The picture is written twice, once
for this frame's readers and once as the next frame's history. rgb is the clouds' light and a how
much of what lies behind shows through.

The frame group holds the shadow map at binding 14 and the picture at binding 15; until the clouds are
drawn both are stand-in texels that let all the light through. `lighting.frag`'s `underClouds()`
puts the picture over the sky, and over a surface farther than where its ray enters the layer, so
mountains standing in the clouds are hidden by them. `GpuTimer` reports the shadow, march and resolve
together as "Clouds"; at 1920×1080 in Hamlet the march costs about a tenth of a High frame and the
flat layer about a twentieth of a Medium frame.

#### Shadows

`cloud_shadow.comp` draws a 512² map round the camera, ±5000 m, of how much of the key light reaches
the ground through ten steps of the layer towards it, never less than 8%, since light the clouds
scatter forwards still gets through. `Pack` snaps its centre to a texel so it doesn't crawl as the
camera moves. `cloudShadowAt()` in `cloud_shadow.glsl` projects a point along the light to the
ground and reads it, for the light in `CloudShadow.w` only (-1 when `RenderEffects.CloudShadows` is
off, the coverage is 0 or there is no key light), and fades towards the clouds' average at the map's
edge so distant hills don't show its border. `water.glsl`'s sun radiance multiplies by it, which
reaches the lighting pass and the particles, and `volumetric_inject.comp` multiplies each sun's
shadow in air by it, so the fog's shafts fall between the clouds.

#### In the sky captures

The environment's captures can't afford the march, so `environment.comp`'s `overClouds()` draws the
cirrus and a single flat layer from the weather map's puffs, lit with the same `cloud_light.glsl`, on
reflections mip 0 and the `Sky` cube (`Clouds = 1`). The `Sky` cube feeds the soft light, so an
overcast sky greys and dims what it lights. The background leaves them out, since the lighting pass
draws the real ones over it, and the source cube does too, so the rough reflections have no clouds.
`CloudModel.Capture` gives the captures their clouds: none when the tier is 0, the light divided by
the environment's intensity, since the captures are scaled by it later, and the weather position
snapped to `CaptureStep` (250 m), so the wind moves the captures on in steps, about every half minute
at a fair breeze, rather than redrawing them every frame. `EnvironmentSky` hashes the view's clouds
whether or not they are drawn, so switching them off doesn't make a bake stale.

## Reflections

A reflection comes from the most accurate source that can answer. First, a ray walks
through the depth buffer (screen-space reflection) and reads what it hits from the
previous finished frame. Slightly rough surfaces tilt the ray at random per pixel and
per frame, and temporal anti-aliasing averages that into a blur. Rays that leave the
screen fall back to a reflection probe, and without a probe to the studio.

The rays are traced in a pass of their own, `reflections.frag`, between the occlusion
blur and the lighting, which `GpuTimer` reports as "Reflections". It writes
`GBuffer.Traced` (RGBA16F): the colour each ray found, with alpha how far to trust it,
or -1 where the surface is too rough to trace or nothing was drawn. `lighting.frag`
reads it at set 1 binding 15 and blends it over the probe's reflection as before.
`screen_trace.glsl` holds what the two shaders share: `traceStrength`, which says
whether a surface is traced at all, and which pixel of a block is traced this frame.

At `ReflectionResolution.Half`, the default, the target is half the scene's size each
way, rounded up, and each of its texels traces one pixel of a 2 × 2 block: the corner
`tracedCorner()` picks from the frame number, which goes round all four in four frames.
The traced pixel uses its own depth, normal and random numbers, so over four frames
every pixel gets exactly the ray it would have traced at `Full`. The lighting gives a
pixel the four traced pixels round it, weighted by how near they are, how close their
depth is (`TRACED_DEPTH_FALLOFF`) and how far their normal agrees (`TRACED_NORMAL_POWER`),
so a reflection doesn't leak across an edge. Rays that found nothing lower the trust
without darkening the colour. At `Full` the target is the scene's size and each pixel
reads its own texel. The lighting tells the two apart by comparing the target's size
with the depth buffer's, and a change of `Renderer.Settings.ReflectionResolution` rebuilds the
targets as a change of render scale does.

`LightingStage.RecordReflections` (`src/Rendition/LightingStage.cs`) leaves the pass out when nothing would be traced: with
`RenderEffects.Reflections` or `Specular` off, or with no last frame to read. It still moves the target to a readable layout, since the
lighting binds it, and `traceStrength` is 0 in the same cases, so it is never read.

A probe is a cube map captured from one spot inside a frame, then blurred per roughness
step. Each probe has a box for the space it describes, and a reflected ray runs on to that
box before the lookup, so reflections line up with where they really land instead of
sliding as the camera moves. The sample's probe sits inside the car, and sees out through
the backs of its one-sided faces, which captures cull. The lookup lives in `reflection_probes.glsl` (`probeReflection`), shared by
`lighting.frag` and `transparent.frag`, so glass reflects the probes the same way lit
surfaces do; the glass pass binds the probe cube array at set 2, binding 4. Glass sees no
screen-space reflection.

The probes live in one cube map array (`ProbeCubes`), RGBA16F with 128 × 128 faces
and six mips, about 1 MB a probe. `ReflectionProbes` keeps which probe each cube holds, a
line of probes waiting for a capture, and the blur. `Renderer.Reflections.Add` takes a
cube and puts the probe at the back of the line; `Reflections.Update` puts it in line
again with a new placement, keeping its place if it's already waiting. The array starts with
room for 8 and doubles, up to 64 (`ReflectionProbeOrder.MaxProbes`), when a probe is added
with no cube free. Growing waits for the GPU, copies every cube into the bigger array with the layer's
`CommandList.Copy`, a mip at a time, so each probe keeps its place, and the renderer makes the lighting group and glass's environment group again with
the new view. A probe keeps its cube until `Reflections.Remove` frees it for the next one
added, so removing one leaves the rest as they are, and `Reflections.Clear` frees them all.

Each frame captures at most one probe, the one at the front of the line, and nothing waits
for the GPU. `FrameReflectionCapture.Plan` takes it before the uniforms are written and has
`ReflectionCapturePass.Plan` keep the draws within 100 m (`ReflectionCapturePass.Reach`) that
`ProbeCapturePass.Captures` allows, and plan a sun shadow map of its own: a 1024² `ProbeSunShadow`
centred on the probe's box, reaching twice its half-diagonal, whose matrix goes to
`FrameUniforms.SunBlock.ReflectionSunMatrix`. `FrameReflectionCapture.Record` runs after the light probes'
update, inside the frame's command buffer. It draws the map, then the scene round the probe
into the six faces of a 128² capture cube, as the light probes' capture does: the shared
`ProbeCapturePass.CapturePipelines` and `CubeCapture`, in one multiview pass or a pass a face,
but culled one-sided pipelines and `reflection_capture.frag`. That shader lights each surface
with `probeDirectLight` from `probe_light.glsl` (the suns through the capture's map, every local
light through `localShadowInAir`) over pi, plus `softLight` from `soft_light.glsl`, which the
lighting pass uses too: the bake's probes, the live light probes, then the sky. A metal takes
its colour times the soft light. Texels nothing covered keep alpha 0, and
`reflection_sky.comp` fills them with the sky behind them, as the lighting pass draws it
without the sun's disc. `MipDraws` then halves the capture into a full chain of eight mips.
`ReflectionProbes.RecordFilter` blurs it into the probe's six mips with `ReflectionFilter`, which runs `reflection_probe.comp`:
64 GGX samples a texel, each read from the capture's mip whose texels cover about as much of
the sphere as the sample stands for (filtered importance sampling, Křivánek and Colbert,
2008), so the rough levels are smooth without hundreds of reads. The blur runs through the GPU
layer, with a bind group for each mip of each probe's cube, made the first time it is filtered
and again when the cubes grow: growing frees the old views, and a new one can get a freed one's handle, so the filter forgets every group's views then rather than trusting the handles to differ. The layer's barriers wait for earlier frames' reads of the
cube before the blur writes it, and the frame's own lighting waits for the blur, so the frame
shows the new picture. The probe's
placement is stored then, so a probe shows from the frame of its first capture. A frame that
throws between planning and recording puts the probe back at the front (`PutBack`).
`Reflections.CapturesDrawn` and `GpuWaits.WaitIdleCount` (`VulkanContext.Waits`) let tests and `--profile` check
that captures happen without stopping, and the GPU timer shows the capture and blur as the
"Reflection probes" pass, after "Light probes".

Each frame `ReflectionProbeOrder` picks the probes whose box the view can see and sorts
them: higher `ReflectionProbe.Priority` first, then the smaller box, then the lower cube,
so a room's probe goes before the yard's round it. It writes them in that order to the
frame's probe buffer (frame group binding 13, `GpuReflectionProbe`, whose `BoxMin.w` is the
probe's cube in the array), and the depths their boxes span widen the clusters' slices
(`LocalLights.Prepare`'s `cover`). `cluster.comp` then marks, in two words a cluster, the
probes whose box touches the cluster's piece of the view, boxed in the world. The clusters
are built whenever there are local lights or probes in view. `probeReflection` walks the
pixel's cluster's bits from the lowest, which is the probe trusted most, and blends at
most four (`BLENDED_PROBES`): each takes what the ones before it left, fading out over its
`blend` towards its box's sides, and the studio fills what's left.

`Renderer.Reflections.LightingHash` sums up what lights every probe's picture: the light probes'
`RendererReflections.ProbeLightingKey` (the suns, the environment's version and intensity, the clear sky, whether
sun shadows are drawn, and the `SunShadows`, `Materials`, `LightShadows`, `Emissive` and
`Underwater` switches), the `LocalLights` and `EnvironmentLight` switches, the light probe box,
whether the light probes are in use and have settled at least once since their storage was
made, and the bakes drawn and whether one is still fading in (see [Each frame's bakes](bakes.md#each-frames-bakes)). A
probe captured while the light probes fill in is redone once they first settle. The live
`ProbesSettled` isn't used, because it turns false whenever the camera crosses a cell of the two
finest cascades or a light changes. `RendererReflections.LightsHash` adds, per probe, the point
and spot lights that reach its box: their keys, ranges, cones and shadow switches. Their colours
and positions are left out, so a flickering candle or a swinging lantern, which moved 0.6 m and
crossed any grid fine enough to matter, doesn't keep probes busy. The camera and the view's
shadow settings are out of both, since a capture frames the sun on its own box.

Super places probes with `view.Indirect.ReflectionProbe`. `ReflectionProbeUpdater.Update`, before
each frame's `Render`, asks `ReflectionProbeSchedule.ShouldCapture` about each key: a new key, or
a request that differs from the last one asked for (moved, a new box, version or update mode),
always asks; then `ProbeUpdate.OnChange` asks when the two hashes combined differ from the last,
`OnRequest` never, and `Always` whenever the renderer isn't still waiting to draw its last
capture, so every `Always` probe takes its turn in the line. It adds new keys and updates the
rest, and only then tells the schedule with `Asked`, so a call that throws leaves the two in
step. A key missing from a frame is removed alone, and the rest keep their pictures. With the
`Reflections` switch off Super wants no probes, so it removes them and glass falls back to the
studio cube. A screenshot renders one more frame per probe after the light probes settle, since
each waits in line at most once.

### Planar reflections

`PlanarStage` (`src/Rendition/PlanarStage.cs`) draws the scene a second time from the camera
mirrored in one level plane, and the lighting pass lays that picture over the traced reflection
on surfaces that lie in the plane. `PlanarStage.PlaneHeight` picks the plane:
`FrameExtras.ReflectionPlane` when the frame has one, else the puddles' level while
`RenderEffects.Puddles` is on, and none at all with `RenderEffects.PlanarReflections` off. Super
fills `FrameExtras.ReflectionPlane` from `view.Surroundings.ReflectionPlane`, which the newest
`MirrorPlane` component sets.

`MirrorView.TryMake` (`src/Rendition/MirrorView.cs`) builds the mirror's matrices from the
camera's. The view is the camera's view times the reflection in the plane, and a flip of x
afterwards keeps the triangles' winding, so the ordinary culled pipelines draw it. The near
plane is then swapped for the mirror plane itself with Lengyel's oblique clip (Lengyel,
"Oblique View Frustum Depth Projection and Clipping", 2005), in reversed-Z, so nothing below the
water is drawn and no clip plane is needed in the shaders. Leaning the near plane squeezes depth,
so the z row is scaled to keep the plane's farthest corner of the view in front of the far plane
(`DepthReach`, 0.999). Under an orthographic camera w is 1 everywhere and the view ends at its far
plane, so depth falls with height alone and the z row is scaled to the highest of the eight corners of the box it
sees instead (`Highest`). The camera must stand at least `MirrorView.LowestCamera`, 1 cm, above the
plane, or the frame has no mirror; level with it, the oblique plane would hold the eye.

The picture, `MirrorTargets`, is half the scene's size each way, in two layers of one
`R16G16B16A16_SFLOAT` array with up to seven mips (`MaxMips`), and a depth buffer.
`MirrorPipeline` draws into it through `SceneDraws.Record`: `mirror.vert` places the camera's
own draws, with their skinning, swimming and wind, and `mirror.frag` lights them as a reflection probe's
capture does: `probe_light.glsl` for the suns, through the frame's own cascades in one
comparison, and the local lights, then `soft_light.glsl`. The light leaves each point towards
the mirrored eye, which is where the real camera sees it from through the plane. Layer 0 takes
the colour with a coverage of 1, and layer 1 how high the surface stands over the plane; both
are cleared to 0. `MipDraws`, which the glass pass's copy of the picture shares, then
halves both layers down the chain, so each mip holds the coverage-weighted average of what was
drawn. `FrameDrawPicker.SelectMirror` picks the draws with the mirrored view's frustum and
level of detail, and the mirror's set (set 2) holds the light probes' atlases, the sun's
cascades and the environment's irradiance, made as a layer group by `LitCaptureGroup`, which
`ReflectionCapturePass` shares. `GpuTimer` reports it as "Planar reflection", after
"Reflection probes". While no frame wants a mirror, `KeepTargets` shrinks the picture to one
texel, and each change of size waits for the GPU once.

`planarReflection` in `lighting.frag` reads the picture at set 1 binding 18. A surface takes it
within `PLANAR_NEAR` (1 cm) of the plane, fading out by `PLANAR_FAR` (5 cm), facing up and with
roughness under 0.8, and it fades towards the picture's edges. The point is projected with the
mirror's view-projection; a bumpy normal moves it by the difference between its reflected ray
and the flat plane's, times `PLANAR_BEND`. The blur works the way contact hardening does for a
soft shadow: a ray spreads by about the GGX alpha (roughness squared) for each metre it goes,
and it goes as far past the plane as the thing it meets stands above it, so the spread on the
mirror's picture is `w · alpha · h / (h + c)`, where `h` is that height, `c` the camera's height
above the plane and `w` the picture's pixels per unit of tangent. An orthographic camera's rays are parallel, so
the spread is `w · alpha · h` with `w` the picture's pixels per metre; `PlanarStage.Write` marks it by writing -1 for
`c`. That picks the mip. The height
is read from layer 1 at a mip as wide as the widest blur could reach, so a point beside a post,
where nothing was drawn, still blurs it over; then read again only as wide as the blur that gave,
so the post's foot comes back sharp. The colour is divided by its coverage, and by the
environment's intensity, since the lighting multiplies every reflection by it again. The
reflection is mixed over the traced one by its weight times the coverage, and over the clear
coat's reflection too, at the base roughness.

What the mirror leaves out: grass, the marched clouds, glass, particles, decals and fog, since
they draw in passes of their own after the lighting, and every pass after the lighting, such as
ambient occlusion, bloom, depth of field and paint. Its surfaces are lit without their shine and
without the traced, probe or planar reflections, and the sky behind them is left as coverage 0,
so the probes and the traced reflection fill it. Ghosts and dithered fades are drawn solid.
`PlanarReflectionGpuTests` checks that a glowing panel above the camera's view shows in a smooth
floor only with the switch on, and that a post on a rough floor reflects narrow at its foot and
spread further from it.
