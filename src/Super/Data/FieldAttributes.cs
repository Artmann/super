namespace Super;

/// <summary>
/// What an editor calls a field of a record, when its name in the code isn't clear enough. It goes into the catalog's
/// schema as the field's <c>title</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class LabelAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// The unit a number in a record is in, such as <c>kg</c> or <c>m/s</c>, for an editor to show beside it. It goes into
/// the catalog's schema and changes nothing about how the number is read.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class UnitAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}
