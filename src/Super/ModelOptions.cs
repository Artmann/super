using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// How <see cref="View.Model(int, ModelRef, Matrix4x4, Vector3?)">view.Model</see> draws a model, beyond where it
/// stands. Every part may be left out: a model with no options is drawn as it was made.
/// </summary>
public readonly record struct ModelOptions
{
    /// <summary>
    /// Tints the model, as red, green and blue from 0 to 1. It multiplies the model's own colors and keeps its
    /// textures, and costs nothing extra, so every copy of a model can have its own. The cube is white under a color.
    /// </summary>
    public Vector3? Color { get; init; }

    /// <summary>
    /// A colour texture the model's textured materials read in place of their own, such as one palette of several for a
    /// model whose UVs index a palette atlas. Materials that are a plain colour keep it. Copies drawn with the same
    /// texture share one material, so they cost what a tint does, but each texture used with a material takes one of
    /// the renderer's material slots. Null draws the model's own textures.
    /// </summary>
    public TextureRef? Texture { get; init; }

    /// <summary>
    /// Bends the model as it swims. Its head must face +z. Like a color, this costs nothing extra, so every fish can
    /// have its own.
    /// </summary>
    public SwimMotion Swim { get; init; }

    /// <summary>
    /// Shows only some meshes of the model, the ones <see cref="ContentModels.Meshes"/> picked for the mask. Meshes it leaves
    /// out are not drawn, and cost no triangles. The mask must have been made for this model. Null shows them all.
    /// </summary>
    public MeshMask? Meshes { get; init; }

    /// <summary>
    /// Marks a model that never moves, so baked lighting can hold it; see "Static draws" in docs/views.md. A static
    /// model can't swim or take a pose, since a bake holds it where it stands.
    /// </summary>
    public bool Static { get; init; }

    /// <summary>
    /// Fades the model out with distance from the camera, winning over its surfaces' <see cref="Surface.FadeDistance"/>.
    /// </summary>
    public DistanceFade? Fade { get; init; }

    /// <summary>
    /// How much of the model shows, from 0, gone, to 1, whole, such as for something fading in or out. It's dithered like
    /// a fade with distance, and multiplies it. Null shows it whole.
    /// </summary>
    public float? Opacity { get; init; }

    /// <summary>
    /// How small the model may get on screen before it's left out, how far it casts a shadow, and its swap with the
    /// merged model that stands in for it far away. See "Visibility ranges" in docs/rendering.md. Null leaves all of
    /// that to the graphics settings.
    /// </summary>
    public VisibilityRange? Range { get; init; }

    /// <summary>
    /// Simpler versions of the model the game made itself, from nearest to furthest, each drawn in the one before's
    /// place beyond its swap, which cross-fades the two. See "Your own simpler models" in docs/rendering.md. The
    /// simpler ones are drawn whole, whatever <see cref="Meshes"/> shows of the model. Null, or none, draws the model at
    /// any distance.
    /// </summary>
    public IReadOnlyList<ModelLevel>? Levels { get; init; }

    /// <summary>
    /// The weights of the model's morph targets, by name, such as a sign's dents or a mask's smile: 0 for none of a
    /// target and 1 for all of it. It's read as the frame is drawn, so a game can keep one and change it. With a pose, it
    /// takes the place of the pose's own weights for the targets it names. Null leaves the model as it was made.
    /// </summary>
    public IReadOnlyDictionary<string, float>? Morphs { get; init; }

    /// <summary>
    /// Grows grass over the model's top surface, as the <see cref="Super.Grass"/> component does. Null grows none.
    /// </summary>
    public Grass? Grass { get; init; }

    /// <summary>
    /// The layers the model is on, which decide which cameras draw it, as the <see cref="Super.Layers"/> component does.
    /// The default is on no layer, so every camera draws it.
    /// </summary>
    public Layers Layers { get; init; }

    /// <summary>Keeps the model drawn wherever it is and however small, as the <see cref="Super.AlwaysDrawn"/> component does.</summary>
    public bool AlwaysDrawn { get; init; }

    /// <summary>Draws the model only in pictures, as the <see cref="Super.StudioSubject"/> component does.</summary>
    public bool StudioSubject { get; init; }

    /// <summary>The marks the renderer keeps or leaves out the model by.</summary>
    internal DrawMarks Marks =>
        (AlwaysDrawn ? DrawMarks.AlwaysDrawn : DrawMarks.None) | (StudioSubject ? DrawMarks.PicturesOnly : DrawMarks.None);

    /// <summary>
    /// Throws for a fade that ends before it starts, or for a static model that swims or has a pose, naming the
    /// options as <paramref name="name"/>.
    /// </summary>
    internal void Check(int key, bool posed, string name)
    {
        if (Fade is { } fading && DistanceFade.Problem(fading) is { } problem)
        {
            throw new ArgumentException($"Model {key}'s {problem}", name);
        }

        if (Opacity is { } opacity && !(opacity >= 0f && opacity <= 1f))
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"Model {key}'s opacity {opacity} must be from 0 to 1."), name);
        }

        if (Range is { } range && VisibilityRange.Problem(range) is { } trouble)
        {
            throw new ArgumentException($"Model {key}'s {trouble}", name);
        }

        Grass?.Check(key, name);

        if (Levels is { Count: > 0 } levels)
        {
            CheckLevels(key, levels, posed, name);
        }

        if (Static)
        {
            CheckStatic(key, posed, name);
        }
    }

    // A model's own levels swap by their range, so it can't also swap with a merged stand-in, and they aren't yet made
    // to pose, bake or grow grass.
    private void CheckLevels(int key, IReadOnlyList<ModelLevel> levels, bool posed, string name)
    {
        if (ModelLevels.Problem(levels) is { } problem)
        {
            throw new ArgumentException($"Model {key}'s {problem}", name);
        }

        if (LevelClash(posed) is { } clash)
        {
            throw new ArgumentException($"Model {key} has levels, so it can't also have {clash}. Draw it without one of them.", name);
        }
    }

    // What else the draw has that its levels can't go with, or null.
    private string? LevelClash(bool posed) => this switch
    {
        { Range: { GivesWay: not null } or { StandsIn: not null } } => "a swap with a merged stand-in",
        { Range: { LevelIn: not null } or { LevelOut: not null } } => "level swaps in its range",
        _ when posed => "a pose",
        { Morphs: not null } => "morphs",
        { Static: true } => "Static",
        { Grass: not null } => "grass",
        _ => null,
    };

    // A static model is baked where it stands, so it can't swim or move in a pose.
    private void CheckStatic(int key, bool posed, string name)
    {
        if (Swim.Amplitude != 0f)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"Model {key} is static, so it can't swim, but its swim has amplitude {Swim.Amplitude}. Draw it without Static, or without the swim."),
                name);
        }

        if (Morphs is not null)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"Model {key} is static, so it can't change shape with morphs. Draw it without Static, or without the morphs."),
                name);
        }

        if (posed)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"Model {key} is static, so it can't move in a pose. Draw it without Static, or without the pose."),
                name);
        }
    }

    /// <summary>Throws if <paramref name="meshes"/> was made for another model than <paramref name="model"/>.</summary>
    internal static void CheckMeshes(MeshMask? meshes, ModelRef model, string name)
    {
        if (meshes is { } mask && mask.ModelIndex != model.Index)
        {
            throw new ArgumentException($"The mesh mask was made for model {mask.ModelIndex}, not model {model.Index}. Make it with content.Models.Meshes for this model.", name);
        }
    }
}
