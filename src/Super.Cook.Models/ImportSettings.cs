using System.Text.Json;
using System.Text.Json.Serialization;

namespace Super.Cook.Models;

/// <summary>
/// The model cooker's settings, read from the <c>"model"</c> settings of <c>cook.json</c>
/// rules and the model's sidecar.
/// </summary>
public sealed class ModelSettings : ImportSettings
{
    /// <summary>
    /// Cooks each entry as its own asset, <c>source#key</c>, instead of the whole file. A part
    /// takes every setting written beside <c>parts</c>, unless it sets that one itself.
    /// </summary>
    public Dictionary<string, ImportSettings>? Parts { get; set; }
}

/// <summary>How to turn one model file, or one part of it, into a cooked model.</summary>
public class ImportSettings
{
    /// <summary>Real-world size of the model's longest axis in metres; 0 keeps the source scale.</summary>
    public float TargetLength { get; set; }

    /// <summary>Turns the model around the vertical axis, in degrees, so it faces the way a game expects.</summary>
    public float RotateY { get; set; }

    /// <summary>
    /// Keeps only what's under the nodes whose name contains this, for files that hold
    /// several variants side by side, as Poly Haven's plant sets do. Not for rigged models.
    /// </summary>
    public string? Node { get; set; }

    /// <summary>
    /// Keeps each mesh of a static model as its own part, named by the mesh, instead of merging the
    /// meshes that share a material. Needed to show some parts with <c>Content.Parts</c>. Rigged
    /// models always keep their meshes.
    /// </summary>
    public bool KeepMeshes { get; set; }

    /// <summary>
    /// Keeps the file's own origin: the model is turned and scaled about it, but not centred or
    /// stood on the ground. For a model whose origin means something, such as a character whose
    /// file also holds alternative parts that would throw off the bounds.
    /// </summary>
    public bool KeepOrigin { get; set; }

    /// <summary>
    /// Block-compresses the model's textures, to a quarter of the memory or less: normal maps as BC5, height maps as
    /// BC4 and the rest as BC7. On by default. Turn it off to keep every pixel exactly, at four times the size.
    /// </summary>
    public bool CompressTextures { get; set; } = true;

    /// <summary>
    /// How the model's textures are sampled: <c>linear</c> (the default) or <c>nearest</c>. Use nearest for pixel art:
    /// it keeps each texture's original pixels with no mip chain and no compression, so texels stay sharp and an edge
    /// never takes colour from the texels beside it. Textures a material graph makes stay linear.
    /// </summary>
    public string Filter { get; set; } = "linear";

    public List<MaterialRule> Materials { get; set; } = [];

    /// <summary>
    /// Cooks the model's shape for physics beside it, which <c>content.Models.Collision</c> gives by the model's name. Without
    /// it the model has none.
    /// </summary>
    public CollisionSource? Collision { get; set; }

    /// <summary>
    /// Clips from other files, such as Mixamo's one-animation FBX files. Clips of the same rig are matched to
    /// the model's joints by name, and clips of another humanoid skeleton are retargeted onto the model.
    /// </summary>
    public List<AnimationSource> Animations { get; set; } = [];

    /// <summary>
    /// The model's joint for each human bone, such as <c>{ "LeftUpperLeg": "thigh_L" }</c>, for joints whose names
    /// don't say which bone they are. A joint of null takes a bone a joint was wrongly found for away. Clips from
    /// another skeleton are retargeted onto the model through these bones.
    /// </summary>
    public Dictionary<string, string?> Humanoid { get; set; } = [];

    /// <summary>Moments and windows in the clips, such as footsteps and hitboxes, that animators report as they play past them.</summary>
    public List<AnimationEventSource> Events { get; set; } = [];

    /// <summary>Named places on joints to attach things to, such as a sword's grip in a hand.</summary>
    public List<SocketSource> Sockets { get; set; } = [];

    public Dictionary<string, LimitSource> JointLimits { get; set; } = [];
}

/// <summary>How to make a model's collision. A rigged model's is of its rest pose.</summary>
public sealed class CollisionSource
{
    /// <summary>
    /// <c>mesh</c>, the default, for the model's own triangles, which only a static body can have, or <c>hull</c> for the
    /// convex hull round them, which can move.
    /// </summary>
    public string Shape { get; set; } = "mesh";

    /// <summary>
    /// Merges a mesh's corners within cells this many metres wide, to leave fewer triangles. A surface can move by up to
    /// a cell. 0, the default, keeps every triangle.
    /// </summary>
    public float Simplify { get; set; }
}

