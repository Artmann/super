using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>How Super reads its JSON content: names in camelCase, comments allowed, and assets by the name they're cooked under.</summary>
internal static class ContentJson
{
    /// <summary>The text of a JSON file, as UTF-8 with no byte order mark.</summary>
    public static ReadOnlyMemory<byte> Read(IContentFiles files, string path)
    {
        byte[] bytes = files.Read(path);
        bool marked = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return marked ? bytes.AsMemory(3) : bytes;
    }

    /// <summary>What reads the records of <paramref name="content"/>, whose assets their fields name.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Catalogs are the game's own record types, read by reflection. Super.targets roots the game's assembly for the web, so the trimmer keeps them.")]
    public static JsonSerializerOptions Options(Content content)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new NamedConverter<ModelRef>(content.Model, model => AssetNames.Of(model, content)));
        options.Converters.Add(new NamedConverter<Rig>(content.Rig, rig => rig.Model is { } model ? AssetNames.Of(model, content) : null));
        options.Converters.Add(new NamedConverter<SoundRef>(name => content.Sounds.Sound(name), sound => content.Sounds.NameOf(sound)));
        options.Converters.Add(new NamedConverter<AmbienceRef>(name => content.Sounds.Ambience(name), ambience => content.Sounds.NameOf(ambience)));
        options.Converters.Add(new NamedConverter<TextureRef>(name => content.Texture(name), texture => AssetNames.Of(texture, content)));
        options.Converters.Add(new RefConverterFactory());
        options.Converters.Add(new Vector2Converter());
        options.Converters.Add(new Vector3Converter());
        options.MakeReadOnly();
        return options;
    }

    /// <summary>Stops a type that can't be loaded before any file is read. This is a mistake in code, not data.</summary>
    public static void RequireId(Type type, JsonSerializerOptions options)
    {
        if (!options.GetTypeInfo(type).Properties.Any(property => property.Name == "id" && property.PropertyType == typeof(string)))
        {
            throw new InvalidOperationException($"{type.Name} can't be loaded with LoadAll, because it has no string Id.");
        }
    }

    private sealed class RefConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Ref<>);

        public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter?)Activator.CreateInstance(typeof(RefConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]));
    }

    private sealed class RefConverter<T> : JsonConverter<Ref<T>>
        where T : notnull
    {
        public override Ref<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, Ref<T> value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Id);
    }

    /// <summary>Fills <paramref name="parts"/> from a list of just as many numbers. Anything else is <paramref name="wrong"/>.</summary>
    internal static void ReadNumbers(ref Utf8JsonReader reader, scoped Span<float> parts, string wrong)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException(wrong);
        }

        int count = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number || count == parts.Length)
            {
                throw new JsonException(wrong);
            }

            parts[count++] = reader.GetSingle();
        }

        if (count != parts.Length)
        {
            throw new JsonException(wrong);
        }
    }

    /// <summary>Reads a <see cref="Vector2"/> as a list of two numbers, such as <c>[1, 2.5]</c>.</summary>
    private sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            Span<float> parts = stackalloc float[2];
            ReadNumbers(ref reader, parts, "A flat vector must be a list of two numbers.");
            return new Vector2(parts[0], parts[1]);
        }

        public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteEndArray();
        }
    }

    /// <summary>Reads a <see cref="Vector3"/> as a list of three numbers, such as <c>[1, 0, 2.5]</c>.</summary>
    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            Span<float> parts = stackalloc float[3];
            ReadNumbers(ref reader, parts, "A vector must be a list of three numbers.");
            return new Vector3(parts[0], parts[1], parts[2]);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z);
            writer.WriteEndArray();
        }
    }

    /// <summary>
    /// Reads an asset as the name it's cooked under, through the content's own method for it, so naming it again gives
    /// the same one. It writes that name back.
    /// </summary>
    private sealed class NamedConverter<T>(Func<string, T> named, Func<T, string?> name) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => named(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(name(value) ?? throw new JsonException("was made in code, and a file can only name what was cooked"));
    }
}
