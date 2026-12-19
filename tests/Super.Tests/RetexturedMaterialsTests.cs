using Rendition;

namespace Super.Tests;

public sealed class RetexturedMaterialsTests
{
    private static readonly TextureHandle Linen = new(40);
    private static readonly TextureHandle Steel = new(41);

    // Material 1 has a colour texture to swap; material 2 is a flat colour.
    private static readonly MaterialHandle Cloth = new(1);
    private static readonly MaterialHandle Flat = new(2);

    private readonly Dictionary<MaterialHandle, int> _writes = new() { [Cloth] = 1, [Flat] = 1 };
    private readonly List<(MaterialHandle Source, TextureHandle Texture)> _made = [];
    private readonly List<MaterialHandle> _destroyed = [];

    private RetexturedMaterials Materials() => new(new RetexturedMaterials.Renderer(
        source => _writes[source],
        (source, texture) =>
        {
            if (source == Flat)
            {
                return null;
            }

            _made.Add((source, texture));
            return new MaterialHandle(100 + _made.Count);
        },
        _destroyed.Add));

    private static DrawItem[] Parts(params MaterialHandle[] materials) =>
        materials.Select(material => new DrawItem { Material = material }).ToArray();

    [Fact]
    public void Copies_with_one_texture_share_one_material()
    {
        var materials = Materials();
        var first = Parts(Cloth);
        var second = Parts(Cloth);

        materials.Swap(first, Linen);
        materials.Swap(second, Linen);

        Assert.Equal(new MaterialHandle(101), first[0].Material);
        Assert.Equal(first[0].Material, second[0].Material);
        Assert.Equal([(Cloth, Linen)], _made);
    }

    [Fact]
    public void Another_texture_gets_a_material_of_its_own()
    {
        var materials = Materials();
        var linen = Parts(Cloth);
        var steel = Parts(Cloth);

        materials.Swap(linen, Linen);
        materials.Swap(steel, Steel);

        Assert.NotEqual(linen[0].Material, steel[0].Material);
        Assert.Equal([(Cloth, Linen), (Cloth, Steel)], _made);
    }

    [Fact]
    public void A_material_without_a_colour_texture_keeps_its_own()
    {
        var materials = Materials();
        var parts = Parts(Cloth, Flat);

        materials.Swap(parts, Linen);
        materials.DestroyAll();

        Assert.Equal(new MaterialHandle(101), parts[0].Material);
        Assert.Equal(Flat, parts[1].Material);
        Assert.Equal([new MaterialHandle(101)], _destroyed);
    }

    [Fact]
    public void A_material_changed_since_its_copy_was_made_is_copied_again()
    {
        var materials = Materials();
        var before = Parts(Cloth);
        materials.Swap(before, Linen);
        _writes[Cloth] = 2;
        var after = Parts(Cloth);

        materials.Swap(after, Linen);

        Assert.Equal(new MaterialHandle(102), after[0].Material);
        Assert.Equal([(Cloth, Linen), (Cloth, Linen)], _made);
    }

    // A cache holding as many copies as it keeps, one frame's worth, each with a texture of its own from 1000 up.
    private RetexturedMaterials FilledToTheLimit()
    {
        var materials = Materials();
        materials.BeginFrame();
        for (int i = 0; i < RetexturedMaterials.MaxKept; i++)
        {
            materials.Swap(Parts(Cloth), new TextureHandle(1000 + i));
        }

        return materials;
    }

    [Fact]
    public void Past_the_limit_the_copies_a_frame_didnt_use_are_destroyed()
    {
        var materials = FilledToTheLimit();
        materials.ForgetUnused();
        materials.BeginFrame();
        var kept = Parts(Cloth);
        materials.Swap(kept, new TextureHandle(1000));
        materials.Swap(Parts(Cloth), Linen);
        materials.ForgetUnused();

        // Of the first frame's copies, only the one this frame used again is kept; the new one is too.
        Assert.Equal(RetexturedMaterials.MaxKept - 1, _destroyed.Count);
        Assert.DoesNotContain(kept[0].Material, _destroyed);
        Assert.DoesNotContain(new MaterialHandle(101 + RetexturedMaterials.MaxKept), _destroyed);
    }

    [Fact]
    public void At_the_limit_no_copy_is_destroyed()
    {
        var materials = FilledToTheLimit();
        materials.BeginFrame();
        materials.ForgetUnused();

        Assert.Empty(_destroyed);
    }

    [Fact]
    public void Destroying_them_all_makes_them_again_when_next_used()
    {
        var materials = Materials();
        var parts = Parts(Cloth);
        materials.Swap(parts, Linen);

        materials.DestroyAll();
        var again = Parts(Cloth);
        materials.Swap(again, Linen);

        Assert.Equal([new MaterialHandle(101)], _destroyed);
        Assert.Equal(new MaterialHandle(102), again[0].Material);
    }
}
