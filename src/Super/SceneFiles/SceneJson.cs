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
    /// <param name="from">Where what a file names is found: materials, effects, skies, colour tables, textures and shaders.</param>
    /// <param name="path">
    /// The path of an entity, asked as a component that names one is written. Null for an entity that has none, and left
    /// out where only defaults are written, which are no entity.
    /// </param>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
    public static JsonSerializerOptions Options(JsonSerializerOptions content, Func<string, Entity> entity, Content from, Func<Entity, string?>? path = null)
    {
        var options = new JsonSerializerOptions(content) { IncludeFields = true, TypeInfoResolver = new ComponentResolver() };
        options.Converters.Add(new EntityConverter(entity, path));
        options.Converters.Add(new ScaleInFileConverter());

        // What a scene file writes its own way and a catalog doesn't, so these are only here.
        options.Converters.Add(new QuaternionInFile());
        options.Converters.Add(new Vector4InFile());
        options.Converters.Add(new MatrixInFile());
        options.Converters.Add(new NamedInFile<Surface>(from.NamedInFiles, from.Surface, "surface", "A surface must be the name of a material, such as \"materials/brick\"."));
        options.Converters.Add(new NamedInFile<ParticleEffect>(from.NamedInFiles, from.Effect, "effect", "A particle effect must be the name of its file, such as \"effects/sparkle.json\"."));
        options.Converters.Add(new NamedInFile<SkyImage>(from.NamedInFiles, from.Sky, "sky", "A sky's picture must be the name of its file, such as \"skies/meadow.hdr\"."));
        options.Converters.Add(new NamedInFile<ColorLut>(from.NamedInFiles, from.Lut, "lut", "A colour table must be the name of its file, such as \"grades/dusk.cube\"."));
        options.Converters.Add(new NamedInFile<TextureHandle>(from.NamedInFiles, name => from.Texture(name), "texture", "A picture must be the name of its file, such as \"textures/paper.png\"."));
        options.Converters.Add(new NamedInFile<ShaderRef>(from.NamedInFiles, from.Shader, "shader", "A shader must be its name, such as \"terrain\"."));
        // Content makes its models after its data, so they're asked for only when a file names one.
        options.Converters.Add(new NamedInFile<ModelCollision>(from.NamedInFiles, name => from.Models.Collision(name), "modelRef", "A model's collision must be the name of the model, such as \"props/stairs.glb\"."));
        options.Converters.Add(new PictureInFile(from));
        options.Converters.Add(new MeshesInFile());
        options.Converters.Add(new RigInFile());
        options.MakeReadOnly();
        return options;
    }

    private sealed class EntityConverter(Func<string, Entity> entity, Func<Entity, string?>? path) : JsonConverter<Entity>
    {
        public override Entity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => entity(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, Entity value, JsonSerializerOptions options)
        {
            if (path is null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStringValue(path(value) ?? throw new JsonException("names an entity that's gone"));
        }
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
            typeof(LensDirt), typeof(LightCookie), typeof(TextureArrayRef), typeof(Animator),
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

/// <summary>
/// Reads an angle in degrees into a field in radians, and writes it back in degrees. One that isn't a number is written
/// as a text where the options name such numbers, and can't be written otherwise.
/// </summary>
internal sealed class DegreesConverter : JsonConverter<float>
{
    public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        float.DegreesToRadians(reader.GetSingle());

    public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
    {
        if (!float.IsFinite(value) && options.NumberHandling.HasFlag(JsonNumberHandling.AllowNamedFloatingPointLiterals))
        {
            writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        writer.WriteNumberValue(MathF.Round(float.RadiansToDegrees(value), 3));
    }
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

    public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
    {
        // A turn that was never set is all zeros, which is no turn.
        var degrees = value == default ? default : TransformInFile.Of(new Transform(default, value, Vector3.One)).Rotation;
        JsonSerializer.Serialize(writer, degrees, (JsonTypeInfo<Vector3>)options.GetTypeInfo(typeof(Vector3)));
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

    /// <summary>One that was never set is written as no move at all. One that skews has no way to be written.</summary>
    public override void Write(Utf8JsonWriter writer, Matrix4x4 value, JsonSerializerOptions options)
    {
        if (value == default)
        {
            writer.WriteStartObject();
            writer.WriteEndObject();
            return;
        }

        if (!Matrix4x4.Decompose(value, out var scale, out var rotation, out var position))
        {
            throw new JsonException("is a matrix that isn't a position, a rotation and a scale");
        }

        var placed = TransformInFile.Of(new Transform(position, rotation, scale));
        JsonSerializer.Serialize(writer, placed, (JsonTypeInfo<TransformInFile>)options.GetTypeInfo(typeof(TransformInFile)));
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

/// <summary>
/// Reads what content hands out by name as that name: a material, a particle effect, a sky, a colour table, a picture
/// or a shader. A name content doesn't have is content's own mistake to report.
/// </summary>
/// <param name="names">The name each one was read by, kept so it can be written back. See <see cref="Content.NamedInFiles"/>.</param>
/// <param name="named">What the name stands for, as <see cref="Content"/> gives it.</param>
/// <param name="kind">What the schema calls it, so an editor can list the files.</param>
/// <param name="mistake">What to say when the file holds something other than a name.</param>
internal sealed class NamedInFile<T>(System.Collections.Concurrent.ConcurrentDictionary<object, string> names, Func<string, T> named, string kind, string mistake)
    : JsonConverter<T>, IFileForm
    where T : notnull
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(mistake);
        }

        string name = reader.GetString()!;
        var value = named(name);
        names[value] = name;
        return value;
    }

    /// <summary>The name it was read by. A default, which the schema has, has none, and one made in code can't be written.</summary>
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        if (names.TryGetValue(value, out string? name))
        {
            writer.WriteStringValue(name);
        }
        else if (EqualityComparer<T>.Default.Equals(value, default))
        {
            writer.WriteNullValue();
        }
        else
        {
            throw new JsonException("was made in code, and a file can only name what a file named");
        }
    }

    public JsonObject Schema() => new() { ["type"] = "string", [ContentSchema.HintsKey] = new JsonObject { ["kind"] = kind } };
}

/// <summary>Reads a <see cref="CameraPicture"/> as its size, <c>[256, 256]</c>, and makes one that big.</summary>
internal sealed class PictureInFile(Content content) : JsonConverter<CameraPicture>, IFileForm
{
    public override CameraPicture Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        Span<float> size = stackalloc float[2];
        ContentJson.ReadNumbers(ref reader, size, "A picture must be its width and height in pixels, such as [256, 256].");
        return size[0] >= 1f && size[1] >= 1f && size[0] % 1f == 0f && size[1] % 1f == 0f
            ? content.Picture((int)size[0], (int)size[1])
            : throw new JsonException("A picture's width and height must be whole numbers of pixels, 1 or more.");
    }

    /// <summary>Its size, which reads as a new picture that big. A default, which the schema has, is no picture.</summary>
    public override void Write(Utf8JsonWriter writer, CameraPicture value, JsonSerializerOptions options)
    {
        if (value.Image is not { } image)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        writer.WriteNumberValue(image.Width);
        writer.WriteNumberValue(image.Height);
        writer.WriteEndArray();
    }

    public JsonObject Schema() => ContentSchema.Numbers(2, "array");
}

/// <summary>
/// Reads a <see cref="MeshMask"/> as the names of the meshes to draw. The mask needs its model, which the converter
/// can't see, so it only holds the names until <see cref="SceneComponents.Make(SceneComponentType, JsonObject)"/>
/// has the whole <see cref="Model"/>.
/// </summary>
internal sealed class MeshesInFile : JsonConverter<MeshMask>, IFileForm
{
    private const string Mistake = "A model's meshes must be a list of names, such as [\"body\", \"tail\"].";

    public override MeshMask Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException(Mistake);
        }

        var names = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            names.Add(reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException(Mistake));
        }

        return new MeshMask([.. names]);
    }

    /// <summary>The names a file gave it. Once it's made for its model the names are gone, as they are for one made in code.</summary>
    public override void Write(Utf8JsonWriter writer, MeshMask value, JsonSerializerOptions options)
    {
        // ponytail: a mask a file wrote can't be written back once its model is known. Keep the names on the mask if capture needs them.
        var names = value.Names ?? throw new JsonException("can't be written in a scene file once it's made for its model");
        writer.WriteStartArray();
        foreach (string name in names)
        {
            writer.WriteStringValue(name);
        }

        writer.WriteEndArray();
    }

    public JsonObject Schema() => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["minItems"] = 1 };
}