/// <summary>
/// A named place on a joint. <see cref="Offset"/> is in metres along the joint's axes, and <see cref="Rotation"/> turns
/// from them, so a socket on a scaled-down model is still measured in metres.
/// </summary>
public sealed class SocketSource
{
    /// <summary>The name a game attaches by, in place of a joint's.</summary>
    public string Name { get; set; } = "";

    /// <summary>The joint the socket moves with.</summary>
    public string Joint { get; set; } = "";

    /// <summary>Where the socket is from the joint, in metres along its x, y and z axes. Without it, on the joint.</summary>
    public float[]? Offset { get; set; }

    /// <summary>
    /// How far the socket turns from the joint, in degrees about its x, y and z axes: z first, then x, then y. Without
    /// it, the joint's own turn.
    /// </summary>
    public float[]? Rotation { get; set; }
}

/// <summary>
/// A moment in a clip, with <see cref="Time"/>, or a window, with <see cref="From"/> and <see cref="To"/>, in
/// seconds of the clip.
/// </summary>
public sealed class AnimationEventSource
{
    /// <summary>The clip's name, as the file or <see cref="AnimationSource.Name"/> gives it.</summary>
    public string Clip { get; set; } = "";

    public string Name { get; set; } = "";

    public float? Time { get; set; }

    public float? From { get; set; }

    public float? To { get; set; }

    /// <summary>A joint whose place in the model the game is told when the event happens, such as the foot that lands.</summary>
    public string? Joint { get; set; }

    /// <summary>
    /// A sound to play at the joint when the event happens, or as a window begins, by its content name, such as
    /// <c>sounds/step.wav</c>. An event with a sound needn't have a name; it's named after the sound.
    /// </summary>
    public string? Sound { get; set; }

    /// <summary>How loud the sound plays, from 0. Without it, 1.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>How far each play's pitch may move up or down, from 0 up to 1. 0.08 is ±8%.</summary>
    public float PitchVariation { get; set; }
}

/// <summary>A file next to the model to take clips from.</summary>
public sealed class AnimationSource
{
    public string File { get; set; } = "";

    /// <summary>
    /// The clip's name in the game. Without one, the file's name without its extension. In a file of several clips,
    /// each keeps its own name, and this goes in front of it.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>The file's joint for each human bone whose joint's name doesn't say it, as the model's <c>humanoid</c>.</summary>
    public Dictionary<string, string?> Humanoid { get; set; } = [];

    /// <summary>
    /// Plays the clip on the spot: its root, such as the hips, stays over the ground where the first frame puts it,
    /// for a clip that walks or steps back while the game moves the character itself. It still rises and falls.
    /// </summary>
    public bool InPlace { get; set; }

    /// <summary>
    /// <c>planted</c> bends the legs of a clip retargeted from another skeleton, so the feet stand where the clip's do
    /// while they're on or near the ground. <c>free</c>, the default, leaves them where the turned legs put them.
    /// </summary>
    public string Feet { get; set; } = "free";
}

/// <summary>
/// Overrides for every material whose name contains <see cref="Match"/>. Model files
/// often link only colour and normal maps, so surface maps are connected here.
/// </summary>
public sealed class MaterialRule
{
    public string Match { get; set; } = "";

    /// <summary>
    /// A material graph, <c>*.material.cs</c>, or a variant of one, <c>*.material.json</c>, by its path from the
    /// model's folder. It runs while the model cooks and gives the material its colour, normal and surface textures,
    /// so it can't be used with <see cref="BaseColor"/>, <see cref="Normal"/>, <see cref="Surface"/> or
    /// <see cref="Alpha"/>. The meshes' UVs are read in metres: they're divided by the graph's width.
    /// </summary>
    public string? Graph { get; set; }

    /// <summary>The size the graph runs at, in pixels across: a power of two from 16 to 4096. The default is 1024.</summary>
    public int? GraphSize { get; set; }

    /// <summary>
    /// Turns the meshes' UVs into metres before anything reads them, for a quick unwrap such as Blender's Smart UV
    /// Project that packs its islands at whatever scale fits. Each island, the triangles joined by shared UVs, is scaled
    /// about its centre until a metre of surface covers one unit of UV, so a <see cref="Graph"/> or a tiling texture
    /// is the same size on every part of the model. The metres are in-game metres, measured after the file's unit scale,
    /// a rig's rest pose and the settings' targetLength. An island is scaled evenly, so one the unwrap stretched stays
    /// stretched.
    /// </summary>
    public bool MetreUvs { get; set; }

