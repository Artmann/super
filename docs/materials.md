# Material graphs

A material graph makes a material, such as bricks or rusty metal, from a recipe written in C#, the way Substance Designer does.
Noises and tile patterns are shaped by filters into a height map, and the colour, normal, roughness and metalness come from that height and its masks.
The cooker runs the recipe and writes the same kind of textures you'd otherwise download, so the renderer can't tell a graph from a texture set.

Graphs run when content is cooked, never while the game runs.

![The Courtyard lineup: bricks, flagstones and dirt on the left, wood, leather and rusty metal on the right, each on a sphere, a cube and a 1 m tile, lit by a low sun from the right](media/material-lineup.webp)

The picture shows six starter graphs from the [Courtyard](../examples/Courtyard) example's lineup (`--lineup`).
Each is drawn on a sphere, a cube and a flat tile 1 m across, at the graph's own width, so a brick is the size of a brick.
The Courtyard's graphs are in `examples/Courtyard/content/materials` and make a good place to start a new one.

![The Reef before and after its graphs: smooth sand on the left, rippled sand on the right](media/reef-materials.webp)

The [Reef](../examples/Reef) example puts graphs on meshes made in code: rippled sand on its seabed, pitted limestone on its boulders, and polyps, brain coral ridges and seagrass on the coral it grows in `Corals.cs`.
Its graphs are in `examples/Reef/content/materials`.

![Two reef boulders among the coral, pale pitted limestone with soft patches of crust and turf](media/reef-rock.webp)

![One coral cluster before and after: on the left only the modelled coral, dark and brown in murkier water; on the right a brain coral, staghorn and tufts of seagrass on lighter sand](media/reef-coral-close.webp)

![The reef from the default camera before and after: a few dark coral shapes on the left, many more colonies in reds, pinks and lilacs on the right](media/reef-coral-wide.webp)

## Writing a graph

A graph is one C# file in a content folder, named `*.material.cs`.
It holds one public class that derives from `MaterialGraph`, and `Build` returns the material:

```csharp
// content/materials/bricks.material.cs
using Super.Materials;

public sealed class Bricks : MaterialGraph
{
    public override Material Build()
    {
        var bricks = Tiles.Bricks(columns: 4, rows: 8, gap: 0.04f, bevel: 0.15f);
        var ids = bricks.FloodFill();
        var height = bricks
            .Multiply(ids.RandomGray().Remap(0.85f, 1f))
            .SlopeBlur(Noise.Cells(scale: 12), amount: 0.02f)
            .Add(Noise.Perlin(scale: 32, octaves: 4).Remap(0f, 0.15f));

        var color = height
            .GradientMap(Ramp.Of("#5a2a1e", "#8c4632", "#a8604a"))
            .Multiply(ids.RandomGray().Remap(0.8f, 1f));

        return new Material
        {
            Width = 2f,
            Depth = 0.03f,
            Height = height,
            Color = color,
            Roughness = height.Remap(0.95f, 0.8f),
        };
    }
}
```

Nodes are lazy.
Calling `Noise.Perlin` records a node and returns a handle, and nothing is worked out until the cooker runs the graph at its size.
That keeps every size relative, so the same graph cooks at 512 or 2048.
A node used twice, such as `ids` above, is worked out once.

There are three image types.
A `Gray` has one channel, an `Rgb` has three, and `Normals` holds a direction per pixel.
Values aren't clamped until the textures are written, so a value can go above 1 or below 0 on the way.

### What a graph can use

The cooker compiles each graph file on its own, against `Super.Materials` and the core of .NET: `System`, LINQ, the collections and the `System.Numerics` vectors.
A graph can't use helpers from another graph file or from the game.
The cook adds only `System`, `System.Collections.Generic` and `System.Linq` as implicit usings, so write `using Super.Materials;` and any other `using` line yourself.

A graph must give the same pixels every time it cooks, so the cook refuses anything that reads files, the network, threads, the clock or the process.
Each of these is an error on its line:

- anything in `System.IO`, `System.Net`, `System.Threading`, `System.Diagnostics` (except `System.Diagnostics.CodeAnalysis`), `System.Reflection` or `System.Runtime.InteropServices`, including a `using` line for one
- `System.Random`, `System.Environment`, `TimeProvider`, `HashCode` and `Activator`
- `DateTime.Now`, `UtcNow`, `Today`, `Guid.NewGuid` and `Guid.CreateVersion7`
- `GetHashCode` on a string or an `object`, since a string's hash changes every run
- `Type.GetType` and `Delegate.CreateDelegate`

```text
bricks.material.cs(12): error SUPER001: bricks.material.cs: a graph can't use System.IO.File.Exists, since it must give the same pixels every time.
```

The check catches mistakes; it isn't a sandbox.
LINQ, `Math`, `MathF` and the collections are fine.
A graph's randomness comes from its seed, and the cooker already spreads the work over every core.

## Autocomplete

The game's own build compiles the graph files too, so your editor offers completion and shows errors as you type.
A type error in a graph is a build error on its line, before the cook runs.
The `Super.Materials` library isn't copied to the game's output.

Because the game compiles every graph together, each graph class needs a name that's unique within the game.
Two graphs that both declare `Bricks` stop the build with CS0101.

A content folder outside the game's folder, such as `..\..\art\content`, isn't compiled by the game, so its graphs get no autocomplete.
Add them to the project to get it:

```xml
<ItemGroup>
  <Compile Include="..\..\art\content\**\*.material.cs" />
</ItemGroup>
```

The cook works the same either way.

## What gets cooked

A graph cooks into four textures and a small data part, named as parts of its source:

| Name | Holds |
| --- | --- |
| `materials/bricks.material.cs#color` | The colour, with occlusion multiplied in. sRGB |
| `materials/bricks.material.cs#normal` | The normal map, OpenGL style with green pointing up. Only red and green are kept; rebuild the third axis with `normalFrom` |
| `materials/bricks.material.cs#surface` | Metalness in red, roughness in green and opacity in alpha. Linear |
| `materials/bricks.material.cs#height` | The height in red. Linear. For surface shaders such as puddles |
| `materials/bricks.material.cs#material` | Data: `{"width":2}`, the graph's `Width` in metres |

The textures are block-compressed with every mip, which takes about a quarter of the memory and looks nearly the same.
A rule's `"compressTextures": false` keeps them as plain pixels instead; see [Rules and sidecars](content.md#rules-and-sidecars).

![Courtyard materials before and after compression](media/compressed-materials.webp)

The easy way to use a graph is `content.Surface`.
It returns a surface with the colour, normal and surface textures set, `Color`, `Roughness` and `Metallic` at 1, and `TileWidth` set to the graph's `Width`:

```csharp
Surface bricks = content.Surface("materials/bricks.material.cs");
ModelRef wall = content.Mesh(Shapes.Plane(new Vector2(6f, 4f), surface: bricks));
```

A shape repeats a surface once every `TileWidth` metres, so a 2 m wide graph on a 6 m by 4 m plane repeats 3 times by 2.
Give the shape `uvPerMetre` to tile it at some other size.
Naming something that isn't a cooked material, such as a `.png`, stops with a `ContentException`.

You can also set the textures on a `Surface` yourself.
The renderer multiplies the surface texture by the surface's `Metallic` and `Roughness`, so set both to 1:

```csharp
Surface bricks = new()
{
    Color = Vector3.One,
    Metallic = 1f,
    Roughness = 1f,
    ColorTexture = content.Texture("materials/bricks.material.cs#color"),
    NormalTexture = content.Texture("materials/bricks.material.cs#normal"),
    SurfaceTexture = content.Texture("materials/bricks.material.cs#surface"),
};
```

Each value is clamped to 0..1 when written.
A value that isn't a number is written as 0, and the cook warns.

## On a model

