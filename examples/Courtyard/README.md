# Courtyard

Materials made in code, on a scene made in Blender.
A sunlit courtyard's bricks, stone, mud, wood, sacking, whitewash, rusty iron and window glass are [material graphs](../../docs/materials.md) that are cooked into textures when the game builds.

```
dotnet run -c Release --project examples/Courtyard
dotnet run -c Release --project examples/Courtyard -- --screenshot shots/courtyard.png --seed 1 --ticks 60 --size 1600x900
```

![The courtyard before and after: on the left the shade is nearly as bright as the sun, the lantern floods the wall and the bricks are all one orange-red; on the right the shade is a clear step darker, the lantern only warms the wall round it, and the bricks range from dark clinkers to pale ones in grey mortar](../../docs/media/courtyard-light.webp)

A brick wall has a pier, a deep-set arched window with a small room behind it, ivy, a peeling patch of whitewash, a glass wall lantern and a cast-iron drainpipe.
A string course, quoins round the window and two iron anchor plates give it detail, and a plinth of dressed stone runs along its foot, with a cart wheel leaning on it.
Beside it stands a dry-stone wall of split stones in uneven courses, each stone tipped, coloured and set out a little differently, capped with slabs set on edge.

![The dry-stone wall before and after, close up: on the left rounded, pillow-shaped stones all one grey with wide black gaps between them and a net of cracks over every face; on the right flatter split stones with tight joints, standing out by different amounts, in warm, blue-grey and pale stone with faint bedding and spots of lichen](../../docs/media/courtyard-drywall.webp)

A flagstone path forks round a puddle.
One arm runs towards the camera through muddy ground with a rut and boot prints, past a barrel, a plank, rubble, leaves and patches of grass, to a deck with two crates and three grain sacks.
Out of frame, up-sun to the left, stands a tree.
A `Wind` entity sways the grass, and a little of it reaches the ivy and the tree's leaves (see [Wind](../../docs/rendering.md#wind)).

## Wear and grime

