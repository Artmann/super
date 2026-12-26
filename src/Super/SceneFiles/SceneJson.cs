using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Rendition;

namespace Super;

/// <summary>
/// Reads the components of scene files. It reads them as catalogs are read, but for what components need and records
/// don't: public fields, a struct's constructor with its defaults, angles in degrees, and entities by their path.
/// </summary>
internal static class SceneJson
{
    /// <param name="content">How catalogs are read.</param>
    /// <param name="entity">The entity at a path, asked as a component that names one is read.</param>
    /// <param name="surface">The cooked material of a name, as <see cref="Content.Surface"/> gives it.</param>
    /// <param name="effect">The particle effect a file of that name holds, as <see cref="Content.Effect"/> gives it.</param>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
    public static JsonSerializerOptions Options(JsonSerializerOptions content, Func<string, Entity> entity, Func<string, Surface> surface, Func<string, ParticleEffect> effect)
    {
        var options = new JsonSerializerOptions(content) { IncludeFields = true, TypeInfoResolver = new ComponentResolver() };
        options.Converters.Add(new EntityConverter(entity));
        options.Converters.Add(new ScaleInFileConverter());

        // What a scene file writes its own way and a catalog doesn't, so these are only here.
        options.Converters.Add(new QuaternionInFile());
        options.Converters.Add(new Vector4InFile());
        options.Converters.Add(new MatrixInFile());
        options.Converters.Add(new SurfaceInFile(surface));
        options.Converters.Add(new EffectInFile(effect));
        options.MakeReadOnly();
        return options;
    }

    private sealed class EntityConverter(Func<string, Entity> entity) : JsonConverter<Entity>
    {
        public override Entity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => entity(reader.GetString()!);

        /// <summary>Only a default is ever written, into the schema, and that is no entity.</summary>
        public override void Write(Utf8JsonWriter writer, Entity value, JsonSerializerOptions options) => writer.WriteNullValue();
    }

    /// <summary>
    /// Describes structs by the constructor their fields are written in, as .NET does for classes. Left to itself, .NET
    /// makes a struct with everything at zero and passes over what the constructor's parameters say.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
    private sealed class ComponentResolver : DefaultJsonTypeInfoResolver
    {
        private static readonly MethodInfo Making = typeof(ComponentResolver).GetMethod(nameof(Made), BindingFlags.Static | BindingFlags.NonPublic)!;

        /// <summary>What a file has no way to write: what code hands out, and maths no file has needed.</summary>
        private static readonly HashSet<Type> OnlyInCode =
        [
            typeof(TextureHandle), typeof(ColorLut), typeof(SkyImage), typeof(LightCookie), typeof(MeshMask),
            typeof(ShaderRef), typeof(TextureArrayRef), typeof(Animator),
        ];

        [UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
        [UnconditionalSuppressMessage("Trimming", "IL2060",
            Justification = "Made asks for a struct, and a struct always has the parameterless constructor the trimmer wants kept.")]
        [UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
        public override JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            var info = base.GetTypeInfo(type, options);
            if (info.Kind != JsonTypeInfoKind.Object || !type.IsValueType || Nullable.GetUnderlyingType(type) is not null)
            {
                return info;
            }

            if (Constructor(type, info) is { } constructor)
            {
                info = (JsonTypeInfo)Making.MakeGenericMethod(type)
                    .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [info, constructor, options], CultureInfo.InvariantCulture)!;
            }

            foreach (var property in info.Properties.ToArray())
            {
                if (IsOnlyInCode(property.PropertyType))
                {
                    RequireDefault(property, property.IsRequired);
                    info.Properties.Remove(property);
                }
                else if (FieldHints.Of(property).IsInDegrees)
                {
                    property.CustomConverter = new DegreesConverter();
                }
            }

            return info;
        }

