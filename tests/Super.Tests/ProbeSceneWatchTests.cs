using System.Numerics;
using Rendition;
using Rendition.Vulkan;

namespace Super.Tests;

public class ProbeSceneWatchTests
{
    private static readonly MaterialHandle Stone = new(1), Glass = new(2);

    private readonly ProbeSceneWatch _watch;
    private readonly DrawItem[] _draws =
    [
        new() { Mesh = new MeshHandle(3), IndexCount = 30, Material = Stone, Transform = Matrix4x4.CreateTranslation(1f, 0f, 0f) },
        new() { Mesh = new MeshHandle(4), IndexCount = 60, Material = Stone, Transform = Matrix4x4.CreateTranslation(2f, 0f, 0f) },
    ];
    private readonly LocalLight[] _lights = [new() { Key = 7, Radiance = new Vector3(4f, 3f, 2f), Range = 5f }];
    private Matrix4x4 _view = Matrix4x4.Identity;
    private int _writes = 5;

    public ProbeSceneWatchTests()
    {
        _watch = new ProbeSceneWatch(material => new MaterialFacts { Flags = material == Glass ? MaterialFlags.Transparent : MaterialFlags.None, Writes = _writes });
    }

    [Fact]
    public void A_scene_that_stands_still_changes_only_at_the_first_look()
    {
        Assert.True(Look());
        Assert.False(Look());
        Assert.False(Look());
    }

    [Fact]
    public void Only_every_sixteenth_call_looks()
    {
        Assert.True(Call());
        _draws[0].Transform = Matrix4x4.CreateTranslation(9f, 0f, 0f);

        Assert.Equal(Enumerable.Repeat(false, 15), Enumerable.Range(0, 15).Select(_ => Call()));
        Assert.True(Call());
    }

    [Theory]
    [InlineData("moved")]
    [InlineData("tinted")]
    [InlineData("rewritten")]
    [InlineData("another mesh")]
    [InlineData("another material")]
    [InlineData("gone")]
    [InlineData("material written")]
    [InlineData("light dimmed a little")]
    public void A_change_the_probes_would_see_is_told_once(string change)
    {
        Look();
        switch (change)
        {
            case "moved": _draws[1].Transform = Matrix4x4.CreateTranslation(2f, 0.01f, 0f); break;
            case "tinted": _draws[1].Tint = new Vector3(1f, 0f, 0f); break;
            case "rewritten": _draws[1].Revision++; break;
            case "another mesh": _draws[1].Mesh = new MeshHandle(8); break;
            case "another material": _draws[1].Material = new MaterialHandle(6); break;
            case "gone": _draws[1].IndexCount = 0; break;
            case "material written": _writes++; break;
            case "light dimmed a little": _lights[0].Radiance *= 0.9f; break;
        }

        Assert.True(Look());
        Assert.False(Look());
    }

    [Fact]
    public void What_no_capture_draws_may_move()
    {
        _draws[0].Bones = new BoneRange(0, 4);
        _draws[1].Material = Glass;
        Look();
        _draws[0].Transform = Matrix4x4.CreateTranslation(5f, 0f, 0f);
        _draws[1].Transform = Matrix4x4.CreateTranslation(6f, 0f, 0f);

        Assert.False(Look());
    }

    [Fact]
    public void The_order_of_the_draws_doesnt_matter()
    {
        Look();
        Array.Reverse(_draws);

        Assert.False(Look());
    }

    [Fact]
    public void Turning_the_camera_matters_only_while_a_light_casts_a_shadow()
    {
        Look();
        _view = Matrix4x4.CreateRotationY(1f);
        Assert.False(Look());

        _lights[0].CastsShadow = true;
        Assert.True(Look());
        _view = Matrix4x4.CreateRotationY(2f);
        Assert.True(Look());
    }

    [Fact]
    public void Looking_allocates_nothing()
    {
        Look();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Look();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // The next call that looks, after the ones that don't.
    private bool Look()
    {
        bool changed = false;
        for (int i = 0; i < ProbeSceneWatch.LookEvery; i++)
        {
            changed |= Call();
        }

        return changed;
    }

    private bool Call() => _watch.Changed(_draws, _lights, _view);
}