    public string? BaseColor { get; set; }

    /// <summary>
    /// A grey image of opacity, whose red becomes the colour texture's alpha. Poly Haven's
    /// glTF plants ship their leaf cut-outs this way, beside a colour JPEG with no alpha.
    /// </summary>
    public string? Alpha { get; set; }

    public string? Normal { get; set; }

    /// <summary>Ignores the normal map linked in the model file, for maps that do more harm than good.</summary>
    public bool NoNormalMap { get; set; }

    /// <summary>Red is metalness, green is roughness, alpha is opacity.</summary>
    public string? Surface { get; set; }

    /// <summary>
    /// Red is how much soft light reaches the surface, white for all and black for none. A glTF file links its own
    /// occlusion texture, which this replaces.
    /// </summary>
    public string? Occlusion { get; set; }

    /// <summary>
    /// Which UV set reads the occlusion texture: 0 for the first, 1 for the second (<c>TEXCOORD_1</c>). Without it, a
    /// texture the glTF file links is read through the set the file says, and one named here through the first.
    /// </summary>
    public int? OcclusionUv { get; set; }

    /// <summary>Ignores the occlusion texture linked in the model file.</summary>
    public bool NoOcclusionMap { get; set; }

    /// <summary>Texture of the light the surface gives off.</summary>
    public string? Emissive { get; set; }

    /// <summary>Multiplies the emissive texture. Without a texture it's the glow itself.</summary>
    public float[]? EmissiveColor { get; set; }

    public float[]? Color { get; set; }

    /// <summary>How much tint a transparent material adds.</summary>
    public float Opacity { get; set; } = 1f;

    public float Clearcoat { get; set; }

    /// <summary>A height map in red, white at the top. Needs <see cref="HeightDepth"/>.</summary>
    public string? Height { get; set; }

    /// <summary>
    /// How far below the top black in the height map lies, in metres. With a <see cref="Graph"/> that makes a height,
    /// the height map is the graph's and this is its <c>Depth</c> unless given here; 0 turns its parallax off.
    /// </summary>
    public float? HeightDepth { get; set; }

    /// <summary>Fine grain over the colour, where mid grey changes nothing. Tiled <see cref="DetailScale"/> times as often.</summary>
    public string? DetailColor { get; set; }

    /// <summary>A second normal map, tiled <see cref="DetailScale"/> times as often and blended over the first.</summary>
    public string? DetailNormal { get; set; }

    /// <summary>
    /// How many times the detail textures repeat for each repeat of the others. With a
    /// <see cref="DetailGraph"/> it follows from the two graphs' widths unless given here.
    /// </summary>
    public float? DetailScale { get; set; }

    /// <summary>
    /// A small material graph laid over a <see cref="Graph"/> as its detail: fine grain that holds up close, where the
    /// main graph's pixels run out. Its normal map becomes the detail normal, and its colour, divided by its average
    /// brightness, the detail colour, so it brightens and darkens without changing the main graph's colour. It tiles
    /// at its own <c>Width</c>. Can't be used with <see cref="DetailColor"/> or <see cref="DetailNormal"/>.
    /// </summary>
    public string? DetailGraph { get; set; }

    /// <summary>The size the detail graph runs at, in pixels across: a power of two from 16 to 4096. The default is 1024.</summary>
    public int? DetailGraphSize { get; set; }

    /// <summary>The surface texture's blue channel says where the detail textures show.</summary>
    public bool DetailMask { get; set; }

    /// <summary>
    /// Darkens and lightens the colour in broad patches laid by where the surface is in the world, not by its UVs, so a
    /// texture that repeats across a big wall or floor doesn't show it.
    /// </summary>
    public bool WorldVariation { get; set; }

    /// <summary>
    /// Opacity fades the surface out softly instead of cutting it, through a pattern of pixels that anti-aliasing
    /// blends. For decals such as stains and grime laid just in front of another surface. Opacity comes from the colour
    /// and surface textures' alpha, as for <see cref="AlphaCutoff"/>, or from a graph's <c>Opacity</c>.
    /// </summary>
    public bool Dithered { get; set; }

    /// <summary>
    /// Water stands on the surface where it lies below the level the game sets with <c>View.Puddles</c>, and it is damp
    /// for a band above. Its height map counts, so hollows fill first. Without a level it stays dry.
    /// </summary>
    public bool Puddles { get; set; }

