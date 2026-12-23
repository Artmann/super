using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>
/// The limits a <see cref="RangeAttribute"/> puts on a number of a type. An infinite end is no limit. The attribute
/// holds doubles, so a limit on a float is rounded as the field itself is, and so is the value it's compared with.
/// </summary>
internal sealed class NumberRange(RangeAttribute range, Type type)
{
    private readonly double _least = Stored(Number(range.Minimum), type);
    private readonly double _most = Stored(Number(range.Maximum), type);

    private bool HasLeast => !double.IsInfinity(_least);

    private bool HasMost => !double.IsInfinity(_most);

    public bool Allows(double value)
    {
        double stored = Stored(value, type);
        return (range.MinimumIsExclusive ? stored > _least : stored >= _least)
            && (range.MaximumIsExclusive ? stored < _most : stored <= _most);
    }

    /// <summary>What a number must be, to go after "must be": <c>from 0 to 10</c>, or <c>more than 0</c>.</summary>
    public string Words()
    {
        if (HasLeast && HasMost && !range.MinimumIsExclusive && !range.MaximumIsExclusive)
        {
            return string.Create(CultureInfo.InvariantCulture, $"from {_least} to {_most}");
        }

        var ends = new List<string>();
        if (HasLeast)
        {
            ends.Add(string.Create(CultureInfo.InvariantCulture, $"{(range.MinimumIsExclusive ? "more than" : "at least")} {_least}"));
        }

        if (HasMost)
        {
            ends.Add(string.Create(CultureInfo.InvariantCulture, $"{(range.MaximumIsExclusive ? "less than" : "at most")} {_most}"));
        }

        return string.Join(" and ", ends);
    }

    /// <summary>Writes the limits into a field's schema, in JSON Schema's own words.</summary>
    public void Describe(JsonObject schema)
    {
        if (HasLeast)
        {
            schema[range.MinimumIsExclusive ? "exclusiveMinimum" : "minimum"] = _least;
        }

        if (HasMost)
        {
            schema[range.MaximumIsExclusive ? "exclusiveMaximum" : "maximum"] = _most;
        }
    }

    /// <summary>
    /// The number a field of this type ends up with. For a float that's the shortest number that reads back as the same
    /// float, so 0.1f is 0.1 and not 0.10000000149011612.
    /// </summary>
    private static double Stored(double value, Type type) => type == typeof(float)
        ? double.Parse(((float)value).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
        : value;

    private static double Number(object end) => Convert.ToDouble(end, CultureInfo.InvariantCulture);
}
