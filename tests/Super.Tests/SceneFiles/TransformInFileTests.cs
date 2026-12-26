using System.Numerics;

namespace Super.Tests.SceneFiles;

public class TransformInFileTests
{
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(30f, 0f, 0f)]
    [InlineData(0f, 135f, 0f)]
    [InlineData(0f, 0f, -60f)]
    [InlineData(20f, -150f, 75f)]
    [InlineData(-89f, 10f, 179f)]
    public void Writes_the_angles_a_file_would_have(float x, float y, float z)
    {
        var file = new TransformInFile(new Vector3(1f, 2f, 3f), new Vector3(x, y, z), new ScaleInFile(new Vector3(1f, 2f, 1f)));

        var written = TransformInFile.Of((Transform)file.ToComponent());

        Assert.Equal((file.Position, file.Scale), (written.Position, written.Scale));
        Assert.True(Vector3.Distance(file.Rotation, written.Rotation) < 0.01f, $"{file.Rotation} came back as {written.Rotation}");
    }

    [Theory]
    [InlineData(90f, 40f, 25f)]
    [InlineData(-90f, -100f, 60f)]
    [InlineData(90f, 0f, 0f)]
    public void Straight_up_or_down_writes_angles_that_turn_as_far(float x, float y, float z)
    {
        var turn = (Transform)new TransformInFile(Rotation: new Vector3(x, y, z)).ToComponent();

        var again = (Transform)TransformInFile.Of(turn).ToComponent();

        Assert.True(MathF.Abs(Quaternion.Dot(turn.Rotation, again.Rotation)) > 0.99999f, $"{turn.Rotation} came back as {again.Rotation}");
    }
}
