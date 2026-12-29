# Content

Content is everything your game loads that isn't code: data in JSON, models, textures, sounds, fonts and colours.
You put the source files in your project's `content` folder, and the build cooks them into a form the game reads fast.
This page covers game data in JSON first, then images, colours and fonts, then how cooking works.

## Game data in JSON

Describe a kind of thing, such as an item, with a C# record, and keep each one in a JSON file.
Comments and trailing commas are allowed.

```json
// content/items/axe.json
{
  "id": "axe",
  "name": "Iron Axe",
  "chopPower": 3,
  "model": "models/axe.glb",
}
```

```csharp
public record Item(string Id, string Name, int ChopPower, ModelRef Model);

class Armory(Content content)
{
    public Catalog<Item> Items { get; } = content.LoadAll<Item>("items");

    public Item StartingTool => Items["axe"];
}
```

`LoadAll` reads every file in the folder into a `Catalog`, which you index by id.
Each file is one record, and every record needs a string `Id`.
Fields are written in camelCase.
A field with a default value in the record is optional, and the rest are required.

Files load when you call `LoadAll`, at startup or between levels, and after that they're plain C# objects.
Going through a catalog with `foreach` is in file path order and doesn't allocate.

### Field types

Besides numbers, strings, lists and nested records, a field can hold:

