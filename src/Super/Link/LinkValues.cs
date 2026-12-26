using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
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
            new TextConverter<TextureRef>(texture => (ItemAt(texture.Index, content) as TextureItem)?.Name ?? $"<texture {texture.Index}>"),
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
        return options;
    }

    private static string NameOf(ModelRef model, Content content) => model.IsBuiltIn
        ? model.Index == 0 ? "cube" : Shapes.BuiltInNames[-model.Index - 1]
        : ItemAt(model.Index, content) as string ?? $"<model {model.Index}>";

    /// <summary>
    /// What an asset's ref names, read while the game goes on. That's safe, as the list only grows and a slot in it is
    /// only ever replaced whole.
    /// </summary>
    private static object? ItemAt(int index, Content content) => content.Store.Items.ElementAtOrDefault(index - 1);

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

            var worked = info.Properties.Where(property => property.Set is null && property.AttributeProvider is PropertyInfo from && !IsStored(from)).ToArray();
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

        /// <summary>Whether a property without a public setter holds its value itself, in the field the compiler makes for it.</summary>
        [UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
        private static bool IsStored(PropertyInfo property) =>
            property.DeclaringType?.GetField($"<{property.Name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) is not null;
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
