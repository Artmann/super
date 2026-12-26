using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Super;

/// <summary>What a program on the link knows of one type of component: its value on each entity, as it was last sent.</summary>
internal abstract class LinkComponent(string name)
{
    /// <summary>What the component is called on the link.</summary>
    public string Name => name;

    /// <summary>Writes a line for every entity whose component is new or another value than it was.</summary>
    /// <param name="rows">The components, each in the row its entity has in <paramref name="entities"/>.</param>
    public abstract void Write(ComponentColumn rows, ReadOnlySpan<Entity> entities, LinkLines lines);

    /// <summary>Forgets an entity's value, as its component was taken away.</summary>
    public abstract void Forget(Entity entity);

    public abstract void ForgetAll();
}

internal sealed class LinkComponent<T>(string name, JsonSerializerOptions options) : LinkComponent(name)
{
    // Both by the entity's ID. A sent value counts for the generation it was sent for plus one, so 0 is none.
    private T[] _sent = [];
    private int[] _sentFor = [];

    public override void Write(ComponentColumn rows, ReadOnlySpan<Entity> entities, LinkLines lines)
    {
        var values = ((Column<T>)rows).Values;
        for (int row = 0; row < entities.Length; row++)
        {
            var entity = entities[row];
            if (entity.Id >= _sent.Length)
            {
                int room = Math.Max(entity.Id + 1, _sent.Length * 2);
                Array.Resize(ref _sent, room);
                Array.Resize(ref _sentFor, room);
            }

            ref var value = ref values[row];
            if (_sentFor[entity.Id] == entity.Generation + 1 && Same(ref _sent[entity.Id], ref value))
            {
                continue;
            }

            _sent[entity.Id] = value;
            _sentFor[entity.Id] = entity.Generation + 1;
            if (typeof(T) == typeof(Transform))
            {
                lines.Set(entity, Name, TransformInFile.Of(in Unsafe.As<T, Transform>(ref value)), options);
            }
            else
            {
                lines.Set(entity, Name, in value, options);
            }
        }
    }

    public override void Forget(Entity entity)
    {
        if (entity.Id < _sentFor.Length)
        {
            _sentFor[entity.Id] = 0;
        }
    }

    public override void ForgetAll() => Array.Clear(_sentFor);

    /// <summary>
    /// Whether two values are the same. Plain data is compared byte by byte, which is quick for any struct, and takes a
    /// number that isn't one as equal to itself. One with references in it says for itself, as a record struct does.
    /// </summary>
    private static bool Same(ref T one, ref T other) => RuntimeHelpers.IsReferenceOrContainsReferences<T>()
        ? EqualityComparer<T>.Default.Equals(one, other)
        : Bytes(ref one).SequenceEqual(Bytes(ref other));

    private static ReadOnlySpan<byte> Bytes(ref T value) => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref value), Unsafe.SizeOf<T>());
}
