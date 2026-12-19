using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

public class GroupRulesTests
{
    private static readonly GroupEntry Unsized = new("textures", 0, ResourceKind.ImageWithSampler, ShaderStages.Fragment, Count: 0);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void An_array_without_a_size_fills_an_unsized_array_or_one_of_one(int count)
    {
        Assert.Null(GroupRules.Lack(Unsized, new ShaderBinding(1, 0, ResourceKind.ImageWithSampler, count)));
    }

    [Fact]
    public void An_array_without_a_size_doesnt_fill_a_sized_array_of_more()
    {
        Assert.Equal("holds as an array without a size, not 4",
            GroupRules.Lack(Unsized, new ShaderBinding(1, 0, ResourceKind.ImageWithSampler, 4)));
    }

    [Fact]
    public void A_sized_entry_holds_as_many_as_it_says()
    {
        var two = Unsized with { Count = 2 };

        Assert.Null(GroupRules.Lack(two, new ShaderBinding(1, 0, ResourceKind.ImageWithSampler, 2)));
        Assert.Equal("holds 2 of, not 3", GroupRules.Lack(two, new ShaderBinding(1, 0, ResourceKind.ImageWithSampler, 3)));
    }
}
