using System.Numerics;
using System.Text.Json.Nodes;

namespace Super.Cook;

/// <summary>
/// Lets a source's settings name a colour of <c>palette.json</c>, at the root of its content, instead of giving its
/// numbers: see <see cref="NamedColors"/>. The palette is read through the <see cref="CookInput"/> the first time a name
/// needs it, so a change to it cooks again the sources that named one of its colours, and only those. Make one per cook
/// of a source; <paramref name="error"/> hears each problem.
/// </summary>
public sealed class CookPalette(CookInput input, Action<string> error)
{
    private NamedColors? _palette;
    private bool _read;

    /// <summary>The path from a source's folder to <c>palette.json</c> at its root.</summary>
    private static string PathFrom(CookInput input) =>
        string.Concat(Enumerable.Repeat("../", input.Name.Count(c => c == '/'))) + NamedColors.FileName;

    /// <summary>
    /// Replaces a colour name in <paramref name="parent"/>'s <paramref name="key"/> with its three numbers, as light when
    /// <paramref name="linear"/> and as written otherwise. Numbers are left as they are. <paramref name="where"/> leads
    /// the message, such as <c>material rule "bark": </c>. False when the name can't be found, which is reported.
    /// </summary>
    public bool Resolve(JsonObject parent, string key, bool linear, string where)
    {
        if (parent[key] is not JsonValue value || !value.TryGetValue<string>(out var name))
        {
            return true;
        }

        string why = $"{where}\"{key}\" names \"{name}\"";
        if (Read(why) is not { } palette)
        {
            return false;
        }

        if (!palette.TryGet(name, out var srgb))
        {
            error($"{why}: {palette.Missing(name)}");
            return false;
        }

        var numbers = linear ? srgb.Linear : new Vector3(srgb.R, srgb.G, srgb.B);
        parent[key] = new JsonArray(numbers.X, numbers.Y, numbers.Z);
        return true;
    }

    // The palette at the source's root, read once, or null when it can't be, which is reported once.
    private NamedColors? Read(string why)
    {
        if (_read)
        {
            return _palette;
        }

        _read = true;
        try
        {
            _palette = NamedColors.Parse(input.Read(PathFrom(input)));
        }
        catch (FileNotFoundException)
        {
            error($"{why}, but the content has no {NamedColors.FileName} at its root.");
        }
        catch (FormatException problem)
        {
            error(problem.Message);
        }

        return _palette;
    }
}
