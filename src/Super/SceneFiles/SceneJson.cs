using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
    /// <param name="path">
    /// The path of an entity, asked as a component that names one is written. Null for an entity that has none, and left
    /// out where only defaults are written, which are no entity.
    /// </param>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
    public static JsonSerializerOptions Options(JsonSerializerOptions content, Func<string, Entity> entity, Func<Entity, string?>? path = null)
    {
        var options = new JsonSerializerOptions(content) { IncludeFields = true, TypeInfoResolver = new ComponentResolver() };
        options.Converters.Add(new EntityConverter(entity, path));
        options.Converters.Add(new ScaleInFileConverter());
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
            typeof(TextureHandle), typeof(ColorLut), typeof(LensDirt), typeof(SkyImage), typeof(LightCookie), typeof(MeshMask), typeof(Surface),
            typeof(ShaderRef), typeof(TextureArrayRef), typeof(Animator), typeof(Vector4), typeof(Quaternion), typeof(Matrix4x4),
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
