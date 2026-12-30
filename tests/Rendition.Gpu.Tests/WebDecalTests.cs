using System.Numerics;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

// Decals on a device without the bindless table, as in the browser, where group 1 holds one material's textures. A
// CountingGpu keeps each group's binds, so these need no GPU.
public sealed class WebDecalTests
{
    [Fact]
    public void Decals_are_drawn_in_runs_of_one_material_each_with_its_own_textures()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, table: null);
        var (red, blue) = (Texture(table), Texture(table));
        var first = table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = red } });
        var second = table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = blue } });
        using var pass = new DecalPass(gpu, gpu.CreateGroupLayout([]), table, framesInFlight: 1);
        using var targets = new GBuffer(gpu, new GpuExtent(8, 8));
        pass.Prepare([Decal(first), Decal(first), Decal(second), Decal(first)]);

        using var reads = new DecalReads(gpu, default);
        var list = new CommandList();
        pass.Record(list, (targets, reads), default, 0);

        var draws = Draws(list.Words);
        Assert.Equal([(2, 0), (1, 2), (1, 3)], draws.Select(draw => (draw.Count, draw.First)).ToArray());
        Assert.Equal([red, blue, red], draws.Select(draw => BaseColorOf(gpu, table, draw.Group)).ToArray());
    }

    [Theory]
    [InlineData(0f, 0f, 1)]
    [InlineData(0.1f, 0f, 2)]
    [InlineData(0f, 0.1f, 2)]
    public void Only_decals_that_change_the_normals_or_roughness_draw_into_the_normal_target(float normal, float roughness, int targetCount)
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, table: null);
        var material = table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = Texture(table) } });
        using var pass = new DecalPass(gpu, gpu.CreateGroupLayout([]), table, framesInFlight: 1);
        using var targets = new GBuffer(gpu, new GpuExtent(8, 8));
        using var reads = new DecalReads(gpu, default);
        pass.WriteTargets(reads, targets.Depth.Id, targets.Normal.Id, targets.NormalCopy.Id);

        // The first decal lays only its colour either way, so one other is enough to need the normals.
        pass.Prepare([Colour(material), new DecalDraw(Matrix4x4.Identity, material, new DecalBlend(1f, normal, roughness))]);
        var list = new CommandList();
        pass.Record(list, (targets, reads), default, 0);

        Assert.Equal(targetCount == 1, pass.ColorOnly);
        Assert.Equal(targetCount, ColourTargets(list.Words));
        // It never reads the target it draws into.
        Assert.Equal(targetCount == 1 ? targets.Normal.Id : targets.NormalCopy.Id, NormalsRead(gpu, list.Words));
    }

    private static DecalDraw Colour(MaterialHandle material) => new(Matrix4x4.Identity, material, new DecalBlend(1f, 0f, 0f));

    private static DecalDraw Decal(MaterialHandle material) => new(Matrix4x4.Identity, material, new DecalBlend());

    private static TextureHandle Texture(ResourceTable table) =>
        table.AddTexture(new TextureData { Width = 1, Height = 1, Kind = TextureKind.Linear, Mips = [[255, 255, 255, 255]] });

    // The texture whose view a group binds as the base colour.
    private static TextureHandle BaseColorOf(CountingGpu gpu, ResourceTable table, BindGroupId group)
    {
        var view = gpu.Groups[group].Single(bind => bind.Name == "baseColorTexture").View;
        for (int slot = 0; slot < 64; slot++)
        {
            if (table.Textures.IsLive(slot) && table.Textures.TextureAt(slot).WholeView == view)
            {
                return new TextureHandle(slot);
            }
        }

        throw new InvalidOperationException("The group binds no texture of the table as its base colour.");
    }

    // How many colour targets the list's one pass draws into.
    private static int ColourTargets(ReadOnlySpan<int> words)
    {
        Assert.Equal((int)Command.BeginRenderPass, words[0]);
        return words[1];
    }

    // The view the list's group 2 binds as the normals under the decals.
    private static ViewId NormalsRead(CountingGpu gpu, ReadOnlySpan<int> words)
    {
        int at = 0;
        while (!(words[at] == (int)Command.SetBindGroup && words[at + 1] == 2))
        {
            at += CommandListExtensions.LengthOf(words[at..]);
        }

        return gpu.Groups[new BindGroupId(words[at + 2])].Single(bind => bind.Name == "normalsUnder").View;
    }

    // Each draw's instance count and first instance, with the group 1 bound when it was drawn.
    private static List<(int Count, int First, BindGroupId Group)> Draws(ReadOnlySpan<int> words)
    {
        List<(int, int, BindGroupId)> draws = [];
        BindGroupId material = default;
        int at = 0;
        while (at < words.Length)
        {
            var command = (Command)words[at];
            if (command == Command.SetBindGroup && words[at + 1] == 1)
            {
                material = new BindGroupId(words[at + 2]);
            }
            else if (command == Command.Draw)
            {
                draws.Add((words[at + 2], words[at + 4], material));
            }

            at += CommandListExtensions.LengthOf(words[at..]);
        }

        return draws;
    }
}
