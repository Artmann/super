using System.Numerics;
using Rendition;

namespace Super.Tests;

/// <summary>The outlines the hidden debug view draws round what occlusion culling left out.</summary>
public sealed class HiddenMarksTests
{
    private static Vector3 Round(Vector3 point) => new(MathF.Round(point.X, 3), MathF.Round(point.Y, 3), MathF.Round(point.Z, 3));

    [Fact]
    public void A_box_is_outlined_by_its_twelve_edges_where_its_transform_puts_it()
    {
        var marks = new HiddenMarks();

        // A box from (0, 0, 0) to (2, 4, 6), moved 10 along x.
        marks.Add(new Vector3(1f, 2f, 3f), new Vector3(1f, 2f, 3f), Matrix4x4.CreateTranslation(10f, 0f, 0f));

        var lines = marks.Lines.ToArray();
        Assert.Equal(12, lines.Length);
        var corners = lines.SelectMany(line => new[] { Round(line.From), Round(line.To) }).Distinct().ToArray();
        Assert.Equal(8, corners.Length);
        Assert.All(corners, corner => Assert.True(
            corner.X is 10f or 12f && corner.Y is 0f or 4f && corner.Z is 0f or 6f, $"{corner} isn't a corner of the box."));
        // Four edges along each axis, each as long as the box is that way.
        Assert.Equal([2f, 2f, 2f, 2f, 4f, 4f, 4f, 4f, 6f, 6f, 6f, 6f], lines.Select(line => MathF.Round((line.To - line.From).Length(), 3)).Order());
        Assert.Equal(12, lines.Select(line => (Round(Vector3.Min(line.From, line.To)), Round(Vector3.Max(line.From, line.To)))).Distinct().Count());
    }

    [Fact]
    public void An_outline_shows_through_what_hides_it()
    {
        var marks = new HiddenMarks();

        marks.Add(Vector3.Zero, Vector3.One, Matrix4x4.Identity);

        Assert.Equal(12, marks.Lines.Length);
        Assert.All(marks.Lines.ToArray(), line =>
        {
            Assert.Equal(1f, line.Hidden);
            Assert.True(line.Width > 0f);
            Assert.Equal(1f, line.Color.W);
        });
    }

    [Fact]
    public void Starting_a_frame_forgets_the_last_frames_outlines()
    {
        var marks = new HiddenMarks();
        marks.Add(Vector3.Zero, Vector3.One, Matrix4x4.Identity);

        Assert.Same(marks, marks.Start(shows: true));

        Assert.Equal(0, marks.Lines.Length);
    }

    [Fact]
    public void A_frame_that_does_not_show_them_gets_no_marks()
    {
        var marks = new HiddenMarks();
        marks.Add(Vector3.Zero, Vector3.One, Matrix4x4.Identity);

        Assert.Null(marks.Start(shows: false));

        Assert.Equal(0, marks.Lines.Length);
    }
}
