using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Draws rectangles over the finished picture, for text and interfaces, through the GPU layer. It comes after
/// anti-aliasing and color grading, so what's drawn here stays exactly as sharp and as
/// colored as it was asked to be. Rounding, borders and clipping all happen per pixel in
/// the shader, so everything stays one draw call in the order it was written. Images
/// come from the renderer's bindless table, so they don't break that either.
/// </summary>
internal sealed unsafe class OverlayPass : IDisposable
{
    /// <summary>Quads past this are dropped. Each character of text is one quad.</summary>
    public const int MaxQuads = OverlayQuad.MaxPerFrame;

    private readonly GpuDevice _gpu;
    private readonly ResourceTable _resources;
    private readonly PipelineId _pipeline;
    private readonly FrameBuffers _buffers;
    private readonly SamplerId _atlasSampler;
    private ImageGroup _atlasGroup;
    private GpuTexture? _atlas;

    // Without the bindless table, as in the browser, a draw binds one image: the frame's quads are drawn in runs that
    // share one, each through a group made for that image the first time it's shown, and made again if its slot
    // comes to hold another texture.
    private readonly List<OverlayRun> _runs = [];
    private readonly Dictionary<int, (BindGroupId Group, ViewId View)> _imageGroups = [];
    private readonly SamplerId _imageSampler;
    private readonly SamplerId _nearestImageSampler;

