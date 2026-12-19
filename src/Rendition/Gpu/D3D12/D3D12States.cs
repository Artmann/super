using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>The layer's pipeline states in Direct3D 12's words, as <c>VulkanStates</c> has them in Vulkan's.</summary>
internal static class D3D12States
{
    /// <summary>The colour write mask of <paramref name="writes"/>, whose bits are Direct3D 12's in the same order.</summary>
    public static byte Of(ColorWrites writes) => (byte)writes;

    public static Silk.NET.Direct3D12.CullMode Of(CullMode cull) => cull switch
    {
        CullMode.Back => Silk.NET.Direct3D12.CullMode.Back,
        CullMode.Front => Silk.NET.Direct3D12.CullMode.Front,
        _ => Silk.NET.Direct3D12.CullMode.None,
    };

    public static ComparisonFunc Of(CompareFunction compare) => compare switch
    {
        CompareFunction.Greater => ComparisonFunc.Greater,
        CompareFunction.GreaterEqual => ComparisonFunc.GreaterEqual,
        CompareFunction.Equal => ComparisonFunc.Equal,
        _ => ComparisonFunc.Always,
    };

    public static Blend Of(BlendFactor factor) => factor switch
    {
        BlendFactor.Zero => Blend.Zero,
        BlendFactor.One => Blend.One,
        BlendFactor.SrcAlpha => Blend.SrcAlpha,
        _ => Blend.InvSrcAlpha,
    };

    public static Format Of(VertexFormat format) => format switch
    {
        VertexFormat.Float32 => Format.FormatR32Float,
        VertexFormat.Float32x2 => Format.FormatR32G32Float,
        VertexFormat.Float32x3 => Format.FormatR32G32B32Float,
        VertexFormat.Float32x4 => Format.FormatR32G32B32A32Float,
        VertexFormat.Uint32 => Format.FormatR32Uint,
        VertexFormat.Sint32x3 => Format.FormatR32G32B32Sint,
        VertexFormat.Uint8x4 => Format.FormatR8G8B8A8Uint,
        _ => Format.FormatR8G8B8A8Unorm,
    };

    /// <summary>How a target blends: what is drawn times one factor plus what it held times another, or no blending.</summary>
    public static RenderTargetBlendDesc Of(in ColorTargetState target)
    {
        var desc = new RenderTargetBlendDesc
        {
            BlendEnable = target.Blend is not null,
            LogicOp = LogicOp.Noop,
            SrcBlend = Blend.One,
            DestBlend = Blend.Zero,
            BlendOp = BlendOp.Add,
            SrcBlendAlpha = Blend.One,
            DestBlendAlpha = Blend.Zero,
            BlendOpAlpha = BlendOp.Add,
            RenderTargetWriteMask = Of(target.Writes),
        };
        if (target.Blend is { } blend)
        {
            desc.SrcBlend = Of(blend.SourceColor);
            desc.DestBlend = Of(blend.TargetColor);
            desc.SrcBlendAlpha = Of(blend.SourceAlpha);
            desc.DestBlendAlpha = Of(blend.TargetAlpha);
        }

        return desc;
    }
}
