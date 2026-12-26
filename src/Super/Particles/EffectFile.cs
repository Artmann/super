using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>
/// Reads a particle effect from a file, so it can be changed without building the game:
/// <code>
/// { "emitters": [ { "count": 8, "lifetime": 1, "fromDisc": 0.05, "velocity": [0, 0.12, 0], "fade": [0.1, 0.6] } ] }
/// </code>
/// An emitter has a <c>count</c> and a <c>lifetime</c>, and can have a <c>lifetimeSpread</c>, a <c>delay</c> and an
/// <c>offset</c>. Every other key is one of <see cref="ParticleEmitter"/>'s methods in camelCase, applied in the order
/// written, and its value is the method's first argument, or a list of its arguments.
/// </summary>
internal static class EffectFile
{
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static readonly string[] Own = ["count", "lifetime", "lifetimeSpread", "delay", "offset"];

    /// <summary>Every method that gives an emitter back, by its name in a file.</summary>
    private static readonly ILookup<string, MethodInfo> Builders = Found().ToLookup(method => JsonNamingPolicy.CamelCase.ConvertName(method.Name), StringComparer.Ordinal);

    /// <summary>The keys an emitter in a file can have besides its own five.</summary>
    internal static IEnumerable<string> Keys => Builders.Select(overloads => overloads.Key).Order(StringComparer.Ordinal);

    /// <param name="name">The file's name, for the messages.</param>
    public static ParticleEffect Read(string name, byte[] json, JsonSerializerOptions options)
    {
        var emitters = Emitters(name, json);
        var problems = new List<string>();
        var effect = new ParticleEffect();
        for (int i = 0; i < emitters.Count; i++)
        {
            string place = $"{name}: emitters[{i}]";
            try
            {
                if (emitters[i] is not JsonObject written)
                {
                    throw new ArgumentException("An emitter is written as { \"count\": ..., \"lifetime\": ... }.");
                }

                var emitter = new ParticleEmitter(Needed<int>(written, "count", options), Needed<float>(written, "lifetime", options), Or(written, "lifetimeSpread", 0.3f, options));
                foreach (var (key, value) in written)
                {
                    if (!Own.Contains(key))
                    {
                        place = $"{name}: emitters[{i}].{key}";
                        emitter = Applied(emitter, key, value, options);
                    }
                }

                place = $"{name}: emitters[{i}]";
                effect = effect.Add(emitter, Or(written, "delay", 0f, options), Or(written, "offset", Vector3.Zero, options));
            }
            catch (Exception wrong) when (wrong is ArgumentException or JsonException or InvalidOperationException or NotSupportedException)
            {
                problems.Add($"{place}: {wrong.Message}");
            }
        }

        return problems.Count == 0 ? effect : throw new ContentException(problems);
    }

    /// <summary>The list of emitters a file holds, which is all it may hold.</summary>
    private static JsonArray Emitters(string name, byte[] json)
    {
        // Content has already read every data file as JSON, so a file that isn't never gets here.
        var root = JsonNode.Parse(json, documentOptions: Lenient);
        return root is JsonObject { Count: 1 } file && file["emitters"] is JsonArray emitters
            ? emitters
            : throw new ContentException([$"{name}: An effect is written as {{ \"emitters\": [ ... ] }}."]);
    }

    private static T Needed<T>(JsonObject written, string key, JsonSerializerOptions options) =>
        written.ContainsKey(key) ? As<T>(written[key], options) : throw new ArgumentException($"An emitter needs a {key}.");

    private static T Or<T>(JsonObject written, string key, T otherwise, JsonSerializerOptions options) =>
        written.ContainsKey(key) ? As<T>(written[key], options) : otherwise;

    private static T As<T>(JsonNode? value, JsonSerializerOptions options) => (T)Value(value, typeof(T), options)!;

    /// <summary>The emitter with the method a key names applied, by the first overload the value fits.</summary>
    private static ParticleEmitter Applied(ParticleEmitter emitter, string key, JsonNode? value, JsonSerializerOptions options)
    {
        if (!Builders.Contains(key))
        {
            throw new ArgumentException($"An emitter has no {key}. It can have: {string.Join(", ", Own.Concat(Keys))}.");
        }

        foreach (var method in Builders[key])
        {
            // The emitter itself is the first parameter of an extension method, and a file never writes it.
            var asked = method.GetParameters().Skip(method.IsStatic ? 1 : 0).ToArray();
            if (Arguments(asked, [value], options) is { } one)
            {
                return Called(method, emitter, one);
            }

            if (value is JsonArray list && Arguments(asked, [.. list], options) is { } several)
            {
                return Called(method, emitter, several);
            }
        }

        string takes = string.Join(" or ", Builders[key].Select(method =>
            $"({string.Join(", ", method.GetParameters().Skip(method.IsStatic ? 1 : 0).Select(parameter => parameter.Name))})"));
        throw new ArgumentException($"{value?.ToJsonString() ?? "null"} doesn't fit. It takes {takes}: one value for the first, or a list of them in order.");
    }

