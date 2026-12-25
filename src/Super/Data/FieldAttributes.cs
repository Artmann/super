namespace Super;

/// <summary>
/// What an editor calls a field of a record, when its name in the code isn't clear enough. It goes into the catalog's
/// schema as the field's <c>title</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class LabelAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// The unit a number in a record is in, such as <c>kg</c> or <c>m/s</c>, for an editor to show beside it. It goes into
/// the catalog's schema and changes nothing about how the number is read.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class UnitAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// The heading an editor puts a field under, such as <c>Looks</c>. Fields with the same one go together, wherever they
/// are in the record. It goes into the catalog's schema and changes nothing about how the field is read.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class GroupAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Says that a field only means something while another field of the same record has one of these values, as in
/// <c>[ShowIf(nameof(Kind), ItemKind.Tool)]</c>, so an editor can leave it out otherwise. It goes into the catalog's
/// schema and changes nothing about how the field is read. The field needs a default.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ShowIfAttribute(string field, params object?[]? values) : Attribute
{
    /// <summary>The other field's name in the code.</summary>
    public string Field { get; } = field;

    /// <summary>The values it's shown for. A lone null in the code arrives as no list at all.</summary>
    public IReadOnlyList<object?> Values { get; } = values ?? [null];
}
