using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
        IsInDegrees = Find<DegreesInFilesAttribute>(property) is not null;
        Unit = Find<UnitAttribute>(property)?.Text;
        Group = Find<GroupAttribute>(property)?.Name;
        ShowIf = Find<ShowIfAttribute>(property);
        if (Find<RangeAttribute>(property) is { } range)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            RequireNumber(property, type);
            Range = new NumberRange(range, type);
        }
    }

    public string? Label { get; }

    public string? Description { get; }

    public string? Unit { get; }

    /// <summary>Whether it's an angle that scene files have in degrees and code in radians.</summary>
    public bool IsInDegrees { get; }

    public string? Group { get; }

    /// <summary>The attribute as the code has it. <see cref="FieldCondition"/> is what it means in a file.</summary>
    public ShowIfAttribute? ShowIf { get; }

    public NumberRange? Range { get; }

    public static FieldHints Of(JsonPropertyInfo property) => Known.GetValue(property, key => new FieldHints(key));

    /// <summary>Whether a file must have the field, as it has no default.</summary>
    public static bool IsRequired(JsonPropertyInfo property) =>
        property.IsRequired || property.AssociatedParameter is { HasDefaultValue: false, IsMemberInitializer: false };

    /// <summary>
    /// Reads the attributes of every field a record can hold, at any depth, so a misplaced one stops the first load and
    /// not a later one, when a file happens to set that field.
    /// </summary>
    public static void RequireValid(Type record, JsonSerializerOptions options)
    {
        var seen = new HashSet<Type>();
        var waiting = new Stack<Type>([record]);
        while (waiting.TryPop(out var next))
        {
            var type = Nullable.GetUnderlyingType(next) ?? next;
            if (!seen.Add(type))
            {
                continue;
            }

            var info = options.GetTypeInfo(type);
            if (info.ElementType is { } element)
            {
                waiting.Push(element);
            }

            foreach (var property in info.Properties)
            {
                FieldCondition.Of(property, info, options);
                if (property.Set is not null || property.AssociatedParameter is not null)
                {
                    waiting.Push(property.PropertyType);
                }
            }
        }
    }

    /// <summary>
    /// Finds an attribute on the property or on the constructor parameter that fills it. In a positional record a plain
    /// <c>[Range(0, 10)]</c> lands on the parameter, and <c>[property: Range(0, 10)]</c> on the property. A field
    /// inherited from another positional record has its attributes on that record's parameter.
    /// </summary>
    private static T? Find<T>(JsonPropertyInfo property)
        where T : Attribute => On<T>(property.AttributeProvider) ?? On<T>(property.AssociatedParameter?.AttributeProvider) ?? OnDeclaring<T>(property.AttributeProvider as MemberInfo);

    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "Super.targets roots the game's assembly for the web, so the trimmer keeps its records' constructors.")]
    private static T? OnDeclaring<T>(MemberInfo? member)
        where T : Attribute => member?.DeclaringType?.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Where(parameter => parameter.Name == member.Name)
            .Select(On<T>)
            .FirstOrDefault(found => found is not null);

    private static T? On<T>(ICustomAttributeProvider? place)
        where T : Attribute => place?.GetCustomAttributes(typeof(T), inherit: true).OfType<T>().FirstOrDefault();

    /// <summary>Stops a range on something that isn't a number, which would never be checked. This is a mistake in code, not data.</summary>
    private static void RequireNumber(JsonPropertyInfo property, Type type)
    {
        if (!JsonLeafCheck.IsNumber(type))
        {
            throw new InvalidOperationException($"{property.DeclaringType.Name}.{property.Name} has a Range, but it isn't a number.");
        }
    }
}
