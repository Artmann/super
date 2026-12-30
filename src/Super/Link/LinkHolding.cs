using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Json;

namespace Super;

/// <summary>Takes hold of entities for the program on the link, such as while it drags one, and lets go of them.</summary>
internal sealed class LinkHolding(World world)
{
    /// <summary>Does <c>hold #12.0</c>. Returns why not, or null.</summary>
    public string? Hold(string? id)
    {
        if (id is null)
        {
            return "hold takes an entity, such as hold #12.0.";
        }

        if (LinkLines.Find(world, id) is not { } entity)
        {
            return LinkLines.NoEntity(id);
        }

        world.Add(entity, new Held());
        return null;
    }

    /// <summary>
    /// Does <c>release #12.0</c>, or one with a speed such as <c>release #12.0 {"velocity":[3,4,0]}</c>. Returns why
    /// not, or null.
    /// </summary>
    public string? Release(string request)
    {
        string[] words = request.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length < 2)
        {
            return "release takes an entity, and a speed if it's to have one, such as release #12.0 {\"velocity\":[3,4,0],\"spin\":[0,2,0]}.";
        }

        if (LinkLines.Find(world, words[1]) is not { } entity)
        {
            return LinkLines.NoEntity(words[1]);
        }

        if (!world.Has<Held>(entity))
        {
            return $"{words[1]} isn't held.";
        }

        var held = new Held(LetGo: true);
        if (words.Length == 3 && !TryRead(words[2], ref held, out string? problem))
        {
            return problem;
        }

        world.Add(entity, held);
        return null;
    }

    /// <summary>Lets go of all that's still held, with no speed, as the program that held it is gone.</summary>
    public void ReleaseAll()
    {
        foreach (var row in world.Query<Held>())
        {
            if (!row.First.LetGo)
            {
                row.First = new Held(LetGo: true);
            }
        }
    }

    private static bool TryRead(string text, ref Held held, [NotNullWhen(false)] out string? problem)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                problem = "release takes the speed as an object, such as {\"velocity\":[3,4,0],\"spin\":[0,2,0]}.";
                return false;
            }

            foreach (var field in json.RootElement.EnumerateObject())
            {
                if (field.Name is not ("velocity" or "spin"))
                {
                    problem = $"release has no {field.Name}. There is velocity and spin.";
                    return false;
                }

                if (Numbers(field.Value) is not { } numbers)
                {
                    problem = $"{field.Name} must be a list of 3 numbers.";
                    return false;
                }

                held = field.Name == "spin" ? held with { Spin = numbers } : held with { Velocity = numbers };
            }
        }
        catch (JsonException wrong)
        {
            problem = $"this is not valid JSON: {JsonProblemLog.Plain(wrong.Message)}";
            return false;
        }

        problem = null;
        return true;
    }

    private static Vector3? Numbers(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != 3)
        {
            return null;
        }

        var numbers = Vector3.Zero;
        for (int i = 0; i < 3; i++)
        {
            if (list[i].ValueKind != JsonValueKind.Number || !list[i].TryGetSingle(out float number) || !float.IsFinite(number))
            {
                return null;
            }

            numbers[i] = number;
        }

        return numbers;
    }
}
