using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// How the link writes the components of a running game: as a scene file writes them where one can, with entities by the
/// link's own name for them and assets by the name they're cooked under. It writes off the game's thread, from copies of
/// the components, so it never goes into an object that a component only refers to: the game may be changing that.
/// </summary>
internal static class LinkValues
{
    private static readonly HashSet<string> OwnAssemblies = ["Super", "Super.Physics"];

    /// <summary>What a component is called on the link: what a scene file calls it. Null for one the engine keeps for itself.</summary>
    public static string? NameOf(Type component)
    {
        if (!component.IsVisible && OwnAssemblies.Contains(component.Assembly.GetName().Name!))
        {
            return null;
        }

        string name = JsonNamingPolicy.CamelCase.ConvertName(component.Name.Split('`')[0]);
        return component.IsGenericType
            ? $"{name}<{string.Join(',', component.GetGenericArguments().Select(NameOf))}>"
            : name;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
    public static JsonSerializerOptions Options(Content content)
    {
        var options = new JsonSerializerOptions(ContentJson.Options(content))
        {
            IncludeFields = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new LiveResolver(),
        };

        // These go before the ones that read content, some of which can't write.
        JsonConverter[] converters =
        [
            new TextConverter<Entity>(LinkLines.Id),
            new TextConverter<ModelRef>(model => NameOf(model, content)),
            new TextConverter<TextureRef>(texture => AssetNames.Of(texture, content) ?? $"<texture {texture.Index}>"),
            new TextConverter<SoundRef>(sound => content.Sounds.NameOf(sound) ?? $"<sound {sound.Index}>"),
            new TextConverter<AmbienceRef>(ambience => content.Sounds.NameOf(ambience) ?? $"<ambience {ambience.Index}>"),
            new NumbersConverter<Vector2>(2, static (value, i) => value[i]),
            new NumbersConverter<Vector3>(3, static (value, i) => value[i]),
            new NumbersConverter<Vector4>(4, static (value, i) => value[i]),
            new NumbersConverter<Quaternion>(4, static (value, i) => value[i]),
            new ScaleInFileConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
            new ReferenceConverterFactory(),
        ];
        for (int i = 0; i < converters.Length; i++)
        {
            options.Converters.Insert(i, converters[i]);
        }

        options.MakeReadOnly();
        return new JsonSerializerOptions(options).WithForms(content.Data.Scenes.Components.Types, options);
    }

    /// <summary>
    /// Adds what writes the components that a file has in another form than code, such as a body, so that a program is
    /// shown the fields it can set. A transform is left to <see cref="LinkComponent{T}"/>, as there can be many.
    /// </summary>
    /// <param name="plain">What writes one that no file can have.</param>
    [UnconditionalSuppressMessage("Trimming", "IL2055",
        Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
    private static JsonSerializerOptions WithForms(this JsonSerializerOptions options, SceneComponentTypes types, JsonSerializerOptions plain)
    {
        foreach (var type in types.All.Where(type => type.Written != type.Type && type.Type != typeof(Transform)))
        {
            options.Converters.Insert(0, (JsonConverter)Activator.CreateInstance(typeof(FormConverter<>).MakeGenericType(type.Type), SceneWriter.FormOf(type), plain)!);
        }

        options.MakeReadOnly();
        return options;
    }

    private static string NameOf(ModelRef model, Content content) => model.IsBuiltIn
        ? model.Index == 0 ? "cube" : Shapes.BuiltInNames[-model.Index - 1]
        : AssetNames.Of(model, content) ?? $"<model {model.Index}>";

    private static NotSupportedException OnlyWrites() => new("The link only writes values.");

    /// <summary>
    /// Describes a struct by what it holds. What it works out from that, such as a matrix from a position, is left out,
    /// unless that's all it shows.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
    private sealed class LiveResolver : DefaultJsonTypeInfoResolver
    {
        public override JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            var info = base.GetTypeInfo(type, options);
            if (info.Kind != JsonTypeInfoKind.Object)
            {
                return info;
            }

            var worked = info.Properties.Where(property => property.Set is null && property.AttributeProvider is PropertyInfo from && !KeptValues.IsKept(from)).ToArray();
            if (worked.Length < info.Properties.Count)
            {
                foreach (var property in worked)
                {
                    info.Properties.Remove(property);
                }
            }

            foreach (var property in info.Properties.Where(property => FieldHints.Of(property).IsInDegrees))
            {
                property.CustomConverter = new DegreesConverter();
            }

            return info;
        }
    }

    /// <summary>Writes a value as a text, such as an asset by its name.</summary>
    private sealed class TextConverter<T>(Func<T, string> text) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw OnlyWrites();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(text(value));
    }

    /// <summary>Writes a value as a list of its numbers. One that isn't a number any more, which a bug can make, is a text.</summary>
    private sealed class NumbersConverter<T>(int count, Func<T, int, float> number) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw OnlyWrites();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            for (int i = 0; i < count; i++)
            {
                float part = number(value, i);
                if (float.IsFinite(part))
                {
                    writer.WriteNumberValue(part);
                }
                else
                {
                    writer.WriteStringValue(part.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            writer.WriteEndArray();
        }
    }

    /// <summary>Writes a component as the fields a file has for it, but for those that mean nothing with the others as they are.</summary>
    private sealed class FormConverter<T>(IWrittenComponent form, JsonSerializerOptions plain) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw OnlyWrites();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (form.From(value!) is not { } written)
            {
                JsonSerializer.Serialize(writer, value, plain.GetTypeInfo(typeof(T)));
                return;
            }

            var info = plain.GetTypeInfo(written.GetType());
            var fields = JsonSerializer.SerializeToNode(written, info)!.AsObject();
            foreach (var property in info.Properties)
            {
                if (FieldCondition.Of(property, info, plain) is { } when && !when.Values.Any(value => JsonNode.DeepEquals(value, fields[when.Field])))
                {
                    fields.Remove(property.Name);
                }
            }

            fields.WriteTo(writer);
        }
    }

    /// <summary>Takes every object that isn't a text, which are the ones a copy of a component shares with the game.</summary>
    private sealed class ReferenceConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => !typeToConvert.IsValueType && typeToConvert != typeof(string);

        [UnconditionalSuppressMessage("Trimming", "IL2055",
            Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
        public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter?)Activator.CreateInstance(typeof(ReferenceConverter<>).MakeGenericType(typeToConvert));
    }

    /// <summary>Writes a catalog's record as its ID, and any other object as just what it is.</summary>
    private sealed class ReferenceConverter<T> : JsonConverter<T>
        where T : class
    {
        private static readonly ConcurrentDictionary<Type, PropertyInfo?> Ids = new();

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw OnlyWrites();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var type = value.GetType();
            writer.WriteStringValue(Ids.GetOrAdd(type, IdOf)?.GetValue(value) as string ?? $"<{type.Name.Split('`')[0]}>");
        }

        [UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
        private static PropertyInfo? IdOf(Type type) =>
            type.GetProperty("Id", BindingFlags.Instance | BindingFlags.Public, null, typeof(string), [], null);
    }
}
