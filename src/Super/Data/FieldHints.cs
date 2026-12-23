using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// What the attributes on one field of a record say about it. The schema and the validator both read them here, so
/// they never disagree.
/// </summary>
internal sealed class FieldHints
{
    // Every record of a catalog asks for the same fields, and reading attributes is slow.
    private static readonly ConditionalWeakTable<JsonPropertyInfo, FieldHints> Known = [];

    private FieldHints(JsonPropertyInfo property)
    {
        Label = Find<LabelAttribute>(property)?.Text;
        Description = Find<DescriptionAttribute>(property)?.Description;
        Unit = Find<UnitAttribute>(property)?.Text;
        if (Find<RangeAttribute>(property) is { } range)
        {
            RequireNumber(property);
            Range = new NumberRange(range);
        }
    }

    public string? Label { get; }

    public string? Description { get; }

    public string? Unit { get; }

    public NumberRange? Range { get; }

    public static FieldHints Of(JsonPropertyInfo property) => Known.GetValue(property, key => new FieldHints(key));

    /// <summary>
    /// Finds an attribute on the property or on the constructor parameter that fills it. In a positional record a plain
    /// <c>[Range(0, 10)]</c> lands on the parameter, and <c>[property: Range(0, 10)]</c> on the property.
    /// </summary>
    private static T? Find<T>(JsonPropertyInfo property)
        where T : Attribute => On<T>(property.AttributeProvider) ?? On<T>(property.AssociatedParameter?.AttributeProvider);

    private static T? On<T>(ICustomAttributeProvider? place)
        where T : Attribute => place?.GetCustomAttributes(typeof(T), inherit: true).OfType<T>().FirstOrDefault();

    /// <summary>Stops a range on something that isn't a number, which would never be checked. This is a mistake in code, not data.</summary>
    private static void RequireNumber(JsonPropertyInfo property)
    {
        if (!JsonLeafCheck.IsNumber(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType))
        {
            throw new InvalidOperationException($"{property.DeclaringType.Name}.{property.Name} has a Range, but it isn't a number.");
        }
    }
}
