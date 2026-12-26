using System.ComponentModel;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>A <see cref="Ghost"/> as a scene file writes it. The component is the renderer's, so the file form is here.</summary>
[WritesComponent(typeof(Ghost))]
internal readonly record struct GhostInFile(Vector3 Color, float Opacity = 1f) : IWrittenComponent
{
    public object ToComponent() => new Ghost(Color, Opacity);

    public IWrittenComponent From(object component) => new GhostInFile(((Ghost)component).Color, ((Ghost)component).Opacity);
}

/// <summary>
/// An <see cref="AmbienceZone"/> as a scene file writes it: a <c>size</c> for a box or a <c>radius</c> for a ball, as
/// the zone itself is only made by <see cref="AmbienceZone.Box"/> and <see cref="AmbienceZone.Sphere"/>.
/// </summary>
[WritesComponent(typeof(AmbienceZone))]
internal readonly record struct AmbienceZoneInFile(
    [Unit("m"), Description("A box's full width, height and depth. Write this or a radius.")] Vector3? Size = null,
    [Unit("m"), Description("A ball's radius. Write this or a size.")] float? Radius = null,
    [Unit("m"), Description("How far outside it the sound fades away over.")] float Fade = 0f,
    [Description("A zone with a higher number quiets the ones below it where they overlap.")] int Priority = 0)
    : IWrittenComponent
{
    public object ToComponent()
    {
        try
        {
            return (Size, Radius) switch
            {
                ({ } size, null) => AmbienceZone.Box(size, Fade) with { Priority = Priority },
                (null, { } radius) => AmbienceZone.Sphere(radius, Fade) with { Priority = Priority },
                _ => throw new ArgumentException("an ambience zone needs a size or a radius, and not both"),
            };
        }
        catch (ArgumentOutOfRangeException wrong)
        {
            // The zone's own words, without the parameter's name that .NET adds.
            throw new ArgumentException(wrong.Message.Split('\n')[0].Split(" (Parameter")[0], wrong);
        }
    }

    public IWrittenComponent From(object component)
    {
        var zone = (AmbienceZone)component;
        return zone.IsSphere
            ? new AmbienceZoneInFile(Radius: zone.Radius, Fade: zone.Fade, Priority: zone.Priority)
            : new AmbienceZoneInFile(Size: zone.Size, Fade: zone.Fade, Priority: zone.Priority);
    }
}

/// <summary>
/// An <see cref="Animated"/> as a scene file writes it: a rig playing one of its clips round and round. A game that
/// wants states and actions builds an <see cref="AnimationController{TState, TAction}"/> in code.
/// </summary>
[WritesComponent(typeof(Animated))]
internal readonly record struct AnimatedInFile(
    [Description("The model whose skeleton and clips to play.")] Rig Rig,
    [Description("The clip's name, as the model has it.")] string Clip,
    [Description("How fast it plays, where 1 is as it was made.")] float Speed = 1f)
    : IWrittenComponent
{
    private enum Playing
    {
        Clip,
    }

    private enum Nothing;

    public object ToComponent()
    {
        if (!Rig.HasClip(Clip))
        {
            throw new ArgumentException($"the rig has no clip {Clip}. It has: {string.Join(", ", Rig.ClipNames)}");
        }

        // ponytail: a controller for each entity. Share one for each rig and clip if a scene of hundreds shows it.
        return new Animated(new AnimationController<Playing, Nothing>(Rig).State(Playing.Clip, Rig.Clip(Clip), Speed).Start(Playing.Clip));
    }

    /// <summary>A controller is built in code, and nothing reads back which clip a file's one plays.</summary>
    public IWrittenComponent? From(object component) => null;
}

/// <summary>
/// A <see cref="Parent"/> as a scene file writes it. Which entity is the parent comes from where the entity sits in the
/// file, so only the bone is written: <c>"parent": { "bone": "mouth" }</c>.
/// </summary>
[WritesComponent(typeof(Parent))]
internal readonly record struct ParentInFile([Description("The bone of the parent's rig to ride on.")] string Bone) : IWrittenComponent
{
    public object ToComponent() => new Parent(default, Bone);

    /// <summary>Only a bone is written. A parent without one is where the entity sits in the file.</summary>
    public IWrittenComponent? From(object component) => ((Parent)component).Bone is { } bone ? new ParentInFile(bone) : null;

    /// <summary>
    /// The components to spawn under <paramref name="above"/>: with the parent the file wrote pointed at it, or with a
    /// new one. With nothing above there's no bone to ride on, so a written parent is left out.
    /// </summary>
    public static object[] Under(object[] components, Entity? above)
    {
        int written = Array.FindIndex(components, component => component is Parent);
        if (above is not { } parent)
        {
            return written < 0 ? components : [.. components.Where(component => component is not Parent)];
        }

        if (written < 0)
        {
            return [.. components, new Parent(parent)];
        }

        object[] under = [.. components];
        under[written] = (Parent)components[written] with { Value = parent };
        return under;
    }
}
