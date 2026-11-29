using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

/// <summary>
/// WebGPU has no push constants, so a web shader reads its constants from a uniform block in the last group. The
/// block has to lay its members out where the desktop's push constants put them, so the same bytes fill both.
/// </summary>
public class WebConstantsTests
{
    [Fact]
    public void Every_web_shader_reads_its_constants_from_a_block_laid_out_like_the_desktop_push_constants()
    {
        var files = WebShaderLayoutTests.WebLayouts();
        if (files is null)
        {
            // This machine builds no web shaders: naga isn't installed.
            return;
        }

        var problems = new List<string>();
        int checkedShaders = 0;
        foreach (string file in files)
        {
            string shader = Path.GetFileName(file)[..^".layout.spv".Length];
            var desktop = WebShaderLayoutTests.Load(shader);
            var web = ShaderLayout.FromSpirv(File.ReadAllBytes(file));
            if (desktop.ConstantsSize == 0)
            {
                continue;
            }

            checkedShaders++;
            if (web.ConstantsSize != 0)
            {
                problems.Add($"{shader} still reads push constants on the web.");
                continue;
            }

            var inGroup = web.Bindings.Where(each => each.Binding.Group == ShaderLayout.WebConstantsGroup).ToArray();
            if (inGroup.Length != 1 || inGroup[0].Binding.Binding != 0 || inGroup[0].Binding.Kind != ResourceKind.UniformBuffer)
            {
                problems.Add($"{shader} doesn't have its constants alone at group {ShaderLayout.WebConstantsGroup}, binding 0: "
                    + string.Join(", ", inGroup.Select(each => $"{each.Name} {each.Binding}")));
                continue;
            }

            var webMembers = web.MembersAt(ShaderLayout.WebConstantsGroup, 0);
            if (!webMembers.SequenceEqual(desktop.ConstantsMembers))
            {
                problems.Add($"{shader} lays its constants out as {string.Join(" ", webMembers)} on the web, "
                    + $"and as {string.Join(" ", desktop.ConstantsMembers)} on the desktop.");
            }
        }

        Assert.True(checkedShaders > 30, $"Only {checkedShaders} web shaders read constants.");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void A_push_constant_block_lists_each_member_where_it_starts_and_how_far_apart_its_elements_are()
    {
        // lens_flare_visibility.comp: vec4 sources[4]; float aspect; int count; int slot; int flags.
        var members = WebShaderLayoutTests.Load("lens_flare_visibility.comp").ConstantsMembers;

        Assert.Equal([new BlockMember(0, 16), new BlockMember(64, 0), new BlockMember(68, 0), new BlockMember(72, 0), new BlockMember(76, 0)], members);
    }
}
