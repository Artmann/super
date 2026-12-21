using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// The frame's draws: for each model the view drew, copies of the parts it shows, each given the draw's transform,
/// tint, bones and the rest, and a static draw's bake ids. Kept in buffers reused every frame.
/// </summary>
internal sealed class DressedDraws(Renderer renderer, UploadedItems items)
{
    /// <summary>The built-in shapes' color when a draw doesn't give one.</summary>
    internal static readonly Vector3 CubeColor = new(0.7f);

    private readonly PoseSkinning _skinning = new();
    private readonly BakeIdScratch _scratch = new();
    private DrawItem[] _draws = new DrawItem[64];
    private GrassDraw[] _grass = new GrassDraw[8];
    private int _grassCount;
    private BakeSphere[] _partBounds = new BakeSphere[16];
    private int _count;

    /// <summary>The copies of materials that draws with a <see cref="ModelOptions.Texture"/> are given.</summary>
    public RetexturedMaterials Retextured { get; } = new(RetexturedMaterials.Of(renderer));

    /// <summary>The draws <see cref="Fill"/> made.</summary>
    public ReadOnlySpan<DrawItem> Shown => _draws.AsSpan(0, _count);

    /// <summary>The bone matrices of the posed draws <see cref="Fill"/> made.</summary>
    public ReadOnlySpan<Matrix4x4> Bones => _skinning.Bones;

    /// <summary>The grass <see cref="Fill"/> grew, one field over each shown part of a model drawn with grass.</summary>
    public ReadOnlySpan<GrassDraw> Grass => _grass.AsSpan(0, _grassCount);

    /// <summary>
    /// Makes the frame's draws from the view's, skinning each posed draw once however many of its parts are shown. A
    /// model with levels of its own adds only the one or two levels that show at its distance from the camera, unless
    /// <paramref name="off"/> has <see cref="RenderEffects.SimplerModels"/>, which keeps the model itself at any distance.
    /// </summary>
    public void Fill(View view, Content content, RenderEffects off)
    {
        _count = 0;
        _grassCount = 0;
        _skinning.Clear();
        Retextured.BeginFrame();
        var context = new DressContext(content, new BakeIdAreas(view.Indirect.BakedSpace, view.Indirect.PlacedBakedChunks, _scratch));
        bool levelsOff = off.HasFlag(RenderEffects.SimplerModels);
        var eye = view.Shot.Eye;
        foreach (ref readonly var draw in view.Drawn)
        {
            if (draw.Levels is not { } levels || levelsOff)
            {
                Add(in draw, content, in context);
                continue;
            }

            float distance = Vector3.Distance(eye, ModelLevels.SwapFrom(draw));
            for (int level = 0; level <= levels.Count; level++)
            {
                if (ModelLevels.Shows(levels, level, distance))
                {
                    var leveled = ModelLevels.Level(in draw, levels, level);
                    Add(in leveled, content, in context);
                }
            }
        }

        Retextured.ForgetUnused();
    }

    /// <summary>Adds the parts one draw shows, dressed in what it says about them.</summary>
    private void Add(in ModelDraw draw, Content content, in DressContext context)
    {
        var model = items.ModelFor(draw.Model.Index, content);
        int first = _count;
        _count = MeshMaskParts.AddShown(model.Parts, draw.Meshes, ref _draws, _count);
        if (_count == first)
        {
            return;
        }

        var bones = draw.Pose is { } pose ? _skinning.Skin(pose, draw.PoseAhead, model, draw.Model.Index, content) : default;
        var partBounds = draw.Static ? BoundsOf(model.Parts) : default;
        Dress(_draws.AsSpan(first, _count - first), in draw, bones, partBounds, in context);
        if (items.TextureFor(draw.Texture, content) is { } texture)
        {
            Retextured.Swap(_draws.AsSpan(first, _count - first), texture);
        }

        if (draw.Grass is { } grass)
        {
            GrowOver(_draws.AsSpan(first, _count - first), grass, content);
        }
    }