    public OverlayPass(GpuDevice device, GpuFormat targetFormat, ResourceTable resources, int framesInFlight)
    {
        _gpu = device;
        _resources = resources;
        _buffers = new FrameBuffers(device, framesInFlight, MaxQuads * sizeof(OverlayQuad), BufferUsage.Vertex);
        _atlasSampler = _gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        _atlasGroup = new ImageGroup(_gpu, _atlasSampler);
        if (resources.Bindless is null)
        {
            _imageSampler = _gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear, Mipmapped: true));
            _nearestImageSampler = _gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        }

        // Each quad is one instance of the vertex buffer, blended over the picture. The layer can't make the bindless
        // table, so its layout is lent for group 1.
        _pipeline = _gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("overlay.vert"),
            FragmentShader = _gpu.CreateShader("overlay.frag"),
            Targets = [new ColorTargetState(targetFormat, BlendState.Premultiplied)],
            Vertices = [new VertexLayout(sizeof(OverlayQuad), PerInstance: true, Attributes())],
            Groups = [default, resources.Group.Layout],
        });
    }

    /// <summary>
    /// Replaces the image that the quads read from. Only its alpha is used. An image of the same size and format is
    /// written over the one there on the next frame, after the frames in flight have read it. Any other is made new,
    /// and the old one and its group go into <paramref name="retired"/>, to be freed once those frames are done. Neither
    /// waits for the GPU.
    /// </summary>
    public void SetAtlas(TextureData data, RetiredSlot retired)
    {
        if (_atlas is { } atlas && Fits(atlas, data))
        {
            atlas.Write([data]);
            return;
        }

        if (_atlas is not null)
        {
            retired.FreedOthers.Add(_atlas);
            retired.FreedOthers.Add(_atlasGroup);
            _atlasGroup = new ImageGroup(_gpu, _atlasSampler);
        }

        // Filled by the next frame's copy, before its draws read it.
        _atlas = new GpuTexture(_gpu, GpuTexture.DescriptionOf(data, 1));
        _atlas.Write([data]);
        _atlasGroup.Make(_pipeline, 0, [("atlas", _atlas.WholeView)]);
    }

    /// <summary>Copies this frame's quads to the GPU and returns how many it draws: none before an atlas is set.</summary>
    public int Upload(int frameIndex, ReadOnlySpan<OverlayQuad> quads)
    {
        if (_atlas is null)
        {
            return 0;
        }

        var fitting = quads[..Math.Min(quads.Length, MaxQuads)];
        _buffers.Write<OverlayQuad>(frameIndex, fitting);
        if (_resources.Bindless is null)
        {
            OverlayRun.Split(fitting, _runs);
        }

        return fitting.Length;
    }

    /// <summary>Draws the frame's quads over <paramref name="target"/>, keeping what it holds.</summary>
    public void Record(CommandList commands, ViewId target, GpuExtent extent, int frameIndex, int quadCount)
    {
        var screen = new Vector2(extent.Width, extent.Height);
        commands.BeginRenderPass([new ColorTarget(target, LoadOp.Load, default)], null);
        commands.SetPipeline(_pipeline);
        commands.SetConstants(new ReadOnlySpan<byte>(&screen, sizeof(Vector2)));
        commands.SetVertexBuffer(0, _buffers[frameIndex], 0);
        if (_resources.Bindless is not null)
        {
            commands.SetBindGroups([_atlasGroup.Id, _resources.Group.Group]);
            commands.Draw(6, quadCount, 0, 0);
        }
        else
        {
            commands.SetBindGroup(0, _atlasGroup.Id);
            foreach (var run in _runs)
            {
                commands.SetBindGroup(1, ImageGroupFor(run.Slot));
                commands.Draw(6, run.Count, 0, run.First);
            }
        }

        commands.EndPass();
    }

    // The group binding the table's texture at slot as the image, or the table's white where slot is -1 or freed.
    private BindGroupId ImageGroupFor(int slot)
    {
        var slots = _resources.Textures;
        int shown = slot >= 0 && (slots.IsLive(slot) || slots.IsDying(slot)) ? slot : slots.Fallback;
        var texture = slots.TextureAt(shown);
        var view = texture.WholeView;
        if (_imageGroups.TryGetValue(shown, out var made) && made.View == view)
        {
            return made.Group;
        }

        if (made.Group.Value != 0)
        {
            _gpu.Destroy(made.Group);
        }

        var sampler = texture.Filter == TextureFilter.Nearest ? _nearestImageSampler : _imageSampler;
        var group = _gpu.CreateBindGroup(_pipeline, 1, [Bind.Image("imageTexture", view, sampler)]);
        _imageGroups[shown] = (group, view);
        return group;
    }

    public void Dispose()
    {
        foreach (var (group, _) in _imageGroups.Values)
        {
            _gpu.Destroy(group);
        }


        _atlasGroup.Dispose();
        _buffers.Dispose();
        _atlas?.Dispose();
        _gpu.Destroy(_pipeline);
    }

    private static VertexAttribute[] Attributes() =>
    [
        new(0, VertexFormat.Float32x2, Offset(nameof(OverlayQuad.Position))),
        new(1, VertexFormat.Float32x2, Offset(nameof(OverlayQuad.Size))),
        new(2, VertexFormat.Float32x2, Offset(nameof(OverlayQuad.UvMin))),
        new(3, VertexFormat.Float32x2, Offset(nameof(OverlayQuad.UvMax))),
        new(4, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.Color))),
        new(5, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.Color2))),
        new(6, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.BorderColor))),
        new(7, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.Clip))),
        new(8, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.Radii))),
        new(9, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.ClipRadii))),
        new(10, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.GradientPoints))),
        new(11, VertexFormat.Float32x4, Offset(nameof(OverlayQuad.Params))),
        new(12, VertexFormat.Float32x2, Offset(nameof(OverlayQuad.BorderWidth))),
        new(13, VertexFormat.Sint32x3, Offset(nameof(OverlayQuad.TextureIndex))),
    ];

    // Whether data can be written over the atlas there: the same size, format and mips.
    private static bool Fits(GpuTexture atlas, TextureData data)
    {
        var wanted = GpuTexture.DescriptionOf(data, 1);
        return atlas.Width == wanted.Width && atlas.Height == wanted.Height && atlas.Format == wanted.Format
            && atlas.MipCount == (uint)wanted.Mips && atlas.Layers == 1;
    }

    private static int Offset(string field) => (int)Marshal.OffsetOf<OverlayQuad>(field);
}