A model's cook sidecar can put a graph on one of the model's materials, so a model made in Blender gets the same bricks as a generated wall.
A material rule's `graph` names the graph or a variant, relative to the model's folder:

```json
// models/courtyard.glb.cook.json
{ "materials": [{ "match": "graph_bricks", "graph": "../materials/bricks.material.cs" }] }
```

The graph runs while the model cooks, at the rule's `graphSize` (1024 by default).
The model's UVs are read in metres and divided by the graph's `Width`, so unwrap it at real-world scale, or add `"metreUvs": true` to the rule and the cook rescales each UV island to metres for you.
Those are in-game metres, measured after the model's unit scale and `targetLength`, so a model made in centimetres needs nothing extra.
A `detailGraph` lays a second, small graph over the first as fine grain, as the Courtyard's `grit.material.cs` does over its bricks and stone.
With the rule's `alphaCutoff`, the graph's `Opacity` cuts the material out, so a graph can make leaves or a torn edge that hold up in the distance; run the Courtyard with `--leaves` to see some.
The graph's errors stop the model's cook, and editing the graph cooks the model again.
See [A material graph on a model](rendering.md#a-material-graph-on-a-model) for the details.

A graph with its own joints, such as a grid of stones, won't line up with stones that are modelled one by one.
Map each modelled stone onto one cell of the graph instead, and the texture's edges and cracks follow the real stone.
The Courtyard's path does this in `examples/Courtyard/art/courtyard.py`, dealing each slab one cell of the grid in `flagstones.material.cs`.

## The material

`Material` is what `Build` returns.
Every part is optional:

| Property | Default | What it is |
| --- | --- | --- |
| `Width` | 1 | How many metres across the texture is. More than 0 |
| `Depth` | 0.02 | How many metres high a height of 1 is. 0 or more |
| `Height` | 0.5 everywhere | The height map |
| `Color` | 0.5 grey | The base colour |
| `Roughness` | 0.6 | |
| `Metallic` | 0 | |
| `Opacity` | 1 | How see-through it is. On a model it scales the tint of a transparent material, or with `alphaCutoff` cuts out pixels below the cutoff |
| `Normal` | none | Laid over the normal the height makes |
| `Occlusion` | 0.5 | How much of the occlusion the height makes is multiplied into the colour, 0 to 1 |

The normal map is always made from the height.
`Width` and `Depth` set its strength in real units, so a floor and a wall from different graphs have bumps of the same depth.
Occlusion needs a few pixels to work with, so below about size 20 there's none.

## Size

The size is a cook setting, 1024 pixels square by default.
Set it with a rule in `cook.json`, or in the graph's own `<graph>.cook.json` sidecar:

```json
{ "rules": [{ "match": "materials/*.material.cs", "material": { "size": 2048 } }] }
```

A size must be a power of two from 16 to 4096.
Sizes and distances in nodes are fractions of the image, so a graph looks the same at every size, only sharper.
The one exception is `RandomGray`, described below.

### Cook time

A graph's cook time grows with its pixel count, so 2048 takes about three times as long as 1024.
A graph usually takes under a second at 1024, plus a second or two for the cook tool to start the compiler.
A graph that hasn't changed isn't cooked again, since its result is [cached](command-line.md#the-cache).

## Variants

A variant makes a second material from the same graph, with other values.
It's a small `*.material.json` file:

```json
// content/materials/mossy_bricks.material.json
{ "graph": "bricks.material.cs", "seed": 7, "moss": 0.8 }
```

`graph` is the path of the graph file, relative to the variant's folder.
It must be a `.material.cs` file, not another variant.
The other names set the graph's parameters, in any case.
A parameter is a public `init` property of the graph class, of type `float`, `int`, `bool` or `string`:

```csharp
public sealed class Bricks : MaterialGraph
{
    public float Moss { get; init; } = 0.2f;

    public override Material Build() { /* uses Moss */ }
}
```

Every graph also has `Seed`, so `"seed"` works in any variant.
A graph cooked by itself has seed 0.
A parameter you leave out keeps the value the graph gives it.

A variant cooks to its own parts, such as `mossy_bricks.material.json#color`, and cooks again when the variant or the graph changes.

## Images

`Image("rock.png")` reads a picture into the graph as an `Rgb`, to start from a photo or a hand-painted mask:

```csharp
var rock = Image("rock.png");
var height = rock.ToGray().Multiply(0.5f);
```

The path is relative to the file being cooked: the graph, or the variant.
The picture is stretched to the graph's size, wrapping at the edges.
A picture much larger than the graph's size can sparkle or show jagged lines, so shrink it to about the cook size first.
Alpha is ignored, and the colours are used as stored, with no sRGB conversion, just like `Rgb.Of("#8c4632")`.
Changing the picture cooks the graph again, and a missing file stops the cook with the line of the call.

## Palette colours

`Palette("grass")` gives a colour of the content's [palette](content.md#palette) as an `Rgb`.
Like `Rgb.Of("#9DBF4E")` it's the hex value as written, so a graph and a model's sidecar that name the same colour agree:

```csharp
var color = Palette("stone").Blend(Palette("moss"), mask: Noise.Perlin(scale: 4));
```

A name the palette lacks stops the cook with the line of the call and the names it has.
Editing the palette cooks the graph again, and the models that use it.

## Mistakes

A graph that doesn't compile fails the cook with the compiler's message and line.

A file needs exactly one public, non-abstract class that derives from `MaterialGraph`.
Otherwise the cook says what it found:

```
materials/bricks.material.cs must hold one class that derives from MaterialGraph. It has 2: Bricks, Stones.
```

A graph that throws fails the cook with the exception's message and, when it can, the line.
A node given a value out of its range throws when it's made, so the error points at that node:

```
C:\game\content\materials\bricks.material.cs(9): error SUPER001: scale must be at least 1, not 0. (Parameter 'scale')
```

A variant that can't be used says why, with the variant's name first:

```
mossy.material.json: Bricks has no parameter called mos. It has mortar, moss, seed.
mossy.material.json: moss is a number, not "lots".
```

When the graph fails for a variant, the error is filed under the variant and names the graph's line at the start of the message.

## Checks

After a graph is cooked, the cooker warns about values no real surface has.
A warning never fails the cook.

- The base colour is too dark: more than 10% of pixels are darker than charcoal.
- The base colour is too bright: more than 10% of pixels are brighter than fresh snow.
- Over half the metalness is between 0.1 and 0.9. Surfaces are metal or not, and in-between values look like plastic.
- The roughness barely varies. Real surfaces have smudges and wear, so vary it by a few percent at least. A graph that leaves out `Roughness` gets this warning, and so does a detail graph, since it's also cooked on its own.

## Nodes

Every node wraps at the edges, so everything tiles.
Sizes and distances are fractions of the image.
Counts across the image, such as `scale`, `columns` and `rows`, are whole numbers so the pattern meets itself at the edges.

A node's randomness comes from the graph's `Seed` and the node's place in the graph, so the same graph always cooks the same pixels.
Nodes that take a `seed:` mix it in, which gives that node a different pattern without changing any other.

### Generators

`Noise.Perlin(scale, octaves = 1, persistence = 0.5f, seed = null)` is smooth noise from 0 to 1.
`scale` is how many cells the first octave has across the image, 1 or more.
`octaves` is 1 to 12, each with twice the cells of the one before, and each counts `persistence` times as much.

`Noise.Cells(scale, output = CellOutput.F1, jitter = 1f, seed = null)` is cellular noise with one point in each of `scale` × `scale` cells.
`jitter` is how far a point strays from the middle of its cell, 0 to 1.
`output` picks what it shows:

| `CellOutput` | Shows |
| --- | --- |
| `F1` | The distance to the nearest point, in cell widths |
| `F2` | The distance to the second nearest point |
| `Edge` | `F2` minus `F1`, which is 0 on the borders between cells |
| `Id` | A random value per cell |

`Noise.White(seed = null)` is one random value from 0 to 1 per pixel.

`Noise.Directional(scale, angle = 0f, stretch = 8f, octaves = 3, seed = null)` is Perlin noise stretched `stretch` times longer along `angle` than across it, for wood grain, streaks and brushed metal.
`angle` is in degrees, counter-clockwise from +x, and snaps to a direction that tiles (see [Angles](#angles)).
There are about `scale` cells across the direction, and at least one along it, so at steep angles a low `scale` limits the stretch; raise `scale` for more.

`Gradient.Linear(angle = 0f)` rises from 0 to 1 over half the image along `angle` and falls back over the other half, so it tiles.
At 0° it's 0 at the left and right edges and 1 in the middle.
`angle` snaps like `Directional`.

`Gradient.Radial()` is 1 at the middle and falls straight to 0 at the corners.

`Shape.Of(kind, size = 1f)` draws one shape in the middle of the image, `size` of the image wide, more than 0 and at most 1:

| `ShapeKind` | Value |
| --- | --- |
| `Disc` | 1 inside a circle, else 0 |
| `Square` | 1 inside a square, else 0 |
| `Gradient` | Inside the square, rises from 0 at its left edge to 1 at its right. 0 outside |
| `Bell` | A soft round bump, 1 at the middle and 0 at the edge |
| `Pyramid` | 1 at the middle, falling straight to 0 at the square's edges |

`Tiles.Bricks(columns, rows, gap = 0.04f, bevel = 0.1f, offset = 0.5f, heightVariation = 0f, seed = null)` draws rows of bricks.
`gap` and `bevel` are fractions of a brick's height.
The output is 0 in the gaps and rises over the bevel to 1, then each brick is lowered by up to `heightVariation` at random.
Each row shifts by `offset` of a brick.
So that the bricks tile, `offset` × `rows` must be a whole number, so with the default offset of 0.5 use an even number of rows.

`Tiles.Grid(columns, rows, gap = 0.04f, bevel = 0.1f, heightVariation = 0f, seed = null)` is `Bricks` with no offset.

`Gray.Of(value)` and `Rgb.Of(r, g, b)` are flat images.
`Rgb.Of("#8c4632")` reads a `#rrggbb` colour straight to 0..1, as sRGB, the way Substance Designer does.

### Filters

These are called on a `Gray`, as `image.Blur(0.01f)`.
`Blur`, `Warp`, `DirectionalWarp` and `SlopeBlur` work on `Rgb` too.

`Levels(inLow = 0, inHigh = 1, outLow = 0, outHigh = 1, gamma = 1)` clamps the input to `inLow`..`inHigh` and stretches it onto `outLow`..`outHigh`.
A `gamma` over 1 brightens the middle.

`Remap(low, high)` maps 0 to `low` and 1 to `high`.
Values outside 0..1 carry on past them, so `Remap(1, 0)` is the same as `Invert`.

`Invert()` is 1 minus the value.

`HistogramScan(position, contrast = 0.5f)` turns a gradient into a mask.
A `position` of 0.3 on an even gradient leaves 30% of it white.
A low `contrast` softens the edge.

`Blur(radius)` is a Gaussian blur whose spread is `radius` of the image, 0 to 1.
A large radius is slow at big sizes: several seconds at 2048.

`Warp(by, amount)` moves each pixel along the slope of the grey image `by`, by up to `amount` of the image, −1 to 1.
Noise is steep, so with a noise as `by` start with an `amount` near 0.005 and few octaves.
Larger amounts scramble the image rather than bend it.

`DirectionalWarp(by, amount, angle)` moves each pixel along `angle` by `amount` of the image times the value of `by` at that pixel.
`angle` is in degrees, counter-clockwise from the right, and doesn't snap.

`SlopeBlur(slope, amount, samples = 16, mode = SlopeBlurMode.Average)` blurs along the slope of `slope`, reaching `amount` of the image.
Where the slope is flat the pixel is kept.
`Min` and `Max` modes keep the darkest or brightest read instead of the average.

`Curve((in, out), (in, out), ...)` maps each value through straight lines between at least two points, whose `in` values must go up.
Below the first point the result is the first `out`, and above the last it's the last `out`.

`Distance(reach)` grows a mask out from the bright parts.
A pixel above 0.5 is 1, and any other pixel fades from 1 to 0 over `reach` of the image, which is more than 0 and at most 0.5.

`EdgeDetect(width = 0.01f)` is 1 within `width` of where the image crosses 0.5, and 0 elsewhere, so both sides of a seam are marked.

### Transforms

`Transform(offset = default, rotate = 0f, scale = 1f, tile = 1)` on a `Gray` or an `Rgb` moves, turns and repeats the image.
It's repeated `tile` times across and down, scaled by `scale`, turned `rotate` degrees counter-clockwise, then moved by `offset`, a `Vector2` in fractions of the image.
So that it tiles, `tile / scale` must be a whole number: a `scale` of 0.5 is the same as `tile: 2`, and a `scale` of 2 needs a `tile` of 2, 4 and so on.
`rotate` snaps (see [Angles](#angles)), and a turn that isn't a quarter turn shows more copies, such as 2 at 45°.
So use `rotate` mainly for quarter turns, and lay patterns along an angle with the generators' own `angle` instead.
`offset` is a `System.Numerics.Vector2`, so a graph that passes one needs `using System.Numerics;`.

`Splatter(count, sizeMin = 0.05f, sizeMax = 0.1f, rotate = true, mode = BlendMode.Max, seed = null)` on a `Gray` stamps the image, shrunk to a random size, at `count` random places over black.
Sizes are more than 0 and at most 0.5.
With `rotate`, each stamp turns by a random angle.
Each stamp combines with what's under it by `mode`: with `Max` the brightest wins, with `Add` they pile up and with `Copy` the last one is on top.
Splatter `Shape.Of(ShapeKind.Disc)` for pebbles, or a brick for scattered stones.
The time it takes grows with `count` times the area of a stamp.

### Angles

A pattern laid along an angle only tiles when its direction meets the image's edges at whole numbers of steps.
So `Noise.Directional`, `Gradient.Linear` and `Transform`'s `rotate` snap their angle to the nearest direction (run, rise) whose run and rise are whole numbers from −4 to 4.
In the first quarter turn the angles are:

| Run, rise | Angle |
| --- | --- |
| 1, 0 | 0° |
| 4, 1 | 14.04° |
| 3, 1 | 18.43° |
| 2, 1 | 26.57° |
| 3, 2 | 33.69° |
| 4, 3 | 36.87° |
| 1, 1 | 45° |
| 3, 4 | 53.13° |
| 2, 3 | 56.31° |
| 1, 2 | 63.43° |
| 1, 3 | 71.57° |
| 1, 4 | 75.96° |
| 0, 1 | 90° |

The other three quarters repeat these, so 30° snaps to 26.57°, and 40° to 36.87°.
Steep diagonals repeat more often across the image, so they make patterns smaller.

### Flood fill

`FloodFill(threshold = 0f)` finds islands: pixels above `threshold` that touch on a side are one island, and islands wrap at the edges.
Run it on bricks or tiles to tell them apart.
The result holds island numbers, and -1 in the gaps, so pass it through `RandomGray` or `ToGradient` to get values that make a picture.

`RandomGray(seed = null)` on the islands gives each island one random value from 0 to 1, and the gaps 0.
The same graph at a different size can give an island a different value.

`ToGradient(angle = 0f)` on the islands turns each island into its own 0 to 1 ramp along `angle`, in degrees counter-clockwise from the right.
Use it to shade every brick from one side.
An island that wraps all the way round the image, such as a full-width band, has a seam where its ends meet.

### Combining

`Blend(top, mode = BlendMode.Copy, mask = null, opacity = 1f)` mixes `top` over the image, by `mask` × `opacity`.
On an `Rgb`, `top` is an `Rgb` and the grey mask covers all three channels.

| `BlendMode` | Gives |
| --- | --- |
| `Copy` | The top |
| `Add` | `a + b` |
| `Subtract` | `a − b` |
| `Multiply` | `a × b` |
| `Min` | The smaller |
| `Max` | The larger |
| `Overlay` | Multiplies where the base is dark and screens where it's bright |
| `Screen` | `1 − (1 − a)(1 − b)` |

No mode clamps.
`Add`, `Subtract`, `Multiply`, `Min` and `Max` are short forms on a `Gray`, and each takes a `Gray` or a number, as `image.Add(other)`.
`Rgb.Multiply` takes a `Gray`, which multiplies every channel, or an `Rgb`.

`Gray.HeightBlend(bottom, top, offset = 0.5f, contrast = 0.9f)` lays one height map over another so the higher one wins, with a soft seam.
It returns the combined `Height` and a `Mask` that is 1 where the top won.
An `offset` above 0.5 lifts the top, and a higher `contrast` makes the seam sharper.

### Colour

`GradientMap(ramp)` colours a grey image from a ramp, using the value as the position.
`Ramp.Of("#5a2a1e", "#a8604a")` spreads its colours evenly.
`Ramp.Of((0f, "#5a2a1e"), (0.7f, "#8c4632"), (1f, "#a8604a"))` places each one at a position from 0 to 1.

`Hsl(hue, saturation, lightness)` on an `Rgb` shifts the colour.
`hue` is added in turns, so 0.5 is the opposite colour.
`saturation` and `lightness` are added and kept within 0..1.

`ToGray()` on an `Rgb` is its brightness as a `Gray`.
Use it to make a height or a mask from a picture.

### Surface

`HeightToNormal(width, depth)` turns a height into a normal map, with `width` the metres across the image and `depth` the height of a value of 1.
The cooker does this for you from the material's height.

`HeightToOcclusion(width, depth, radius = 0.05f)` darkens crevices: 1 is open and lower is more hidden.
The cooker multiplies the material's occlusion into the colour for you.

`Normals.Combine(detail)` lays `detail` over the normals, the same way the material's `Normal` is laid on.
The base is the surface and the detail is what sits on it.

`Normals.Curvature()` is a grey image: 0.5 on flat ground, above it on ridges and edges, and below it in crevices.
Use it for edge wear and dirt in crevices.

### Pixel

`Pixel.Gray(body, inputs...)` and `Pixel.Rgb(body, inputs...)` make an image from a function that runs for every pixel, for the odd effect no node gives.
The body is called with a `PixelArgs`, and returns a `float` for `Pixel.Gray` or a `Vector3` for `Pixel.Rgb`:

```csharp
var rings = Pixel.Gray(p => 0.5f + 0.5f * DMath.Sin(40f * (p.Uv - new Vector2(0.5f)).Length()));
var edge = Pixel.Gray(p => p.Gray(0) * (1f - p.Gray(1)), height, mask);
var tint = Pixel.Rgb(p => p.Rgb(0) * p.Gray(1), color, mask);
```

| Member | Gives |
| --- | --- |
| `Uv` | The pixel's centre as a `Vector2`, 0..1. Row 0 is the top |
| `Gray(i)` | Input `i` at this pixel, which must be a `Gray` |
| `Rgb(i)` | Input `i` at this pixel, which must be an `Rgb` |
| `SampleGray(i, uv)` | Input `i`, a `Gray`, read smoothly at `uv`, wrapping |
| `SampleRgb(i, uv)` | Input `i`, an `Rgb`, read the same way |

Inputs are numbered from 0 in the order given.
An input of the wrong kind isn't converted, so use `ToGray()` first.

The body runs for many rows at once, so it must not change anything outside itself, and it must give the same answer for the same pixel.
Use `DMath` for `Sin`, `Cos`, `Pow` and the like, not `Math` or `MathF`, which can differ between machines.
Graphs compile as Debug so error lines are exact, which means a heavy body at size 2048 is slow.