    /// <summary>Grows <paramref name="grass"/> over each of a draw's shown parts, with its density map on the GPU.</summary>
    private void GrowOver(ReadOnlySpan<DrawItem> parts, in Grass grass, Content content)
    {
        GrassDensity? density = grass.Density is { } map
            ? new GrassDensity(items.Require<TextureOnGpu>(map.Map.Index, content).Handle, map.Min, map.Max, map.Channel)
            : null;
        if (_grass.Length < _grassCount + parts.Length)
        {
            Array.Resize(ref _grass, Math.Max(_grassCount + parts.Length, _grass.Length * 2));
        }

        foreach (ref readonly var part in parts)
        {
            _grass[_grassCount++] = new GrassDraw(part, grass.Look, density);
        }
    }

    /// <summary>
    /// Gives the parts of one draw that <see cref="MeshMaskParts.AddShown"/> copied what the draw says about them. A
    /// static draw's parts get bake ids, from <paramref name="partBounds"/>, which holds every part of the model; others
    /// keep zero. Throws for a static draw of a mesh made in code without <c>isStatic</c>, which has no lightmap UVs.
    /// </summary>
    internal static void Dress(
        Span<DrawItem> shown, in ModelDraw draw, BoneRange bones, ReadOnlySpan<BakeSphere> partBounds, in DressContext context)
    {
        var tint = draw.Color ?? (draw.Model.IsBuiltIn ? CubeColor : null);
        for (int i = 0; i < shown.Length; i++)
        {
            ref var item = ref shown[i];
            item.Transform = draw.Transform;
            item.Swim = draw.Swim;
            item.Tint = tint;
            item.Bones = bones;
            item.Ghost = draw.Ghost;
            item.Key = draw.Key;
            item.Fade = draw.Fade;
            item.Opacity = draw.Opacity;
            item.Range = draw.Range;
            item.Layers = draw.Layers.Mask;
            item.Marks = draw.Marks;
        }

        if (!draw.Static)
        {
            return;
        }

        var content = context.Content;
        RequireBakeable(draw.Model, partBounds.Length, content);
        var identity = new BakeIdDraw(content.Store.IdentityOf(draw.Model), tint, draw.Transform);
        BakeIdentity.Assign(shown, draw.Meshes, partBounds, in identity, context.Areas);
    }

    // Throws for a static draw that can't be baked: a dynamic mesh, a mesh made in code without isStatic, or a model
    // with more parts than bake ids can tell apart.
    private static void RequireBakeable(ModelRef model, int parts, Content content)
    {
        if (!model.IsBuiltIn && content.Store.Items[model.Index - 1] is DynamicMesh)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Model {model.Index} is a dynamic mesh and drawn static, but a dynamic mesh changes, so it can't be baked. Draw it without isStatic."));
        }

        if (!content.Store.Identities.MadeStatic(model))
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Model {model.Index} is a mesh made in code and drawn static, but it wasn't made static, so it has no lightmap UVs. Pass isStatic: true to Content.Mesh."));
        }

        if (parts > BakeIds.MaxParts)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Model {model.Index} ({UploadedItems.NameOf(model.Index, content, "a mesh made in code")}) is drawn static with {parts} parts, but a static model can have at most {BakeIds.MaxParts}. Draw it without isStatic, or split it."));
        }
    }

    /// <summary>The sphere around each of a model's parts, in the model's units, kept in a buffer reused each draw.</summary>
    private ReadOnlySpan<BakeSphere> BoundsOf(DrawItem[] parts)
    {
        if (_partBounds.Length < parts.Length)
        {
            _partBounds = new BakeSphere[Math.Max(parts.Length, _partBounds.Length * 2)];
        }

        for (int p = 0; p < parts.Length; p++)
        {
            _partBounds[p] = renderer.Assets.BoundsOf(parts[p].Detail);
        }

        return _partBounds.AsSpan(0, parts.Length);
    }
}

/// <summary>What <see cref="DressedDraws.Dress"/> needs from the frame: the content, and the baked areas bake ids are relative to.</summary>
internal readonly ref struct DressContext(Content content, BakeIdAreas areas)
{
    public Content Content { get; } = content;

    public BakeIdAreas Areas { get; } = areas;
}
