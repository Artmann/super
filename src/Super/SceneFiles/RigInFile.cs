using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Super;

/// <summary>
/// Reads a <see cref="CameraRig"/> as its <c>kind</c> and the properties code would set on it, in camelCase:
/// <c>{ "kind": "follow", "offset": [0, 5, 8], "lag": 0.2 }</c>. Angles are in degrees, as in the rest of a scene file.
/// </summary>
internal sealed class RigInFile : JsonConverter<CameraRig>, IFileForm
{
    private const string KindKey = "kind";

    private static readonly (string Kind, Func<CameraRig> Make, PropertyInfo[] Settable)[] Kinds =
    [
        Of<BoomCamera>("boom"), Of<FirstPersonCamera>("firstPerson"), Of<OrbitCamera>("orbit"), Of<FollowCamera>("follow"),
        Of<TopDownCamera>("topDown"), Of<IsometricCamera>("isometric"), Of<FlyCamera>("fly"),
    ];

    private static string AllKinds => string.Join(", ", Kinds.Select(kind => kind.Kind));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "A rig's properties are numbers, bools, vectors and layers, which the scene's own converters read.")]
    public override CameraRig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (JsonNode.Parse(ref reader) is not JsonObject written || written[KindKey] is not JsonValue named || !named.TryGetValue(out string? asked))
        {
            throw new JsonException($"A rig must say its kind, such as {{ \"kind\": \"follow\" }}. The kinds are {AllKinds}.");
        }

        var (kind, make, settable) = Kinds.FirstOrDefault(known => known.Kind == asked);
        if (kind is null)
        {
            throw new JsonException($"There's no rig of the kind {asked}. The kinds are {AllKinds}.");
        }

        var rig = make();
        foreach (var (key, value) in written)
        {
            if (key == KindKey)
            {
                continue;
            }

            var property = settable.FirstOrDefault(known => NameOf(known) == key)
                ?? throw new JsonException($"A {kind} rig has no {key}. It has: {string.Join(", ", settable.Select(NameOf))}.");
            object? read = value.Deserialize(property.PropertyType, options);
            if (read is float degrees && property.IsDefined(typeof(DegreesInFilesAttribute)))
            {
                read = degrees * MathF.PI / 180f;
            }

            property.SetValue(rig, read);
        }

        return rig;
    }

    /// <summary>Only a default is ever written, into the schema, and that is no rig.</summary>
    public override void Write(Utf8JsonWriter writer, CameraRig value, JsonSerializerOptions options) => writer.WriteNullValue();

    /// <summary>Every kind's properties together, since one schema can't cheaply say which kind has which. Reading checks that.</summary>
    public JsonObject Schema()
    {
        var properties = new JsonObject { [KindKey] = new JsonObject { ["enum"] = new JsonArray([.. Kinds.Select(kind => (JsonNode)kind.Kind)]) } };
        foreach (var property in Kinds.SelectMany(kind => kind.Settable))
        {
            properties[NameOf(property)] = property.PropertyType switch
            {
                var type when type == typeof(float) => new JsonObject { ["type"] = "number" },
                var type when type == typeof(bool) => new JsonObject { ["type"] = "boolean" },
                var type when type == typeof(Vector3) => ContentSchema.Numbers(3, "array"),
                _ => new JsonObject(),
            };
        }

        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray(KindKey), ["additionalProperties"] = false };
    }

    private static string NameOf(PropertyInfo property) => JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    private static (string Kind, Func<CameraRig> Make, PropertyInfo[] Settable) Of<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(string kind)
        where T : CameraRig, new() =>
        (kind, () => new T(), [.. typeof(T).GetProperties().Where(property => property.SetMethod is { IsPublic: true })]);
}