    private static ParticleEmitter Called(MethodInfo method, ParticleEmitter emitter, object?[] arguments)
    {
        try
        {
            // What the file left out is Type.Missing, which this way of calling fills in with the parameter's default.
            object?[] all = method.IsStatic ? [emitter, .. arguments] : arguments;
            return (ParticleEmitter)method.Invoke(method.IsStatic ? null : emitter, BindingFlags.OptionalParamBinding, null, all, CultureInfo.InvariantCulture)!;
        }
        catch (TargetInvocationException wrong) when (wrong.InnerException is ArgumentException refused)
        {
            // The method's own check, such as a size below zero.
            throw new ArgumentException(refused.Message);
        }
    }

    /// <summary>The values as the parameters' types, with what's left out at its default, or null when they don't fit.</summary>
    private static object?[]? Arguments(ParameterInfo[] asked, JsonNode?[] values, JsonSerializerOptions options)
    {
        if (values.Length > asked.Length || asked.Skip(values.Length).Any(parameter => !parameter.HasDefaultValue))
        {
            return null;
        }

        object?[] arguments = new object?[asked.Length];
        for (int i = 0; i < asked.Length; i++)
        {
            if (i >= values.Length)
            {
                arguments[i] = Type.Missing;
                continue;
            }

            try
            {
                arguments[i] = Value(values[i], asked[i].ParameterType, options);
            }
            catch (Exception wrong) when (wrong is JsonException or InvalidOperationException or NotSupportedException or ContentException)
            {
                return null;
            }

            if (arguments[i] is null && Nullable.GetUnderlyingType(asked[i].ParameterType) is null)
            {
                return null;
            }
        }

        return arguments;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The types are numbers, vectors, enums and asset names, which the content's own converters read.")]
    private static object? Value(JsonNode? value, Type type, JsonSerializerOptions options) => value.Deserialize(type, options);

    /// <summary>
    /// The methods a file can call: those of an emitter, and the extension methods beside it, that give an emitter
    /// back and take only what a file can write. So one that takes a list of stops or another emitter is for code.
    /// </summary>
    private static IEnumerable<MethodInfo> Found()
    {
        MethodInfo[] all =
        [
            .. typeof(ParticleEmitter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            .. typeof(ParticleCollision).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleForces).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleLooks).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleMotion).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleSimulation).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleSpawning).GetMethods(BindingFlags.Public | BindingFlags.Static),
            .. typeof(ParticleSprites).GetMethods(BindingFlags.Public | BindingFlags.Static),
        ];
        return all.Where(method => method.ReturnType == typeof(ParticleEmitter)
            && (!method.IsStatic || method.GetParameters().FirstOrDefault()?.ParameterType == typeof(ParticleEmitter))
            && method.GetParameters().Skip(method.IsStatic ? 1 : 0).All(parameter => CanBeWritten(parameter.ParameterType)));
    }

    private static bool CanBeWritten(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(Vector3) || type == typeof(ModelRef);
    }
}

/// <summary>Reads particle effects that are written as files.</summary>
public static class ContentEffects
{
    /// <summary>
    /// A particle effect written as a file, such as <c>content.Effect("effects/step-dust.json")</c>: its emitters,
    /// each with a count, a lifetime and the methods of <see cref="ParticleEmitter"/> by name. Naming it again gives
    /// the same one. A name that isn't a data file, or a file with a mistake, stops here with a
    /// <see cref="ContentException"/>.
    /// </summary>
    public static ParticleEffect Effect(this Content content, string name)
    {
        ArgumentNullException.ThrowIfNull(content);
        var store = content.Store;
        if (store.TryNamed(name, out ParticleEffect known))
        {
            return known;
        }

        ContentNames.Require(store.Files, name, ContentKind.Data);
        var effect = EffectFile.Read(name, store.Files.Read(name), content.Data.Options);
        store.Remember(name, effect);
        return effect;
    }
}