Up close the wall shows its age: damp rises above the plinth, dirty water has run down from the sill, and rust has washed down from the anchor plates.
These are [decals](../../docs/rendering.md#decals) the game projects onto the wall, so the grime darkens and roughens the bricks and the mortar while each brick's edges still show through.

- `WallStains` lays the damp, the drip and the rust.
- `GravelSpills` scatters gravel kicked off the path along its edges and round the barrel's foot, never in the puddle or on the middle of the path.
- `content/decals/courtyard.json` places the rest by hand: dirt round the things that stand on the ground, rust on the barrel, moss, wet ground and a trail of boot prints.
  The game loads the list with `content.LoadAll` and lays each with `content.Surface`, so a list that names a material that wasn't cooked stops the game as it loads.

D turns the decals off and on.
The mortar sinks in with parallax, a grit graph laid over the bricks and stones keeps them grainy a step away, and broad patches of light and dark laid by world position hide where the textures repeat.

![The wall right of the window before and after: on the left bricks in a narrow range of reds and orange-browns; on the right bricks from dark plum through reds and orange-browns to ochre and pale buff](../../docs/media/courtyard-realism-wall.webp)

Where the whitewash has flaked away, its graph cuts holes in the coat, so the wall's own bricks and mortar show through.

![The whitewash before and after: on the left the flaked patches are painted with orange brick that has no mortar; on the right the holes show the real wall's bricks and mortar lines](../../docs/media/courtyard-whitewash.webp)

## Downloaded models

The lantern, the crates and the wheel are models from Sketchfab, kept in `art/assets`.
The Blender script imports them, places them and puts them in the model with their own textures.
They're used under [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/):

- [Outdoor wall lamps](https://skfb.ly/oxOIo) by rsg3tank.
  The lantern is one of its four lamps, given the window frames' dark metal, the window glass and a glowing bulb.
- [Wooden Crate](https://skfb.ly/oyqQN) by Memorie.
- [Wooden_wheel](https://skfb.ly/6XMBR) by DOMNIN.
  Its metalness map is left out, because it made the weathered wood shine like metal, and the sidecar warms the wood a little.

![The wheel, the crates and the sacks before and after: on the left even brown deck boards and smooth mud with a few grass tufts; on the right deck boards each their own tone, silvered in patches, coarse mud and more grass round the wheel](../../docs/media/courtyard-realism-props.webp)

![The wall before and after: a green gooseneck lamp, a lathe-built wheel and a crate made from boards in code on the left, and the glass wall lantern, the wheel and the crate from Sketchfab on the right](../../docs/media/courtyard-models.webp)

## Light

It's a clear afternoon, and the tree's canopy breaks the sun into dappled light across the wall and the window.
Each setting is in `CourtyardYard.cs`:

- `new Shadows(7f, 3, SunSize: 0.02f, Contact: 0.3f)` sets the sun close to its real size, so the leaves' shade stays crisp 10 m from the wall, and its 0.3 m contact shadows seat the stones, the barrel and the sacks on the ground (see [Shadows](../../docs/rendering.md#shadows)).
- The sky is worked out from the sun with `Turbidity = 2.5f` at its full `Brightness = 1f`, so the shade is cooler and a clear step darker than the sunlight (see [The sky](../../docs/rendering.md#the-sky)).
- The light probes that follow the camera fill the yard, so light bounced off the sunlit brick warms the shade round it (see [Bounced light](../../docs/rendering.md#bounced-light)).
- Ambient occlusion over 0.8 m at full strength darkens the corners and the foot of each wall.
- A reflection probe at head height in the middle of the yard lets the window and the puddle mirror the wall, the deck and the house, not only the sky.
- `new Puddles(-0.045f, Band: 0.035f)` fills the hollow in the mud and the deepest boot prints with water, and darkens the mud for the last 3.5 cm above it (see [Puddles](../../docs/rendering.md#puddles)).
- The lantern is a dim point light at its bulb, with no shadows, that warms the wall just round it.
  Another point light at the back of the room makes the old glass glow, as if someone is home.
- Above full HD the sun's shadow maps double to 4096, so their texels don't show in a large picture.
- The camera meters with auto exposure, and `Exposure = 1.15f` adds a little over a stop to what it picks (see [Auto exposure](../../docs/rendering.md#auto-exposure)).
- The finish adds a touch more contrast and saturation, a warm white balance, a little sharpening, a little bloom and a vignette.
- The lens is a 35 mm focused on the window 11 m off, at f/8, so the flagstones at your feet soften a little (see [Focus](../../docs/rendering.md#focus)).
- The sky sets a light fog, `new FogSettings(Density: 0.004f, Height: -0.1f, Falloff: 0.15f, SunScatter: 0.6f)`, thickest on the ground, so the far wall sits a touch back in the air (see [Fog](../../docs/rendering.md#fog)).

![The puddle before and after: on the left a flat dark sheet in smooth red-brown mud; on the right dark silty water that mirrors the flagstones and the wall, in coarse churned mud with pebbles and broken brick](../../docs/media/courtyard-realism-puddle.webp)

## Keys and scripts

Each key flips one of the [graphics settings](../../docs/rendering.md#graphics-settings), and a script presses it for a screenshot:

| Key | What it turns off and on | Setting | Script |
| --- | --- | --- | --- |
| M | Materials, so everything is plain grey clay and you can judge the light and the shapes | `Graphics.Surfaces.Materials` | `plain` |
| F | Fog | `Graphics.Atmosphere.Fog` | `clear` |
| V | [Volumetric fog](../../docs/rendering.md#volumetric-fog), which makes the air in the sun a touch milkier than in the shade | `Graphics.Atmosphere.VolumetricFog` | `plain-fog` |
| E | Auto exposure, so `Exposure = 1.15f` becomes a fixed exposure | `Graphics.Picture.AutoExposure` | `fixed` |
| D | Decals | `Graphics.Surfaces.Decals` | `clean` |

```
dotnet run -c Release --project examples/Courtyard -- --script plain --screenshot shots/courtyard-plain.png --seed 1 --ticks 60 --size 1600x900
```

## The model

The model is `content/models/courtyard.glb`, written by `art/courtyard.py` in Blender.
To change the scene, edit the script, run it in Blender and cook again.

The script builds everything but the three downloaded models from code, and unwraps the UVs in metres.
A material named `cy_graph_*` is only a placeholder.
The model's sidecar, `courtyard.glb.cook.json`, gives it a graph, and the cooker divides its UVs by the graph's `Width`, so the bricks, stones and planks keep the size their graph gives them however big the surface is (see [A material graph on a model](../../docs/rendering.md#a-material-graph-on-a-model)).

The sidecar sets `keepOrigin`, so the model keeps Blender's origin and a point in the script is the same point in the game, with Blender's z as y and its y as -z.
That's how `CourtyardYard.cs` places its lights at the lantern's bulb and in the room.

## Baked lighting

The yard is a baked space named `courtyard`, a box 31 m by 10.5 m by 31 m round the whole model, with probes 1.6 m apart.
The model never moves, so it's spawned with `Static` and its light is baked into `content/lighting/courtyard.lightbake`, at the default 20 texels a metre.
The grass, ivy and leaves are part of the model, so they're lightmapped with the rest.
Only the decals stay live.

![The Courtyard window, barrel and wall, lit live (left) and with its bake (right): the window glass and the shade on the bricks differ slightly, and the two look nearly the same otherwise. The ivy differs because the plants sway](../../docs/media/courtyard-baked-before-after.webp)

The two look nearly the same.
What the bake gains is cost, because the bounce is no longer traced every frame.

The lights are all `Mixed`, so the bake adds the bounced light and soft shade, and the live lights keep their crisp shadows.
A `Baked` light would give up those sharp shadows, and a `Realtime` one would give up the bounce:

| Light | Mode | Why | Shadows |
| --- | --- | --- | --- |
| The sun | Mixed | It's the main light, so its shadows stay crisp near the camera | Real-time cascades near the camera, and the bake's mask past the last |
| Wall lantern | Mixed | It adds bounce and soft shade to the wall it hangs on | No shadow tiles, and the bake's mask |
| Lamp in the room | Mixed | It lights the room and, through the window glass, the yard | Real-time, and the bake's mask |

Every light finds a shadow mask channel.

### Invalid texels

The bake finds about a tenth of the texels invalid.
A texel is invalid when more than half of its short test rays hit the back of a face, which means it sits inside something.
Those texels are filled from their neighbours, so no seam shows.

Most come from the stone and the ground, not the plants: stones set into the wall and boards laid over the ground have buried faces that are never lit.
A higher density lowers the share, but makes the file much larger.

### Glass

The baker doesn't stop light at transparent materials.
A shadow or bounce ray passes through a transparent surface and loses a share of its light equal to that surface's opacity, and only solid opaque surfaces stop it.
`cy_glass` and `cy_lamp_glass` are transparent, so the sun and the room lamp reach through them, dimmed by the glass graph's grime and cracks.

### Rebaking

Bake again after changing the model, a light, the sky or the light modes:

```
dotnet run -c Release --project examples/Courtyard -- --bake
dotnet run -c Release --project examples/Courtyard -- --bake-check
```

`--bake-check` prints `fresh` and exits 0 when the bake matches the yard.

## The lineup

`--lineup` shows the graphs one by one instead: a row for each, on a sphere, a cube and a flat tile 1 m across.
Each shape takes its surface from `content.Surface` with no `uvPerMetre`, so it tiles at the graph's own `Width`.
The sky is Poly Haven's [Meadow 2](https://polyhaven.com/a/meadow_2) by Sergej Majboroda, turned so its sun comes from the right and the bumps in the normal maps catch the light (see [a photographed sky](../../docs/rendering.md#a-photographed-sky)).

![The lineup: bricks, flagstones and dirt on the left, wood, leather and rusty metal on the right, each on a sphere, a cube and a 1 m tile](../../docs/media/material-lineup.webp)

```
dotnet run -c Release --project examples/Courtyard -- --lineup
```

## The leaves

`--leaves` shows the graphs that are cut out by their opacity, on the cards the courtyard wears them on.
Along the back wall each hangs whole and flat.
In front, ivy climbs the wall, a tuft of each grass stands on the ground, dead leaves lie in front of them and a cobweb fills the corner of a frame, all in a light breeze.
The cards are `content/models/cards.glb`, written by `art/cards.py`.

![The leaves: ivy on the wall at the left, tufts of meadow, broad and dry grass, dead oak leaves on the ground and a cobweb in the corner of a frame, with each graph flat along the back wall](../../docs/media/courtyard-leaves.webp)

```
dotnet run -c Release --project examples/Courtyard -- --leaves
dotnet run -c Release --project examples/Courtyard -- --leaves --screenshot shots/leaves.png --seed 1 --ticks 60 --size 1600x900
```

In the courtyard, `art/courtyard.py` lays the ivy as leaf cards along its stems, thick on the old stems and thinning towards the tips, with a few dead leaves among them.
The grass grows in tufts of blade cards, its kind picked by where it grows: long grass at the foot of the walls, broad grass on the puddle's wet bank and dry grass at the deck's edge.
The trodden mud and the middle of the path stay bare.
Fallen leaves, twigs, broken brick and wet pebbles lie on the ground, kept clear of the props by `KEEP_OUT` in the script, and three cobwebs hang in the yard.

The cards' normals are bent out of the surface they grow on, the wall for the ivy and the ground for the grass, which is how foliage cards are usually lit.
Their sidecar rules say `"crown": false`, so the cook keeps those normals instead of pointing them out of one crown.

![The ivy, the dry-stone wall and the barrel before and after: on the left star-shaped ivy in a dark green sheet and bright grass tufts on dark ground; on the right ivy of leaf cards along its stems and spilling over the dry-stone wall, olive grass along the wall's foot and a warmer, sunlit barrel](../../docs/media/courtyard-realism-plants.webp)

![The courtyard before and after, from the default camera: on the left plain ivy quads in a bright green sheet and a few grass quads; on the right a mat of ivy leaf cards over its stems, olive grass in patches on the puddle's bank and at the deck's edge with the trodden mud bare, and dirt, moss and wet patches round the barrel, the wheel and the crates](../../docs/media/courtyard-cards.webp)

## Files

| File | What's in it |
| --- | --- |
| `Program.cs` | Starts the courtyard, or the lineup with `--lineup` and the leaves with `--leaves` |
| `CourtyardGame.cs` | Spawns the yard, lays the decals, and handles the keys and scripts |
| `CourtyardYard.cs` | The camera, the model, the sun and its shadows, the sky and its fog, the lantern and the room's light, the finish, the baked space, the reflection probe, the puddle level and the wind |
| `WallStains.cs` | Where the grime decals lie on the wall |
| `GravelSpills.cs` | Where the gravel decals lie along the path and round the barrel |
| `DecalCatalog.cs` | `DecalList` and `PlacedDecal`, the shape of a hand-placed decal list, and how a decal's position, size, facing and turn make its box |
| `content/decals/courtyard.json` | The hand-placed decals, each with a unique name and the cooked material it's laid with. `DecalCatalogTests` checks both |
| `content/.schemas/decals.schema.json` | The JSON schema for decal lists, which Super writes when the game runs from source, so an editor can check a list as you type (see [Your editor can help](../../docs/content.md#your-editor-can-help)) |
| `LineupGame.cs` | The lineup |
| `LeavesGame.cs` | The leaves |
| `content/skies/meadow_2.hdr` | The lineup's sky, [Meadow 2](https://polyhaven.com/a/meadow_2) by Sergej Majboroda from Poly Haven, 2k, under [CC0](https://creativecommons.org/publicdomain/zero/1.0/) |
| `art/courtyard.py` | The Blender script that builds and exports the courtyard, lays the plants and the clutter, and unwraps the `mask` UV set the cook bakes wear and dirt into |
| `art/cards.py` | Writes `content/models/cards.glb`, the leaves' cards, in plain Python with no Blender |
| `art/assets/` | The lantern, crate and wheel from Sketchfab, with their textures |
| `content/models/courtyard.glb`, `content/models/cards.glb` | The courtyard and the leaves' cards, as the scripts write them |
| `content/models/courtyard.glb.cook.json` | Which graph each material wears and at what size, with its tints, wear and dirt masks, puddles, wind, foliage and cut-outs, and `keepOrigin` |
| `content/models/cards.glb.cook.json` | The cards' rules: the courtyard's own rules for its `graph_*` names, and `swatch_*` rules that show each graph whole |

The material graphs are in `content/materials`:

| Graph | What it is |
| --- | --- |
| `bricks` | Big old bricks in grey lime mortar, in eight tones that no two touching bricks share, with salts, soot, chips and parallax mortar |
| `brick-face` | The face of one rubbed brick with no mortar, for the arch, the quoins, the string course and the broken bricks |
| `drystone` | Split walling stone with bedding, cracks, lichen and moss, tinted five ways by the sidecar |
| `stone` | Weathered grey stone for the plinth and the sill |
| `flagstones` | Worn flagstones, one stone to each cell of an 8 by 8 grid, which the script maps each modelled slab onto |
| `grit` | Fine grain laid over the bricks, stone and flagstones as their `detailGraph` |
| `mud`, `dirt` | Wet churned mud with pebbles, straw and leaves, and packed dirt |
| `gravel` | Gravel kicked off the path, for decals |
| `wood`, `barrel-staves`, `deck-boards` | Old boards in six tones with knots, checks, silvering, end grain and rust where iron crosses them, and the barrel's and the deck's variants |
| `hoop-iron` | Rusty forged iron for the barrel's hoops and the nail heads |
| `rusty-metal`, `leather` | Steel plate and leather, shown in the lineup |
| `burlap` | Coarse jute sacking with a patch, stains and flour, for the sacks |
| `whitewash` | Old limewash that has flaked away in patches, cut out where it's gone |
| `glass` | Old window glass, one pane to each pane of the window, with ripples, dust, rain streaks and one cracked pane |
| `grime`, `grime-streak`, `rust-streak` | Stains for decals: the damp, the drip from the sill and the rust |
| `stain`, `stain-square`, `stain-moss`, `stain-water`, `stain-boot` | Small stains for decals that fade out well inside the image: dirt rings, moss, wet ground and a boot print |
| `ivy-leaf`, `ivy-leaf-large` | An ivy leaf on its stalk, cut out by its opacity |
| `grass-blade`, `grass-blade-broad`, `grass-blade-dry` | A row of grass blades, one to a column, in three kinds |
| `dead-leaf`, `dead-leaf-dark`, `dead-leaf-red` | A fallen oak leaf, tinted darker and redder by the sidecar |
| `cobweb` | An old cobweb for a triangular card, which only reads up close |

The graphs and the model pass the cook's checks with no warnings: the colours stay between sRGB 30 and 240, metalness is 0 or 1, and roughness varies.
`tests/Courtyard.Tests` cooks the content folder and fails on any warning, so they stay good examples.