| Type | Written as |
| --- | --- |
| `ModelRef` | The model's [name](#names), such as `"models/axe.glb"`, or a built-in shape in lower case, such as `"cube"` |
| `Rig` | The name of an animated model. Records naming the same model share one rig |
| `Ref<T>` | The id of a record in another catalog; see [References between catalogs](#references-between-catalogs) |
| `SoundRef`, `AmbienceRef`, `TextureRef` | The name of a sound, an [ambience file](audio.md#ambience-files) or a texture, such as `"sounds/chop.ogg"` |
| `Vector3`, `Vector2` | Three numbers, such as `[1, 0, 2.5]`, or two |
| `Curve` | Keys or an easing; see [Tweens and curves](tweens.md#curves-in-content) |
| `Spline` | Points or Bézier knots; see [Splines](splines.md#splines-in-content) |
| `TileLevel`, `Tile` | A tile map level, or one modular piece; see [Tile maps](grids.md#levels) |

```json
// content/heroes/knight.json
{ "id": "knight", "rig": "characters/knight.glb", "walkClipSpeed": 1.55 }
```

```csharp
public record Hero(string Id, Rig Rig, float WalkClipSpeed);

var walk = heroes["knight"].Rig.Clip("Walk");
```

A curve lets a designer shape motion in a file and tune it while the game runs:

```json
// content/motions/drop.json
{ "id": "drop", "seconds": 0.5, "curve": { "easing": "bounceOut" } }
```

A spline lets routes, rails and tracks live in files:

```json
// content/routes/harbour.json
{ "id": "harbour", "start": [0, 0, 0], "path": { "points": [[0, 0, 0], [12, 0, 4], [20, 1, 0]], "closed": true } }
```

## References between catalogs

To point at a record in another catalog, use `Ref<T>`:

```json
// content/recipes/axe.json
{ "id": "axe", "makes": "axe", "needs": ["stick", "stone"] }
```

```csharp
public record Recipe(string Id, Ref<Item> Makes, Ref<Item>[] Needs);

var made = items[recipe.Makes];
```

A reference to an id that doesn't exist is reported when loading, like any other mistake.
Records can also nest other records and lists, as the recipes in the [Crafting example](../examples/Crafting/content/recipes) do.

## Mistakes are caught early

Bad data stops loading with a `ContentException` that lists every problem in every file, with its line:

```
items/axe.json:4: chopPower must be a number
recipes/axe.json:3: makes points at axes, but there is no Item called that
```

Unknown fields, missing fields, repeated ids and broken references are all reported.
A model field must name a model in the cooked content, and a rig field a model cooked with a skeleton:

```
items/axe.json:5: model models/ax.glb isn't in the cooked content. Check the name, including its case and extension.
heroes/knight.json:3: rig props/crate.glb was cooked without a skeleton, so it has no rig to animate.
```

A reference to a record that has mistakes of its own reports only those mistakes, so one typo gives one line.
JSON that doesn't parse fails the [cook](#cooking) instead, which names the file and line.

[Scene files](ecs.md#mistakes-in-scene-files) are checked the same way.

To check the data without playing, such as in CI, run the game with [`--check-content`](command-line.md#checking-content).

### Rules of your own

A game can have rules Super can't know, such as that a recipe never needs what it makes.
Write one as an `IContentRule<T>`, and `--check-content` tries it on every record of a catalog:

```csharp
class NeverNeedsItself : IContentRule<Recipe>
{
    public void Check(Recipe recipe, RecordProblems problems)
    {
        for (int i = 0; i < recipe.Needs.Length; i++)
        {
            if (recipe.Needs[i] == recipe.Makes)
            {
                problems.Add($"{nameof(Recipe.Needs)}[{i}]", "is the item the recipe makes");
            }
        }
    }
}
```

Add it to the catalog, in your game's constructor or `Load`:

```csharp
var recipes = content.LoadAll<Recipe>("recipes");
recipes.AddRule(new NeverNeedsItself());
```

A broken rule reads like any other mistake, with the field's name as the file has it and its line:

```
recipes/axe.json:3: needs[0] is the item the recipe makes
```

Name a field inside another by its path, such as `Cost[1].Count`, or `Prices[axe]` for the entry of a dictionary with the key `axe`.
When no one field is to blame, `problems.Add("nothing makes this item")` is about the whole record.
A rule that looks at other records takes their catalog in its constructor.
Rules run once the game has loaded, so every catalog is complete by then.

When the rule knows how to put a field right, it can say so with `fix`, in one line of plain text, such as a command of your game's own tool:

```csharp
problems.Add($"{nameof(Recipe.Needs)}[{i}]", "is the item the recipe makes", fix: "take it out of needs");
```

The fix is printed under its problem, indented by four spaces:

```
recipes/axe.json:3: needs[0] is the item the recipe makes
    fix: take it out of needs
```

Playing never runs the rules, so players don't wait for them and a record that breaks one doesn't stop the game.
For the limits of a single number, [`Range`](#say-more-about-a-field) is shorter, and loading checks it too.

## Your editor can help

Run the game from source, or [check its content](command-line.md#checking-content), and Super writes a JSON schema for each catalog into `content/.schemas`, and one for the game's [scene files and prefabs](ecs.md#scenes-in-files), `scenes.schema.json`.
That gives you autocomplete and red squiggles in VS Code, and tells a coding agent exactly which fields a record takes.
The schemas go in the first content root the build lists, which is `content` beside the project unless you list others.
Folders starting with `.` are never cooked, so the schemas don't end up in the game.

Point a file at its schema with a `$schema` field, which loading ignores:

```json
{ "$schema": "../.schemas/items.schema.json", "id": "axe" }
```

Or map a whole folder once, in your VS Code settings:

```json
"json.schemas": [
  { "fileMatch": ["**/content/items/**/*.json"], "url": "./content/.schemas/items.schema.json" },
  { "fileMatch": ["**/content/scenes/**/*.scene", "**/content/prefabs/**/*.prefab"], "url": "./content/.schemas/scenes.schema.json" }
],
"files.associations": { "*.scene": "jsonc", "*.prefab": "jsonc" }
```

The last line has VS Code read [scene files](ecs.md#scenes-in-files) and prefabs as the JSON they are.

### Say more about a field

Attributes on a record's fields go into its schema, so an editor can show them:

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

public record Item(
    string Id,
    [Range(0, 10), Unit("hp"), Description("Health taken by one swing.")] int ChopPower = 1,
    [Range(0, double.PositiveInfinity), Unit("kg")] float Weight = 1f);
```

| Attribute | What it does | In the schema |
| --- | --- | --- |
| `Range` | Limits a number. Loading checks it too. An infinite end is no limit | `minimum`, `maximum` |
| `Description` | Explains the field | `description` |
| `Label` | Names the field, when its name in the code isn't clear enough | `title` |
| `Unit` | Says what a number is measured in | `unit` in `x-super` |
| `Group` | Puts fields together under a heading | `group` in `x-super` |
| `ShowIf` | Says which values of another field it applies for | `showIf` in `x-super` |

`Range` and `Description` are .NET's own, and the rest are Super's.
A number out of its range is a mistake like any other:

```
items/axe.json:4: chopPower must be from 0 to 10
```

Some fields only mean something for some records:

```csharp
public enum ItemKind { Tool, Food }

public record Item(
    string Id,
    ItemKind Kind,
    [Group("Looks")] ModelRef Model,
    [ShowIf(nameof(Kind), ItemKind.Tool)] int ChopPower = 1);
```

In the schema, `chopPower` has `"showIf": { "field": "kind", "is": ["tool"] }`.
Loading reads and checks the field for every kind, so a value that doesn't apply is no mistake.
The field needs a default, and the other field has to be an enum, a text, a number or a bool in the same record.
A `ShowIf` that breaks one of these stops the load with an exception, as it's a mistake in the code.

`x-super` holds what JSON Schema has no word for, and VS Code skips it.
Its `kind` says what a field holds when the type alone doesn't: `modelRef`, `rig`, `soundRef`, `ambienceRef`, `textureRef`, `ref`, `vector`, `curve` or `spline`.
In scene files it can also be `scene` or `prefab`, the name of one to place, `entity`, a path in the scene, or `scale`, one number or three.
A list says the same about what it holds.
A `ref` also lists the folders it can point into, as in `"to": ["items"]`.

Not yet:

- `Range` on a list or a vector. It takes a single number.

## Change it while the game runs

Run the game from source, save a content file, and the game picks up the change at the start of the next tick.
You'll see `Content reloaded.` in the game's error output each time.

If the save has a mistake, nothing changes in the game and the error is printed.
A mistake in a [scene file](ecs.md#saving-a-file-while-the-game-runs) holds back only the scenes: the catalogs reload, and the log says `Content reloaded, but the scenes are as they were:`.
JSON that doesn't parse fails the cook, and a record that parses but is wrong prints `Content not reloaded:` with the problems.
Either way the old data stays, so a typo won't end your session: fix it and save again.
Until then the [line at the top left](hot-reload.md#is-my-change-in) says `Content not reloaded`.

A catalog stays the same object through a reload, so anything holding it sees the new data.
If you copied something out of a record, refresh it:

```csharp
items.OnChange(() => _axePower = items["axe"].ChopPower);
```

Under the hood, the build writes `content.dev.json` beside the cooked `content` folder, naming your content roots and the cook tool.
When the game window opens and finds that file, it runs [`super-cook --watch`](command-line.md#watch-mode) over those roots until the game closes, and the cook's output, errors included, goes to the game's error output.

Live reload is off in headless runs, `--screenshot`, `--record`, `--profile`, and wherever there's no `content.dev.json`, which includes every published game.

## Images

Images for the interface are named through `content.UiImages`:

```csharp
GameImage icon = content.UiImages.Image("icons/axe.png");
```

Its size comes from the cooked texture, so naming it doesn't decode it.
A name that isn't in the cooked content, or that isn't a texture, stops with a `ContentException`.

A game can also paint an image itself and show it like a cooked one:

```csharp
byte[] pixels = new byte[width * height * 4];   // rows from the top: red, green, blue, alpha
// ... paint ...
GameImage map = content.UiImages.Image(width, height, pixels);
```

The pixels are sRGB with straight alpha, and are kept as they are, so don't change the array afterwards.
Each call makes a new image.
When the picture changes, paint a new one and let the old one go with `content.UiImages.Unload(image)`.
Showing an image after it's unloaded fails.
For pixel art, pass `TextureFilter.Nearest` after the pixels.

`image.ReadPixels()` gives an image's pixels in the same layout, to paint new images from.
A cooked image is decoded afresh on every call, so keep what it returns rather than asking every frame.
Naming an image uploads it to the GPU, where it stays until it's unloaded.
For art that is only painted into other pictures, `content.UiImages.Read("icons/axe.png")` gives a `GeneratedTexture` with its size and pixels and uploads nothing.

Turn [`compressTextures`](#rules-and-sidecars) off for interface images.
A compressed image is decoded back to plain pixels when it loads, so compression saves disk space but not memory, and it softens sharp edges.

## A model's shape

A cooked model draws with the materials it was cooked with.
To draw its shape with a surface of the game's own, or to change or measure it, read it as a [mesh made by code](rendering.md#meshes-made-by-code):

```csharp
GeneratedMesh statue = content.Models.Read("props/statue.glb", new Surface { Color = gold, Metallic = 1f });
ModelRef golden = content.Mesh(statue);
```

It has all the model's triangles, with the one surface you give it.
The vertices are as they were cooked, so it stands where the model would.
Reading uploads nothing, and the model is read afresh on every call, so keep what it returns.
A name that isn't a cooked model stops with a `ContentException`.
So does a damaged model.
In a browser the model must have arrived first, or it stops with a `ContentException` too.
Name it with `content.Model` and wait for `content.Ready()`; see [Content that arrives as it's needed](web.md#content-that-arrives-as-its-needed).

Not yet:

- Models with a skeleton. They stop with a `ContentException` too.
- The model's own materials, or which triangles used which.

## Pictures and sounds from files

A game can read pictures and sounds that weren't cooked, such as ones a player adds:

```csharp
GeneratedTexture picture = GeneratedTexture.Read("mods/cat.png");   // PNG, JPEG, BMP or TGA
TextureRef cat = content.Texture(picture);
SoundRef meow = content.Sounds.Read("mods/meow.wav");               // .wav, .ogg or .mp3
```

A picture can be any width and height, and `new GeneratedTexture(width, height, pixels)` makes one from pixels in code.
`content.UiImages.Image(picture.Width, picture.Height, picture.Pixels)` shows one in the interface.
`GeneratedTexture.Decode(bytes, name)` and `content.Sounds.Decode(bytes, name)` take the file's bytes instead, such as ones a browser game fetched; the name is only for errors, and a sound's extension says its format.
A file that is missing, or isn't one of those formats, stops there with a `ContentException` naming it.
So does a picture wider or taller than `GeneratedTexture.MaxDecodedSide` (8192), checked from its header before it's decoded, and a sound faster than 384 kHz, since a small file can claim a size that wouldn't fit in memory.
`Read` takes any path, so a game that reads paths from a mod's own files should keep them inside the mod's folder.
Each call makes a new one, so keep what it returns.
Let a picture go with `content.Unload(texture)`.

Such a picture isn't compressed, and its mips are built when it loads, as for any `GeneratedTexture`.
Sounds play as cooked ones do: see [Formats](audio.md#formats).

Not yet:

- Letting a sound go. A sound read from a file stays until the game closes.
- Reading files from disk in a [browser](web.md), which has none; decode bytes the game fetched instead.
- Hardening the decoders against crafted files beyond those size limits. Read only files the player chose to add.

## Particle effects

`content.Effect("effects/step-dust.json")` reads a particle effect from a data file.
See [Effects in a file](views.md#effects-in-a-file) for what the file holds.

## Palette

A game names its colours once, in `palette.json` at the root of its content: an object of names and sRGB hex values.

```json
// content/palette.json
{ "grass": "#9DBF4E", "haze": "#B8C4E0", "bark": "#6B4A35" }
```

Code reads it from `content.Palette`.
`Srgb(name)` gives a `Color` as written, and `Linear(name)` gives a `Vector3` of light, for a shader or a light:

```csharp
NamedColors palette = content.Palette;
Color grass = palette.Srgb("grass");
Vector3 haze = palette.Linear("haze");
```

A name the palette lacks throws a `KeyNotFoundException` that lists the names it has, and `TryGet(name, out Color color)` asks without throwing.
Content without a `palette.json` stops with a `ContentException`.

The same names work in a model's [material rules](rendering.md#palette-colours-in-material-rules) and in a [material graph](materials.md#palette-colours), so one file sets the colours a game is cooked and drawn with.

## Fonts

Fonts for the interface are named through `content.Fonts`, with the file of their bold weight if they have one:

```csharp
GameFont heading = content.Fonts.Font("fonts/pirata-one.ttf");
GameFont body = content.Fonts.Font("fonts/figtree.ttf", bold: "fonts/figtree-bold.ttf");
```

Naming the same files again gives the same font.
Put it on text with [`.Font(font)`](interfaces.md#fonts).
A name that isn't in the cooked content, or that isn't a font, stops with a `ContentException`.
A font file that's damaged or has no letters stops the build instead.

## Cooking

A game never reads its source files.
The build cooks every file under the content folder into `bin/<config>/content`: a `content.manifest` naming each asset, and the cooked files it points at.
The game reads only that folder.
A texture that several models use is kept once.

Cooked results are cached in `~/.super/cache`, or in the folder the `SUPER_CACHE` environment variable names, so a rebuild only cooks what changed.
The cache is kept under 4 GB by deleting what was used least recently; set `SUPER_CACHE_SIZE`, such as `SUPER_CACHE_SIZE=8GB`, to change that.
Deleting the cache folder is always safe.
See [`super-cook`](command-line.md#cooking-content) for running the cooker by hand, adding content roots, and [the cache](command-line.md#the-cache).

A content root shared by several games can be cooked in part, so each game only gets what it uses.
`Only` on a `SuperContent` item takes globs split by semicolons:

```xml
<SuperContent Include="..\..\assets" Only="fox/**;props/rock_*/**" />
```

A model still finds the textures beside it when `Only` leaves them out, but naming a file directly that `Only` left out fails like any name that wasn't cooked.
A texture a model's `shaderTextures` names is loaded by name, so `Only` must pick it too.
See [cooking part of a root](command-line.md#cooking-part-of-a-root).

Every file is an asset, and its extension says what kind:

| Extension | Kind | Cooked form |
| --- | --- | --- |
| `.json`, `.scene`, `.prefab` | data | The file itself, once it parses, so line numbers in errors still match |
| `.png` `.jpg` `.jpeg` `.tga` | texture | Block-compressed with every mip, unless `compressTextures` is off |
| `.wav` `.ogg` `.mp3` | sound | The file itself, once it decodes; see [Audio](audio.md) |
| `.glb` `.gltf` `.fbx` `.obj` | model | A `.rmodel` file; see [Models](rendering.md#models) |
| `.hdr` | data | A [photographed sky](rendering.md#a-photographed-sky), compressed to BC6H unless `compressTextures` is off |
| `.cube` `.lut.png` | data | A [colour table](rendering.md#a-colour-table), loaded with `content.Lut` |
| `.ttf` `.otf` | data | The font file, once it reads. Load it with `content.Fonts` |
| `.lightbake` | baked lighting | The bake, compressed; see [Cooking a bake](#cooking-a-bake) |
| `.material.cs` | material | A [material graph](materials.md), run into textures |

The longest matching extension wins, so `bricks.material.cs` is a material graph, not code, and `dusk.lut.png` is a colour table, not a texture.

A file with no cooker fails the cook unless a rule turns cooking off for it.
Files and folders whose names start with a dot, and `.bin`, `.md` and `.txt` files, are never assets.

### Names

A name is the path from the content root with forward slashes and the extension, such as `models/fox.glb` or `sounds/pop.wav`.
Names are case-sensitive on every OS.
Naming something that wasn't cooked stops at once:

```
models/Fox.glb isn't in the cooked content. Check the name, including its case and extension.
```

If the name is right, check that the project's `Only` globs pick it.
Naming the wrong kind, such as a sound as a model, says what the name holds:

```
sounds/pop.wav is a sound, not a model.
```

### Rules and sidecars

A `cook.json` in any folder sets cook settings for everything below it.
Each rule matches a glob.
A later rule beats an earlier one, and a deeper `cook.json` beats a shallower one:

```json
{
  "rules": [
    { "match": "**/*-normal.*", "texture": { "normalMap": true } },
    { "match": "masks/**", "texture": { "linear": true } },
    { "match": "notes/**", "cook": false }
  ]
}
```

A file named `<source>.cook.json` beside a source is a sidecar: it holds settings for that one file and beats every rule.
Models keep their import settings there; see [Rendering](rendering.md#models).
A setting replaces what a shallower rule gave it, except a model's `materials`, which add up so a folder can share its material rules; see [Material rules for a folder](rendering.md#material-rules-for-a-folder).

An unknown setting is a cook error, so a typo can't be dropped silently.
A sidecar whose source file is missing is only a warning, so a clone without sources kept out of git, such as licensed models, still builds.

Textures take these settings:

| Setting | Default | What it does |
| --- | --- | --- |
| `linear` | `false` | Marks non-colour data, such as a mask, so it isn't read as sRGB |
| `normalMap` | `false` | Marks a normal map: always linear, and its mips stay unit length |
| `compressTextures` | `true` | Block-compresses every mip, so a texture takes a quarter of the memory or less and loads faster |
| `filter` | `"linear"` | `"nearest"` keeps the original pixels in one mip and samples them without smoothing, for pixel art on the desktop |

Because the cook records these, `content.Texture` takes only a name.
For textures made in code, set `GeneratedTexture.Filter` instead of the `filter` setting.

A compressed texture whose width or height isn't a multiple of 4 is scaled to the nearest one, because the [browser](web.md) can't draw any other size.
Compression is close to the source but not exact: a sharp coloured edge in a small icon can come out a little off.
Turn it off to keep every pixel and the exact size, such as for pixel art and interface images:

```json
{ "rules": [{ "match": "icons/**", "texture": { "compressTextures": false } }] }
```

The cook can't tell which textures are only shown as images, since that's decided by the code that loads them, so the Crafting example says so with exactly this rule for its icons.

A sky takes one setting, `compressTextures`, on by default; see [A photographed sky](rendering.md#a-photographed-sky).
In a rule it goes under `"sky"`, as a texture's go under `"texture"`.

A cooked normal map keeps only red and green, so a surface shader that reads one rebuilds the third axis with `normalFrom`; see [Surface shaders](rendering.md#surface-shaders).

A plain texture knows nothing about alpha cutoffs, so a surface shader that cuts out by alpha will see thin shapes such as leaves fade out in the distance.
Put cut-out textures in a model instead, whose `alphaCutoff` setting keeps them solid in the smaller mips.

### Parts

A model sidecar can list `parts`, each cooked from one node of the file and named with `#`, such as `archer-props/firs.glb#tall`.
A source with parts cooks only its parts.
Naming a part that isn't there lists the ones that are.

### Materials

A material graph is named with `content.Surface("materials/bricks.material.cs")`, which gives a `Surface` with the graph's textures and its width in metres as `TileWidth`.
Naming it again gives the same surface without reading it again, so it's fine to call while drawing.
See [Material graphs](materials.md).

### Shaders on models

A model sidecar's material rule can name a surface shader with `shader`, its parameters with `shaderParameters` and up to 4 cooked textures with `shaderTextures`.
Loading the model loads the shader and the textures too, so a missing one is reported when the model loads.
See [A surface shader on a model](rendering.md#a-surface-shader-on-a-model).

### Wear and dirt on models

A model sidecar's material rule with `"bakeMasks": true` bakes curvature, occlusion and height masks from the material's meshes.
They are 512 pixels across, or the rule's `maskSize`.
Its `wear` and `dirt` layers, each an sRGB `color`, an optional `roughness` and an `amount` from 0 to 1, are laid on by those masks.
See [Wear and dirt](rendering.md#wear-and-dirt).

### Puddles on models

A model sidecar's material rule with `"puddles": true` lets water stand on the material below the level the game sets with a `Puddles` entity.
See [Puddles](rendering.md#puddles).

### Foliage and wind on models

A rule's `"foliage": true` marks a tree's leaves, which let 0.6 of the sunlight through from behind.
`"foliage": { "translucency": 0.85 }` sets that share, from 0 to 1, and `"crown": false` keeps the model's own normals instead of pointing them out of one crown.
A rule's `"wind": true` sways the material in the breeze the game sets with a `Wind` entity, and `"wind": { "sway": 0.08 }` gives it a share of the lean.
See [Models](rendering.md#models) and [Wind](rendering.md#wind).

### Collision on models

A model sidecar's `"collision": { "shape": "mesh" }` cooks the model's triangles for physics as a data part named `collision`, such as `props/stairs.glb#collision`, and `"hull"` cooks the convex hull round them.
`content.Models.Collision("props/stairs.glb")` reads it, on the calling thread.
It's read once, so a changed shape shows after the game starts again.
See [Model shapes](physics.md#model-shapes).

### Mesh names

A model can be made of several named meshes, such as a body, a head and a spear.
A game can show or hide each one on every draw, for example to swap a helmet on and off.
A mesh's name is the name of the node that holds it in the source file, as an artist sees it in Blender's outliner.

`content.Models.Meshes` picks meshes by name and gives a [`MeshMask`](rendering.md#showing-some-meshes-of-a-model):

```csharp
MeshMask mask = content.Models.Meshes(model, "Body_03a", "Head_05b");
```

Names match exactly, case included.
A name the model doesn't have throws an `ArgumentException` that lists the meshes it has, and `content.Models.MeshNames(model)` lists them too.

A rigged model always keeps its mesh names.
A static model keeps them only when its sidecar sets `"keepMeshes": true`; without it, `Meshes` throws and says to add that setting.
These are not the same as [parts](#parts): a part is cut out when the file is cooked and becomes a model of its own.

## Baked lighting

Bakes of [baked lighting](rendering.md#baked-lighting) live in a `lighting/` folder in the game's first content root.
A space named with `new BakedLighting("crypt", …)` gets `lighting/crypt.lightbake`.
A chunk named with `new BakedPiece("house-garden", …)` gets one file for each version of its contents, named by a hash, such as `lighting/house-garden/00000000000000ab.lightbake`.
`BakeFiles.Space` and `BakeFiles.Chunk` give these names.

[`--bake`](command-line.md#baking-lighting) writes bakes to this folder, and a game played from source also writes a space's bake by itself when it's missing or stale; see [Baking without a build step](rendering.md#baking-without-a-build-step).
The game reads bakes from the cooked content, like any other asset, so a new bake shows up once it's cooked, including when the content [reloads while the game runs](#change-it-while-the-game-runs).
A bake that is missing, stale or damaged leaves its area lit live; see [Without a bake](rendering.md#without-a-bake).

A chunk baked on the player's machine while the game runs is kept in a cache in the game's local app data (`Bakes` under the game's folder there), not in the content.
The game reads from it only when the cooked content has no bake of that name.
The cache is capped at 512 MB, and the bakes read least recently are deleted first.
Deleting the folder is always safe: those chunks are lit live until they're baked again.
See [The bake cache](design/bakes.md#the-bake-cache).

### Cooking a bake

A `.lightbake` file is cooked like any other asset.
The cook block-compresses its lightmap pages, so a bake takes about a third of the disk space and video memory.
Cooking a bake twice changes nothing.
A cooked bake is as fresh or as stale as the one it came from.
See [The .lightbake file](design/bakes.md#the-lightbake-file) for the format.

### What makes a bake stale

A static draw's bake goes stale when anything it's made of is edited: a cooked model's file, the surface shaders its materials name and the textures they read, and for a mesh made in code its vertices, surface, textures and shader.
Editing a shader's source counts once it's compiled again.

### Code meshes drawn static

A mesh made in code that will be [drawn static](views.md#static-draws) needs `isStatic: true` when you hand it over:

```csharp
ModelRef rock = content.Mesh(mesh, isStatic: true);
```

That gives the mesh lightmap UVs once, with [`WithLightmapUvs`](rendering.md#meshes-made-by-code), before it's uploaded.
A mesh whose second UV set already fits a lightmap, such as a built-in shape's, is kept as it is.
Any other is unwrapped, which may split its vertices.
Without the flag, drawing the mesh static throws on the next render and tells you to pass `isStatic: true`.
Built-in shapes and cooked models need no flag.

## Shipping

`dotnet publish` puts the cooked `content` folder beside the program and leaves `content.dev.json` out.
It copies the manifest and the objects it names, and nothing else.
A cook keeps the objects of the content it replaced for a game still running from `bin`, and those don't ship.
That file is how a game knows it runs from source, so there's nothing to add to the project for shipping.

The published objects go into pack files, `content/packs/*.pack`, rather than a file each, so a game with a thousand assets ships a handful of files.
Each object is compressed on its own inside its pack, which makes most games about half the size on disk, and `content/packs.index` says where each one lies.
The game reads an object straight out of its pack, so nothing is unpacked when it's installed or started.
A build's own `content` folder in `bin` stays a file per object, so building again only writes what changed.

A pack holds up to 64 MB, and an object bigger than that gets a pack to itself.
Change the size, or publish a file per object as before, in the game's project:

```xml
<PropertyGroup>
  <SuperPackSize>128MB</SuperPackSize>
  <!-- or -->
  <SuperPackContent>false</SuperPackContent>
</PropertyGroup>
```

A pack is named by the hash of its bytes, so a pack whose objects didn't change keeps its name from one publish to the next.

A browser publish ships only part of the content in the page and fetches the rest as the game needs it; see [Content that arrives as it's needed](web.md#content-that-arrives-as-its-needed).

## Content sources

The `content` folder beside the program needn't hold every object.
A game can fetch the ones it doesn't from sources, such as a server or a CDN, tried in the order they're added:

```csharp
services.AddContentSource(new FolderSource("D:/cache", keeps: true));
services.AddContentSource(new HttpSource("https://cdn.example.com/my-game/content/"));
```

A source serves each object by its hash, at `objects/ab/abcd…`, as the cooked folder lays them out, and `super-cook publish --served` writes that layout; see [Publishing a cooked folder](command-line.md#publishing-a-cooked-folder).
A source can hold pack files instead, as a packed publish writes them: a `FolderSource` reads objects out of the packs in its folder, and an `HttpSource` asks for `packs.index` once and then fetches just an object's bytes out of its pack with a `Range` request.
On the desktop the server has to answer `Range` requests, which nearly every file host does.
A server with no `packs.index` is read as loose objects, whether it answers the ask with a 404, a 403 or a page of its own.
Each object's bytes are checked against their SHA-256 before anything reads them, and bytes that don't match are refused and the next source is tried.
An object arrives once, and what arrives is handed to the other sources, so a `FolderSource` with `keeps: true` or a `BrowserCacheSource` keeps it for next time.

On the desktop, reading an object that has to be fetched waits for it.
In a browser it can't, so the loader waits instead, and a model is drawn once its objects arrive.
`content.Fetch("name")` brings an asset's own file ahead of time, and `content.Ready()` waits for everything named so far.

## Bundles

A game can add more content while it runs, such as a level, a season or a pack it downloads later.
The content comes as a bundle: a cooked folder of its own, with its own `content.manifest`, mounted with `content.Mount`:

```csharp
await content.Mount("bundles/winter");
var snowmen = content.LoadAll<Snowman>("winter/snowmen");
var hut = content.Model("winter/hut.glb");
```

The address is a folder that holds the manifest, or the manifest itself.
A relative folder is beside the program, and in a browser a relative address is beside the page.
An `http://` or `https://` address mounts from a server, and `content.Mount(source)` takes any [content source](#content-sources).

Once the task is done, the bundle's names can be named as the game's own are.
Every catalog the game already holds gets the bundle's records in place, so a `Catalog<T>` read before the mount has them too.
The bundle's JSON and sounds arrive before the mount lands, and its models and textures arrive as the game loads them, as the game's own do in a browser.
The mount lands at the start of a tick, on the game's thread, so the code after `await` runs there too.

A mount fails with a `ContentException`, and adds nothing, when:

- the bundle was cooked for another target, such as `web` for a desktop game;
- it was cooked by another version of Super, whose formats the game can't read;
- one of its names already holds something else in the game's content;
- one of its records can't be read, or names something that isn't there.

A name the bundle shares with the game for the same object is fine, such as a texture both were cooked with.
A name for a different object refuses the whole bundle, as a game can't say which one it meant.
So give each bundle's content a folder of its own, named after the bundle, as `winter/` above is.

A game cooks its bundles as part of its own build, with `SuperBundle` items, and they land in `bundles/<name>` beside the program; see [In the build](command-line.md#in-the-build).
A bundle made somewhere else, such as by another project, needs only to be cooked with the same version of Super and for the same target.

The Fox example mounts its plants this way, from a bundle called `meadow`.

The hash in a manifest proves that each object is the one the manifest names, not that the manifest is from someone the game trusts.
So mount only content from a place you would ship the game from.
The readers of models, textures and the other cooked files aren't hardened against crafted bytes.

## In tests

A test can state its sources next to its checks.
`MemoryContent` cooks them in memory the first time anything is read, so a test sees what a game would:

```csharp
var files = new MemoryContent { ["items/axe.json"] = axeJson };
files.Add("icons/axe.png", pngBytes);
files.AddModel("models/axe.glb");   // models need files on disk to cook, so tests name them this way
using var run = HeadlessGame.Create<MyGame>(seed, services => services.AddContentFiles(files));

// Acts as if a file was saved, to test what your game does on a reload.
files["items/axe.json"] = strongerAxeJson;
run.ContentChanged();
run.Ticks(1);
```

A model added with `AddModel` can be named but not drawn, and has no rig.
Pass it a `ModelCollision` as well when the game asks for the model's [collision](physics.md#model-shapes).
To read a game's real content, give the test a `CookedFolder` over its cooked output.

## Planned

- Mods as folders of JSON that add or replace entries by id. A [bundle](#bundles) can add entries, but not replace them.
- Unmounting a bundle. A mounted bundle stays until the game closes.
- Changing a bundle while the game runs. A bundle's files are read once, when it's mounted, and a change to them shows after the game starts again.
