using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>The limits a <see cref="RangeAttribute"/> puts on a number. An infinite end is no limit.</summary>
internal sealed class NumberRange(RangeAttribute range)
{
    private readonly double _least = Number(range.Minimum);
    private readonly double _most = Number(range.Maximum);

    private bool HasLeast => !double.IsInfinity(_least);

    private bool HasMost => !double.IsInfinity(_most);

    public bool Allows(double value) =>
        (range.MinimumIsExclusive ? value > _least : value >= _least)
        && (range.MaximumIsExclusive ? value < _most : value <= _most);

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

    private static double Number(object end) => Convert.ToDouble(end, CultureInfo.InvariantCulture);
}