    /// <summary>Decals the game lays don't land on the material. A rigged model never takes them anyway.</summary>
    public bool NoDecals { get; set; }

    /// <summary>Light that spreads under the surface, for skin, wax and marble. Off by default.</summary>
    public SubsurfaceRule? Subsurface { get; set; }

    /// <summary>
    /// Overrides the value in the model file, if it has one. The default is 0, or 1 with a
    /// <see cref="Graph"/>, since it multiplies the graph's metalness.
    /// </summary>
    public float? Metallic { get; set; }

    /// <summary>
    /// Overrides the value in the model file, if it has one. The default is 0.6, or 1 with a
    /// <see cref="Graph"/>, since it multiplies the graph's roughness.
    /// </summary>
    public float? Roughness { get; set; }

    /// <summary>
    /// Cuts out pixels whose opacity is below this. Opacity comes from the colour
    /// texture's alpha and the surface texture's alpha. Without a value, a glTF file's
    /// own MASK cutoff is used. With a <see cref="Graph"/>, the graph's <c>Opacity</c> is
    /// written into the colour texture's alpha, and the surface texture's alpha is left
    /// whole. The import fails if the cutoff would cut nothing, or everything. The colour texture's mips, and those of a
    /// <see cref="Surface"/> texture, keep as large a share of pixels past the cutoff as the full-size texture has, so
    /// thin threads and tips don't thin away in the distance.
    /// </summary>
    public float? AlphaCutoff { get; set; }

    public bool TwoSided { get; set; }

    /// <summary>
    /// For a tree's leaves. Points the normals out of the crown so it's lit as one shape,
    /// lets sunlight through from behind, and draws both sides. Every material this rule
    /// matches counts as one crown, so keep the trunk in a material of its own. Written
    /// <c>true</c>, or <c>{ "translucency": 0.8 }</c> to say how much light shines through.
    /// </summary>
    [JsonConverter(typeof(TrueOrObjectConverter<FoliageRule>))]
    public FoliageRule? Foliage { get; set; }

    /// <summary>
    /// Sways the material's vertices in the wind the game sets with <c>View.Wind</c>, more the higher they are above
    /// the lowest point of their part, in the G-buffer and the shadows alike. Written <c>true</c>, or
    /// <c>{ "sway": 0.1 }</c> for something stiffer than grass, such as ivy pinned to a wall.
    /// </summary>
    [JsonConverter(typeof(TrueOrObjectConverter<WindRule>))]
    public WindRule? Wind { get; set; }

    /// <summary>
    /// Cel shading for a cartoon look: the light falls into flat bands and shine is a hard spot. Written <c>true</c>,
    /// or <c>{ "steps": 2, "ramp": "ramp.png", "rim": [0.2, 0.2, 0.3] }</c>.
    /// </summary>
    [JsonConverter(typeof(TrueOrObjectConverter<ToonRule>))]
    public ToonRule? Toon { get; set; }

    /// <summary>Draws an ink line round the material's outline and along its creases, as the game's view sets it.</summary>
    public bool Outline { get; set; }

    public bool Transparent { get; set; }

    /// <summary>For transparent glass: 1 is straight through, as a window, and about 1.5 bends the view like a bottle or a marble.</summary>
    public float Ior { get; set; } = 1f;

    /// <summary>
    /// A surface shader to draw the material with instead of the standard one, by its file name without the extension,
    /// such as <c>puddles</c> for the game's <c>Shaders/puddles.frag</c>. Transparent materials can't use one yet.
    /// </summary>
    public string? Shader { get; set; }

    /// <summary>
    /// Numbers the <see cref="Shader"/> reads as <c>shaderParameters[i]</c>: up to 8 of up to 4 numbers each. Missing
    /// numbers are 0.
    /// </summary>
    public float[][]? ShaderParameters { get; set; }

    /// <summary>
    /// Textures the <see cref="Shader"/> reads with <c>shaderTexture(i, uv)</c>, by their paths from the model's
    /// folder: up to 4. Each is cooked as a texture of its own, and found by its name when the model loads.
    /// </summary>
    public string[]? ShaderTextures { get; set; }