        /// <summary>
        /// The constructor that takes a struct's fields, as a record struct's does, or null to start from the one with no
        /// parameters: when the struct says how it is with nothing given, and the other would need something.
        /// </summary>
        [UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
        private static ConstructorInfo? Constructor(Type type, JsonTypeInfo info)
        {
            var constructors = type.GetConstructors();
            var taking = constructors.Where(constructor => constructor.GetParameters() is { Length: > 0 } parameters
                && parameters.All(parameter => PropertyOf(parameter, info) is not null)).ToArray();
            bool standsAlone = constructors.Any(constructor => constructor.GetParameters().Length == 0);
            return taking is [var only] && (!standsAlone || only.GetParameters().All(CanLeaveOut)) ? only : null;
        }

        private static JsonPropertyInfo? PropertyOf(ParameterInfo parameter, JsonTypeInfo info) =>
            info.Properties.FirstOrDefault(property => property.PropertyType == parameter.ParameterType
                && property.AttributeProvider is MemberInfo member && string.Equals(member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));

        private static bool CanLeaveOut(ParameterInfo parameter) => parameter.IsOptional || parameter.IsDefined(typeof(OptionalInFilesAttribute));

        private static bool IsOnlyInCode(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return OnlyInCode.Contains(type) || typeof(Delegate).IsAssignableFrom(type);
        }

        /// <summary>Stops a component no file could write. This is a mistake in code, not data.</summary>
        private static void RequireDefault(JsonPropertyInfo property, bool isRequired)
        {
            if (isRequired)
            {
                var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                throw new InvalidOperationException(
                    $"{property.DeclaringType.Name}.{property.Name} is a {type.Name}, which a scene file can't write. Give it a default, or leave the component to code.");
            }
        }

        /// <summary>A struct made by its constructor, with the fields the constructor doesn't take set after.</summary>
        private static JsonTypeInfo Made<T>(JsonTypeInfo known, ConstructorInfo constructor, JsonSerializerOptions options)
            where T : struct
        {
            var parameters = constructor.GetParameters();
            foreach (var parameter in parameters.Where(parameter => IsOnlyInCode(parameter.ParameterType)))
            {
                RequireDefault(PropertyOf(parameter, known)!, !CanLeaveOut(parameter));
            }

            // What isn't in files isn't asked for either, and is left at nothing.
            var written = parameters.Where(parameter => !IsOnlyInCode(parameter.ParameterType)).ToArray();
            var info = JsonMetadataServices.CreateObjectInfo(options, new JsonObjectInfoValues<T>
            {
                ObjectWithParameterizedConstructorCreator = given =>
                {
                    object?[] arguments = new object?[parameters.Length];
                    for (int i = 0; i < written.Length; i++)
                    {
                        arguments[written[i].Position] = given[i];
                    }

                    return (T)constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, CultureInfo.InvariantCulture);
                },
                ConstructorParameterMetadataInitializer = () =>
                    [.. written.Select((parameter, index) => Asked(parameter, index, PropertyOf(parameter, known)!))],
                PropertyMetadataInitializer = _ => [],
            });

            foreach (var property in known.Properties)
            {
                bool taken = parameters.Any(parameter => PropertyOf(parameter, known) == property);
                if (taken || property.Set is not null)
                {
                    info.Properties.Add(Copy(property, info));
                }
            }

            return info;
        }

        /// <summary>What .NET asks to know of a constructor's parameter that a file writes.</summary>
        private static JsonParameterInfoValues Asked(ParameterInfo parameter, int position, JsonPropertyInfo property) => new()
        {
            Name = property.Name,
            ParameterType = parameter.ParameterType,
            Position = position,
            HasDefaultValue = CanLeaveOut(parameter),
            DefaultValue = DefaultOf(parameter),
            IsNullable = property.IsSetNullable,
        };

        private static JsonPropertyInfo Copy(JsonPropertyInfo property, JsonTypeInfo info)
        {
            var copy = info.CreateJsonPropertyInfo(property.PropertyType, property.Name);
            copy.Get = property.Get;
            copy.Set = property.Set;
            copy.AttributeProvider = property.AttributeProvider;
            copy.IsRequired = property.IsRequired;
            copy.IsGetNullable = property.IsGetNullable;
            copy.IsSetNullable = property.IsSetNullable;
            copy.CustomConverter = property.CustomConverter;
            return copy;
        }

        [UnconditionalSuppressMessage("Trimming", "IL2072",
            Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
        private static object? DefaultOf(ParameterInfo parameter)
        {
            if (parameter.HasDefaultValue && parameter.DefaultValue is { } value)
            {
                // The default of an enum that may be null comes as its number.
                var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
                return type.IsEnum ? Enum.ToObject(type, value) : value;
            }

            bool isNullable = !parameter.ParameterType.IsValueType || Nullable.GetUnderlyingType(parameter.ParameterType) is not null;
            return isNullable ? null : RuntimeHelpers.GetUninitializedObject(parameter.ParameterType);
        }
    }
}

/// <summary>Reads an angle in degrees into a field in radians.</summary>
internal sealed class DegreesConverter : JsonConverter<float>
{
    public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        float.DegreesToRadians(reader.GetSingle());

