namespace Super;

/// <summary>
/// Marks a component that a scene file can put on its entities, under the struct's name in camelCase:
/// <c>[SceneComponent] record struct SpawnPoint(int Team = 0)</c> is <c>"spawnPoint": { "team": 1 }</c>. Super finds the
/// marked structs in the game's own assembly and in the libraries it uses, so there's nothing to register. A component
/// that only code spawns needs no mark. See "Scenes in files" in docs/ecs.md.
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class SceneComponentAttribute : Attribute;

/// <summary>
/// The fields a scene file writes for one of the engine's components whose own aren't what a person would write, such as
/// a rotation in degrees for a <see cref="Transform"/>. <see cref="WritesComponentAttribute"/> says which it's for.
/// </summary>
internal interface IWrittenComponent
{
    /// <summary>The component these fields describe. Fields that can't make one throw an <see cref="ArgumentException"/>.</summary>
    object ToComponent();

    /// <summary>
    /// The fields that describe a component there is, whatever this one's own are. Null for one that no file can write.
    /// </summary>
    IWrittenComponent? From(object component);
}

/// <summary>Marks an <see cref="IWrittenComponent"/> as what a scene file writes for a component, which has no mark of its own.</summary>
[AttributeUsage(AttributeTargets.Struct)]
internal sealed class WritesComponentAttribute(Type component) : Attribute
{
    public Type Component { get; } = component;
}

/// <summary>
/// Marks a constructor parameter that code must give but a scene file can leave out, such as a light's place, which
/// counts from its entity's.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class OptionalInFilesAttribute : Attribute;

/// <summary>Marks an angle that code has in radians and a scene file writes in degrees.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
internal sealed class DegreesInFilesAttribute : Attribute;
