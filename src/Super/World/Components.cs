using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// What an entity looks like. With a <see cref="Transform"/>, the world
/// draws it, keyed by the entity's ID. A color tints the model and keeps its textures. A mesh
/// mask from <see cref="ContentModels.Meshes"/> shows only some of its meshes; null shows them all. A fade
/// fades it out with distance from the camera, winning over its surfaces' own. An opacity shows that much of it,
/// from 0 to 1, such as for something fading out as it goes. A texture takes the place of the model's textured
/// materials' colour textures, as <see cref="ModelOptions.Texture"/> does. A range says how small it may get on screen,
/// how far it casts a shadow, and how it swaps with a merged stand-in, as <see cref="ModelOptions.Range"/> does.
/// Levels are simpler versions drawn in its place further away, as <see cref="ModelOptions.Levels"/> are.
/// </summary>
[SceneComponent]
public record struct Model(
    ModelRef Value, Vector3? Color = null, MeshMask? Meshes = null, DistanceFade? Fade = null, float? Opacity = null, TextureRef? Texture = null,
    VisibilityRange? Range = null, IReadOnlyList<ModelLevel>? Levels = null);

/// <summary>
/// Where an entity was at the last tick, which drawing blends from so it moves smoothly. Every entity with a
/// <see cref="Transform"/> gets one, and Super copies the transform into it before each Update. Until the first copy
/// there's nothing to blend from, so a new entity's first frame shows it exactly where it is.
/// </summary>
internal struct LastTick
{
    internal Transform Previous;
    internal float PreviousPhase;
    internal bool HasPrevious;
}

/// <summary>
/// Attaches an entity to another. Its own <see cref="Transform"/> then counts from the
/// parent's, so a lamp on a cart is an entity with a Parent and a small offset. Name a
/// <paramref name="Bone"/> of an <see cref="Animated"/> or <see cref="Posed"/> parent's rig, such as "hand_l", to
/// count from that joint instead, following it between ticks as the model is drawn.
/// Destroying the parent destroys the child too.
/// </summary>
/// <param name="Value">The entity to count from.</param>
/// <param name="Bone">
/// A joint or socket of the parent's rig to count from, or null for the parent itself. A socket leaves out the joint's
/// scale, so what's attached keeps its own size.
/// </param>
public record struct Parent(Entity Value, string? Bone = null);

/// <summary>
/// Ties an entity to a state, so it's destroyed on leaving that state. Anything without
/// this carries through. Its children go with it, so only the entity at the top needs this.
/// </summary>
public record struct ScopedTo<TState>(TState State)
    where TState : struct, Enum;

/// <summary>
/// The same as <see cref="ScopedTo{TState}"/>, with the state by its name, which is how a scene file writes it:
/// <c>"scopedTo": { "state": "Playing" }</c>. The entity is destroyed when a state with that name is exited, whichever
/// enum it's in.
/// </summary>
[SceneComponent]
public record struct ScopedTo(string State);

/// <summary>
/// Animates the entity with an <see cref="Animator"/>. The game loop moves the animator
/// on every tick, so systems only say what the character is doing, and
/// the world draws its pose. Without a <see cref="Model"/>, it
/// draws the rig's own model; with one, the model must have been cooked with a skeleton
/// and the animator's rig must be its own.
/// </summary>
public record struct Animated(Animator Value);

/// <summary>
/// Draws the entity's <see cref="Model"/> skinned by a pose the game builds itself, with no <see cref="Animator"/>:
/// the game adds the layers, sets joints and reaches limbs, and the world draws what the pose says.
/// A child's <see cref="Parent"/> can name one of its bones, and <c>world.JointMatrix</c> reads its joints.
/// Clip events, root motion and ragdolls need <see cref="Animated"/>; an entity takes one of the two, never both.
/// </summary>
public record struct Posed(AnimationPose Pose);

/// <summary>
/// Bends the model in a wave from head to tail as it's drawn. The head must face +z.
/// Amplitude and BodyLength are in the model's own units, and Phase, in radians, should
/// rise steadily in Update. The phase blends between ticks, as the transform does.
/// </summary>
[SceneComponent]
public record struct Swim(float Amplitude, float BodyLength, [OptionalInFiles, DegreesInFiles] float Phase);

/// <summary>
/// Marks an entity's <see cref="Model"/> as one that never moves, so baked lighting can hold it.
/// The world draws it static, and throws if it also swims or is animated.
/// </summary>
[SceneComponent]
public readonly record struct Static;

/// <summary>
/// Leaves an entity, and every entity whose <see cref="Parent"/> chain leads to it, out of the frame and the audio:
/// its model, lights and emitters aren't drawn and its sound fades out, as if those components were gone, until the
/// Hidden is taken away. The entity keeps its components and its place in queries.
/// </summary>
[SceneComponent]
public readonly record struct Hidden;

/// <summary>
/// Keeps an entity's <see cref="Model"/> drawn by every camera that draws its <see cref="Super.Layers"/>, wherever it
/// is and however small, for something that must never pop out, such as a held weapon. Culling, by view and by size,
/// leaves it alone, so mark only what needs it. <see cref="Hidden"/> still hides it.
/// </summary>
[SceneComponent]
public readonly record struct AlwaysDrawn;

/// <summary>
/// Draws an entity's <see cref="Model"/> only in pictures, with <see cref="DrawsTo"/>, and leaves it out of the window,
/// every shadow, the light probes, reflections and bakes. For a character posed for a portrait or an item turning
/// in an inventory slot, set up somewhere out of the way: the level never sees it. Give it and its camera a
/// <see cref="Super.Layers"/> of their own, so other pictures leave it out too.
/// </summary>
[SceneComponent]
public readonly record struct StudioSubject;

/// <summary>
/// The layers an entity's <see cref="Model"/> is on, up to 32, which decide which cameras draw it: a camera draws it
/// when either has no layers, or they share one. See <see cref="Camera.Layers"/>. Layers don't change shadows,
/// probes or reflections: a model on a layer one camera leaves out still casts its shadow there.
/// </summary>
/// <param name="Mask">One bit for each layer, from layer 0 in the lowest bit. Zero is on no layer.</param>
[SceneComponent]
public readonly record struct Layers(uint Mask)
{
    /// <summary>The layers an enum's values name, each from 0 to 31, such as <c>Layers.Of(Layer.Monsters)</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is below 0 or above 31.</exception>
    public static Layers Of<T>(params ReadOnlySpan<T> layers) where T : struct, Enum
    {
        uint mask = 0;
        foreach (var layer in layers)
        {
            long value = Convert.ToInt64(layer, CultureInfo.InvariantCulture);
            if (value is < 0 or > 31)
            {
                throw new ArgumentOutOfRangeException(nameof(layers), value,
                    string.Create(CultureInfo.InvariantCulture, $"Layer {layer} is {value}, but layers can be from 0 to 31."));
            }

            mask |= 1u << (int)value;
        }

        return new Layers(mask);
    }

    /// <summary>Whether a camera on these layers draws a model on <paramref name="other"/>, or the other way round.</summary>
    public bool Shares(Layers other) => Mask == 0 || other.Mask == 0 || (Mask & other.Mask) != 0;
}
