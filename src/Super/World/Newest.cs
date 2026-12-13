using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// The order entities were given a component the frame shows only one of, such as a <see cref="Camera"/>, so the
/// newest wins and taking it away falls back to the one before. Each tracked type keeps the holders in the order they
/// got it; one that lost it or died is dropped when it's next looked up.
/// </summary>
internal sealed class Newest
{
    private readonly List<Entity>?[] _holders = new List<Entity>?[ComponentMask.MaxTypes];

    public Newest(ArchetypeTable types)
    {
        Track<Camera>(types);
        Track<DrawsTo>(types);
        Track<Sky>(types);
        Track<Shadows>(types);
        Track<AmbientOcclusion>(types);
        Track<Finish>(types);
        Track<ScreenEffects>(types);
        Track<LensFlareSettings>(types);
        Track<PaintSettings>(types);
        Track<Outlines>(types);
        Track<ScreenBounce>(types);
        Track<LightProbes>(types);
        Track<BakedLighting>(types);
        Track<Underwater>(types);
        Track<Puddles>(types);
        Track<MirrorPlane>(types);
        Track<Wind>(types);
    }

    /// <summary>The entity that got a <typeparamref name="T"/> most recently and still has it, or null.</summary>
    public static Entity? Of<T>(World world)
        where T : struct
    {
        int type = world.Archetypes.TypeIdOrMissing<T>();
        return type < 0 ? null : world.Archetypes.Newest.Holder(world, type);
    }

    /// <summary>
    /// The entity that got a <typeparamref name="T"/> most recently and still has it, passing over those that also
    /// have a <typeparamref name="TWithout"/>, or null.
    /// </summary>
    public static Entity? Of<T, TWithout>(World world)
        where T : struct
        where TWithout : struct
    {
        int type = world.Archetypes.TypeIdOrMissing<T>();
        return type < 0 ? null : world.Archetypes.Newest.Holder(world, type, world.Archetypes.TypeIdOrMissing<TWithout>());
    }

    /// <summary>Every entity that has a <typeparamref name="T"/>, from the one that has had it longest to the newest.</summary>
    public static ReadOnlySpan<Entity> Holders<T>(World world)
        where T : struct
    {
        int type = world.Archetypes.TypeIdOrMissing<T>();
        if (type < 0)
        {
            return default;
        }

        var holders = world.Archetypes.Newest.Tracked(type);
        // A loop, since a lambda that reads the world would be made anew every frame.
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            if (!(world.IsAlive(holders[i]) && world.Has(holders[i], type)))
            {
                holders.RemoveAt(i);
            }
        }

        return CollectionsMarshal.AsSpan(holders);
    }

    private List<Entity> Tracked(int type) =>
        _holders[type] ?? throw new InvalidOperationException($"Component type {type} isn't one the world keeps the newest of.");

    private Entity? Holder(World world, int type, int without = -1)
    {
        var holders = Tracked(type);
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            var entity = holders[i];
            if (!(world.IsAlive(entity) && world.Has(entity, type)))
            {
                holders.RemoveAt(i);
            }
            else if (without < 0 || !world.Has(entity, without))
            {
                return entity;
            }
        }

        return null;
    }

    private void Track<T>(ArchetypeTable types)
    {
        int type = types.TypeId<T>();
        var holders = _holders[type] = [];
        types.Reactions.Listen(type, entity =>
        {
            // One given it again moves to the end, so it's the newest once more.
            int earlier = holders.IndexOf(entity);
            if (earlier >= 0)
            {
                holders.RemoveAt(earlier);
            }

            holders.Add(entity);
        }, removed: false);
    }
}
