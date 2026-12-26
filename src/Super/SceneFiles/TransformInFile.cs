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

    public IWrittenComponent From(object component) => Of((Transform)component);

    /// <summary>How a file would write a transform. Angles are rounded, as 30 degrees would come back as 29.999998.</summary>
    public static TransformInFile Of(in Transform transform)
    {
        var turn = transform.Rotation;
        float tilt = 2f * (turn.W * turn.X - turn.Y * turn.Z);
        // Straight up or down, a turn round y and one round z are the same turn, so all of it goes to y.
        var angles = MathF.Abs(tilt) > 0.99999f
            ? new Vector3(MathF.CopySign(MathF.PI / 2f, tilt), MathF.Atan2(2f * (turn.W * turn.Y - turn.X * turn.Z), 1f - 2f * (turn.Y * turn.Y + turn.Z * turn.Z)), 0f)
            : new Vector3(
                MathF.Asin(tilt),
                MathF.Atan2(2f * (turn.X * turn.Z + turn.W * turn.Y), 1f - 2f * (turn.X * turn.X + turn.Y * turn.Y)),
                MathF.Atan2(2f * (turn.X * turn.Y + turn.W * turn.Z), 1f - 2f * (turn.X * turn.X + turn.Z * turn.Z)));
        return new TransformInFile(transform.Position, new Vector3(InDegrees(angles.X), InDegrees(angles.Y), InDegrees(angles.Z)), new ScaleInFile(transform.Scale));
    }

    // Adding zero makes a rounded -0 a 0.
    private static float InDegrees(float radians) => MathF.Round(float.RadiansToDegrees(radians), 3) + 0f;
}

/// <summary>A size as a scene file writes it: one number for every axis, or a list of three. Left out, it has none.</summary>
internal readonly record struct ScaleInFile(Vector3? Each);

/// <summary>Reads a <see cref="ScaleInFile"/> from one number or a list of three.</summary>
internal sealed class ScaleInFileConverter : JsonConverter<ScaleInFile>
{
    public override ScaleInFile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.TokenType == JsonTokenType.Number ? new Vector3(reader.GetSingle()) : JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<Vector3>)options.GetTypeInfo(typeof(Vector3))));

    /// <summary>The default, which the schema has, is the size as it is.</summary>
    public override void Write(Utf8JsonWriter writer, ScaleInFile value, JsonSerializerOptions options)
    {
        var size = value.Each ?? Vector3.One;
        if (float.IsFinite(size.X) && size == new Vector3(size.X))
        {
            writer.WriteNumberValue(size.X);
        }
        else
        {
            JsonSerializer.Serialize(writer, size, (JsonTypeInfo<Vector3>)options.GetTypeInfo(typeof(Vector3)));
        }
    }
}