    /// <summary>
    /// Bakes masks from the material's mesh while it cooks: how curved it is, how much of the sky it sees and how high
    /// above its base it is, which <see cref="Wear"/> and <see cref="Dirt"/> are laid by. They're read through the
    /// mesh's second UV set, TEXCOORD_1, where no two triangles may share texels, so the cook fails without one.
    /// </summary>
    public bool BakeMasks { get; set; }

    /// <summary>
    /// The size the masks of <see cref="BakeMasks"/> bake at, in pixels across: a power of two from 16 to 4096. The
    /// default is 512. Each step up takes four times the space.
    /// </summary>
    public int? MaskSize { get; set; }

    /// <summary>Worn edges: the colour and roughness convex edges turn to. Needs <see cref="BakeMasks"/>.</summary>
    public LayerRule? Wear { get; set; }

    /// <summary>
    /// Dirt: the colour and roughness hollows the sky can't reach, and the surface below 0.3 m above its base, turn
    /// to. Not over worn edges. Needs <see cref="BakeMasks"/>.
    /// </summary>
    public LayerRule? Dirt { get; set; }
}

/// <summary>A layer laid over a material by its baked masks, such as <see cref="MaterialRule.Wear"/>.</summary>
public sealed class LayerRule
{
    /// <summary>
    /// The layer's colour as three sRGB numbers from 0 to 1, as a colour picker shows it, which replace the surface's
    /// colour where it shows.
    /// </summary>
    public float[]? Color { get; set; }

    /// <summary>The layer's roughness, from 0 to 1. Without one it keeps the surface's own.</summary>
    public float? Roughness { get; set; }

    /// <summary>How strongly the layer shows where its mask is whole, from 0 to 1.</summary>
    public float Amount { get; set; }
}

/// <summary>A material that is leaves: see <see cref="MaterialRule.Foliage"/>.</summary>
public sealed class FoliageRule
{
    /// <summary>What <c>"foliage": true</c> lets through.</summary>
    public const float DefaultTranslucency = Rendition.Material.DefaultTranslucency;

    /// <summary>How much sunlight shines through from behind, from 0 for none to 1 for all of it.</summary>
    public float Translucency { get; set; } = DefaultTranslucency;

    /// <summary>
    /// Whether every mesh of the material is one crown, whose normals are pointed out of it: true, the default, for a
    /// tree. False keeps the normals the model gives, for leaves that aren't one rounded shape, such as ivy on a wall
    /// or grass across a yard, whose modelling tool bends them out of the surface they grow on.
    /// </summary>
    public bool Crown { get; set; } = true;
}

/// <summary>A cel-shaded material: see <see cref="MaterialRule.Toon"/>.</summary>
public sealed class ToonRule
{
    /// <summary>How many bands the light falls into, from 1 to 16. 3 by default.</summary>
    public int Steps { get; set; } = 3;

    /// <summary>A texture read from dark on its left to lit on its right instead of plain bands, cooked as linear data.</summary>
    public string? Ramp { get; set; }

    /// <summary>Linear light added along the shape's outline, three numbers. None by default.</summary>
    public float[]? Rim { get; set; }
}

/// <summary>How a material moves in the wind: see <see cref="MaterialRule.Wind"/>.</summary>
public sealed class WindRule
{
    /// <summary>
    /// How far it leans and swings, as a share of the view's wind strength: 1, the default, is grass, and less is
    /// stiffer, down to 0 for still. The small, quick flutter of its leaves is the same at any share above 0.
    /// </summary>
    public float Sway { get; set; } = 1f;
}

/// <summary>
/// Reads a rule written either as <c>true</c>, which is the rule with its defaults, <c>false</c>, which is none, or as an
/// object of the rule's own settings.
/// </summary>
internal sealed class TrueOrObjectConverter<T> : JsonConverter<T> where T : class, new()
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => new T(),
            JsonTokenType.False or JsonTokenType.Null => null,
            JsonTokenType.StartObject => JsonSerializer.Deserialize<T>(ref reader, options),
            _ => throw new JsonException($"must be true, false or an object, not {reader.TokenType}."),
        };

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>How light spreads under a material's surface. See Rendition.Subsurface.</summary>
public sealed class SubsurfaceRule
{
    /// <summary>How far light travels under the surface, in metres. Skin is about 0.01.</summary>
    public float Radius { get; set; }

    /// <summary>How far red, green and blue travel, as fractions of the radius. The default spreads them all the same.</summary>
    public float[]? Color { get; set; }

    /// <summary>How much light from behind shines through thin parts, from 0 to 1.</summary>
    public float Transmission { get; set; }
}