    public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
        throw new NotSupportedException("Content is only read.");
}

/// <summary>A converter of the scene reader's own, which says what a file holds for its type, for the schema.</summary>
internal interface IFileForm
{
    JsonObject Schema();
}

/// <summary>Reads a turn as a transform's rotation is written: degrees round x, y and z.</summary>
internal sealed class QuaternionInFile : JsonConverter<Quaternion>, IFileForm
{
    public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TransformInFile.Turned(JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<Vector3>)options.GetTypeInfo(typeof(Vector3))));

    // ponytail: only a default is ever written, into the schema, and it's shown as no turn. Work the angles out if a
    // component ever defaults to a real one.
    public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(0);
        writer.WriteNumberValue(0);
        writer.WriteNumberValue(0);
        writer.WriteEndArray();
    }

    public JsonObject Schema()
    {
        var schema = ContentSchema.Numbers(3, "array");
        schema[ContentSchema.HintsKey] = new JsonObject { ["unit"] = "°" };
        return schema;
    }
}

/// <summary>Reads a <see cref="Vector4"/> as a list of four numbers.</summary>
internal sealed class Vector4InFile : JsonConverter<Vector4>, IFileForm
{
    public override Vector4 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        Span<float> parts = stackalloc float[4];
        ContentJson.ReadNumbers(ref reader, parts, "A vector of four must be a list of four numbers.");
        return new Vector4(parts[0], parts[1], parts[2], parts[3]);
    }

    public override void Write(Utf8JsonWriter writer, Vector4 value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteNumberValue(value.W);
        writer.WriteEndArray();
    }

    public JsonObject Schema() => ContentSchema.Numbers(4, "array");
}

/// <summary>Reads a matrix as a transform is written: a position, a rotation in degrees and a scale, each left out or not.</summary>
internal sealed class MatrixInFile : JsonConverter<Matrix4x4>, IFileForm
{
    public override Matrix4x4 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var placed = JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<TransformInFile>)options.GetTypeInfo(typeof(TransformInFile)));
        return ((Transform)placed.ToComponent()).Matrix;
    }

    // ponytail: only a default is ever written, into the schema, and it's shown as no move at all.
    public override void Write(Utf8JsonWriter writer, Matrix4x4 value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteEndObject();
    }

    public JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["position"] = ContentSchema.Numbers(3, "array"),
            ["rotation"] = new QuaternionInFile().Schema(),
            ["scale"] = ContentSchema.Numbers(3, new JsonArray("number", "array")),
        },
        ["additionalProperties"] = false,
    };
}

/// <summary>Reads a <see cref="Surface"/> as the name of a cooked material, as <see cref="Content.Surface"/> takes it.</summary>
internal sealed class SurfaceInFile(Func<string, Surface> named) : JsonConverter<Surface>, IFileForm
{
    public override Surface Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? named(reader.GetString()!)
            : throw new JsonException("A surface must be the name of a material, such as \"materials/brick\".");

    /// <summary>Only a default is ever written, into the schema, and a default surface has no name.</summary>
    public override void Write(Utf8JsonWriter writer, Surface value, JsonSerializerOptions options) => writer.WriteNullValue();

    public JsonObject Schema() => new() { ["type"] = "string", [ContentSchema.HintsKey] = new JsonObject { ["kind"] = "surface" } };
}

/// <summary>Reads a <see cref="ParticleEffect"/> as the name of the file it's written in, as <see cref="Content.Effect"/> takes it.</summary>
internal sealed class EffectInFile(Func<string, ParticleEffect> named) : JsonConverter<ParticleEffect>, IFileForm
{
    public override ParticleEffect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? named(reader.GetString()!)
            : throw new JsonException("A particle effect must be the name of its file, such as \"effects/sparkle.json\".");

    /// <summary>Only a default is ever written, into the schema, and an effect made in code has no name.</summary>
    public override void Write(Utf8JsonWriter writer, ParticleEffect value, JsonSerializerOptions options) => writer.WriteNullValue();

    public JsonObject Schema() => new() { ["type"] = "string", [ContentSchema.HintsKey] = new JsonObject { ["kind"] = "effect" } };
}
