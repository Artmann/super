using System.ComponentModel;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>How a scene file writes a <see cref="Transform"/>. What it leaves out keeps the value of <see cref="Transform.Identity"/>.</summary>
[WritesComponent(typeof(Transform))]
internal readonly record struct TransformInFile(
    [Unit("m"), Description("Where it is, counted from its parent.")] Vector3 Position = default,
    [Unit("°"), Description("How far it's turned round its x, y and z.")] Vector3 Rotation = default,
    [Description("How many times its size it is: one number, or one for each of x, y and z.")] ScaleInFile Scale = default)
    : IWrittenComponent
{
    public object ToComponent() => new Transform(Position, Turned(Rotation), Scale.Each ?? Vector3.One);

    /// <summary>A turn from degrees round x, y and z, as every rotation in a scene file is written.</summary>
    internal static Quaternion Turned(Vector3 degrees) => Quaternion.CreateFromYawPitchRoll(
        float.DegreesToRadians(degrees.Y), float.DegreesToRadians(degrees.X), float.DegreesToRadians(degrees.Z));
}

/// <summary>A size as a scene file writes it: one number for every axis, or a list of three. Left out, it has none.</summary>
internal readonly record struct ScaleInFile(Vector3? Each);

/// <summary>Reads a <see cref="ScaleInFile"/> from one number or a list of three.</summary>
internal sealed class ScaleInFileConverter : JsonConverter<ScaleInFile>
{
    public override ScaleInFile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.TokenType == JsonTokenType.Number ? new Vector3(reader.GetSingle()) : JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<Vector3>)options.GetTypeInfo(typeof(Vector3))));

    /// <summary>Only the default is ever written, into the schema, and that is the size as it is.</summary>
    public override void Write(Utf8JsonWriter writer, ScaleInFile value, JsonSerializerOptions options) => writer.WriteNumberValue(1);
}
