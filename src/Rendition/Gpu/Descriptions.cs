using System.Numerics;

namespace Rendition.Gpu;

/// <summary>What a render pass does with what a target held before it.</summary>
internal enum LoadOp
{
    Load,
    Clear,
    DontCare,
}

/// <summary>A colour target of a render pass, and the colour it is cleared to when <see cref="Load"/> is <see cref="LoadOp.Clear"/>.</summary>
internal readonly record struct ColorTarget(ViewId View, LoadOp Load, Vector4 Clear);

/// <summary>The depth target of a render pass. A read-only one can be bound for sampling in the same pass.</summary>
internal readonly record struct DepthTarget(ViewId View, LoadOp Load, float Clear, bool ReadOnly);

/// <summary>How a sampler blends the texels around where it reads.</summary>
internal enum SamplerFilter
{
    Nearest,
    Linear,
}

/// <summary>What a sampler reads past a texture's edges.</summary>
internal enum SamplerAddress
{
    /// <summary>The edge texel.</summary>
    Clamp,

    /// <summary>The texture again, so it tiles.</summary>
    Repeat,
}

/// <summary>
/// A sampler that clamps at the edges unless <see cref="Address"/> says otherwise. It reads only the first mip unless
/// <see cref="Mipmapped"/>, when it blends between mips the way <see cref="Filter"/> blends texels, as far down as the
/// view goes. A <see cref="Compare"/> sampler reads depth as lit or not, as WebGPU's <c>compare: "greater-equal"</c>
/// does: a point is lit when it is at least as near the light as the map says, since depth is reversed, so near is 1.
/// </summary>
internal readonly record struct SamplerDescription(
    SamplerFilter Filter, SamplerAddress Address = SamplerAddress.Clamp, bool Mipmapped = false, bool Compare = false);

/// <summary>How a vertex attribute is laid out in its buffer, named the way WebGPU names them.</summary>
internal enum VertexFormat
{
    Float32,
    Float32x2,
    Float32x3,
    Float32x4,
    Uint32,

    /// <summary>Three signed 32-bit integers.</summary>
    Sint32x3,
    Uint8x4,

    /// <summary>Four bytes read as 0 to 1, the first in the lowest byte.</summary>
    Unorm8x4,
}

/// <summary>One input of the vertex shader: its location, and where in each vertex it is.</summary>
internal readonly record struct VertexAttribute(int Location, VertexFormat Format, int Offset);

/// <summary>
/// What one vertex buffer slot holds: <see cref="Stride"/> bytes for each vertex, or for each instance when
/// <see cref="PerInstance"/>. Layout i is for slot i.
/// </summary>
internal readonly record struct VertexLayout(int Stride, bool PerInstance, VertexAttribute[] Attributes);

/// <summary>Which faces a pipeline leaves out. A triangle faces the camera when its corners go counter-clockwise on the screen.</summary>
internal enum CullMode
{
    None,
    Back,
    Front,
}

/// <summary>What a pixel's depth must be to the depth already there to be drawn. Reversed-Z: nearer is larger.</summary>
internal enum CompareFunction
{
    Always,
    Greater,
    GreaterEqual,
    Equal,
}

/// <summary>A pipeline's depth target, how it tests against it, and whether it writes it.</summary>
internal readonly record struct DepthState(GpuFormat Format, CompareFunction Compare, bool Write);

/// <summary>What a colour or alpha is multiplied by before the two are added.</summary>
internal enum BlendFactor
{
    Zero,
    One,
    SrcAlpha,
    OneMinusSrcAlpha,
}

/// <summary>
/// How a colour target adds what is drawn to what it held: the drawn colour times <see cref="SourceColor"/> plus the
/// held colour times <see cref="TargetColor"/>, and the same for alpha.
/// </summary>
internal readonly record struct BlendState(BlendFactor SourceColor, BlendFactor TargetColor, BlendFactor SourceAlpha, BlendFactor TargetAlpha)
{
    /// <summary>Premultiplied colour over what the target holds.</summary>
    public static BlendState Premultiplied => new(BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendFactor.One, BlendFactor.OneMinusSrcAlpha);
}

/// <summary>Which channels of a colour target a pipeline writes.</summary>
[Flags]
internal enum ColorWrites
{
    None = 0,
    Red = 1,
    Green = 2,
    Blue = 4,
    Alpha = 8,
    Color = Red | Green | Blue,
    All = Color | Alpha,
}

/// <summary>A colour target of a pipeline: its format, how it blends, if it does, and which channels it writes.</summary>
internal readonly record struct ColorTargetState(GpuFormat Format, BlendState? Blend = null, ColorWrites Writes = ColorWrites.All);

/// <summary>
/// A pipeline that draws triangles into <see cref="Targets"/>, reading <see cref="Vertices"/> from vertex buffers and
/// testing against <see cref="Depth"/> when it has one. Clip space is Vulkan's: y points down the screen, and depth
/// goes from 0 to 1.
/// </summary>
internal readonly ref struct RenderPipelineDescription
{
    public required ShaderId VertexShader { get; init; }

    public ShaderId FragmentShader { get; init; }

    public required ReadOnlySpan<ColorTargetState> Targets { get; init; }

    /// <summary>One layout per vertex buffer slot. Empty for a pipeline whose vertex shader makes its own corners.</summary>
    public ReadOnlySpan<VertexLayout> Vertices { get; init; }

    public DepthState? Depth { get; init; }

    public CullMode Cull { get; init; }

    /// <summary>
    /// Draws the three edges of each triangle as lines a pixel wide, and nothing inside them. Only for a device whose
    /// <see cref="GpuInfo.NoWireframeReason"/> is null, which WebGPU's never is.
    /// </summary>
    public bool Lines { get; init; }

    /// <summary>
    /// The values of the shaders' override constants, where value i is for constant_id i. A constant without one
    /// keeps its default from the shader.
    /// </summary>
    public ReadOnlySpan<uint> Overrides { get; init; }

    /// <summary>
    /// How many bytes of constants draws set, when that is more than the shaders read, as it is when draws share one
    /// block whatever shader they use. 0 is the most any of the shaders reads.
    /// </summary>
    public int ConstantsSize { get; init; }

    /// <inheritdoc cref="ComputePipelineDescription.Groups"/>
    public ReadOnlySpan<GroupLayoutId> Groups { get; init; }

    /// <summary>
    /// How many layers, from the pass's first, each draw renders to at once, with multiview; 0 or 1 is one. Only for
    /// a device whose <see cref="GpuAbilities.Multiview"/> is true, which WebGPU never is, and only in a pass over as many.
    /// </summary>
    public int Views { get; init; }
}

/// <summary>A pipeline that runs one compute shader.</summary>
internal readonly ref struct ComputePipelineDescription
{
    public required ShaderId Shader { get; init; }

    /// <summary>
    /// The layout of each group, from 0, made with <see cref="GpuDevice.CreateGroupLayout"/>, so one bind group can be
    /// set in every pipeline made with that layout. A default id, or a group past the end, is laid out from the
    /// shaders. Making the pipeline throws when a shader needs a binding the layout lacks.
    /// </summary>
    public ReadOnlySpan<GroupLayoutId> Groups { get; init; }
}

/// <summary>What a texture is for, as WebGPU's usages say. Every texture can be sampled.</summary>
[Flags]
internal enum TextureUsage
{
    None = 0,

    /// <summary>Drawn to by a render pass, as a colour or a depth target.</summary>
    RenderTarget = 1,

    /// <summary>Written by compute shaders. A texture only compute writes rests where it can be written and read without moving.</summary>
    Storage = 2,

    CopySource = 4,

    CopyDestination = 8,

    /// <summary>
    /// Sampled by shaders between the compute passes that write it, so a <see cref="Storage"/> texture with it rests
    /// ready to sample, and a pass that writes it moves it to where compute writes and back. Every texture can be sampled.
    /// </summary>
    Sampled = 16,
}

/// <summary>
/// A 2D texture <see cref="Width"/> by <see cref="Height"/>, with <see cref="Layers"/> layers of <see cref="Mips"/> mips
/// each. A <see cref="Cube"/> one can also be viewed as a cube, which needs six layers a cube. A <see cref="Volume"/> is
/// a 3D texture instead, whose <see cref="Layers"/> are its depth slices.
/// </summary>
internal readonly record struct TextureDescription(int Width, int Height, GpuFormat Format, TextureUsage Usage)
{
    public int Layers { get; init; } = 1;

    public int Mips { get; init; } = 1;

    public bool Cube { get; init; }

    /// <summary>A 3D texture of <see cref="Layers"/> slices, viewed only whole, as one 3D view.</summary>
    public bool Volume { get; init; }

    /// <summary>
    /// Rests where compute shaders read it between passes even without <see cref="TextureUsage.Storage"/>, as an atlas the
    /// blend copies into and lighting reads. On Vulkan that is the General layout; WebGPU has no layouts, so there it
    /// changes nothing.
    /// </summary>
    public bool Stored { get; init; }
}

/// <summary>What a buffer is for, as WebGPU's usages say.</summary>
[Flags]
internal enum BufferUsage
{
    None = 0,
    Vertex = 1,
    Index = 2,
    Uniform = 4,
    Storage = 8,

    /// <summary>Holds the arguments of indirect draws.</summary>
    Indirect = 16,
    CopySource = 32,

    /// <summary>Copied into, which <see cref="GpuDevice.WriteBuffer"/> needs.</summary>
    CopyDestination = 64,

    /// <summary>
    /// Written by the CPU in place, through <see cref="GpuDevice.Mapped"/>, such as a frame's slot of a ring the CPU
    /// fills every frame. Vulkan maps it; WebGPU has no buffer both mapped and read by shaders, so there the CPU fills a
    /// copy, and the bytes marked with <see cref="GpuDevice.MarkWritten"/> go with <c>queue.writeBuffer</c>. Not with
    /// <see cref="CopyDestination"/>.
    /// </summary>
    CpuWrites = 128,

    /// <summary>
    /// Read back by the CPU with <see cref="GpuDevice.Read(BufferId, Span{byte})"/>, after a copy into it. Only with
    /// <see cref="CopyDestination"/>, as WebGPU's <c>MAP_READ</c> is only with <c>COPY_DST</c>.
    /// </summary>
    CpuReads = 256,
}

/// <summary>A buffer of <see cref="Size"/> bytes in the GPU's own memory.</summary>
internal readonly record struct BufferDescription(long Size, BufferUsage Usage);

/// <summary>
/// A box of texels <see cref="CommandList.Copy(in TextureCopy, BufferId, int, int)"/> copies: a
/// <see cref="Width"/> by <see cref="Height"/> rectangle from (<see cref="X"/>, <see cref="Y"/>) of one mip, in
/// <see cref="Layers"/> layers from <see cref="FirstLayer"/>.
/// </summary>
internal readonly record struct TextureCopy(TextureId Texture, int Mip, int X, int Y, int Width, int Height, int FirstLayer, int Layers);

/// <summary>
/// Which mips and layers of a texture a view covers: <see cref="Mips"/> from <see cref="BaseMip"/> and
/// <see cref="Layers"/> from <see cref="BaseLayer"/>, where 0 means all that are left. A view of more than one layer is a
/// 2D array, and so is one layer when <see cref="Array"/> says. A <see cref="Cube"/> view is six layers a cube of a
/// texture made as a cube, sampled as one, or as a cube array when it covers more than one cube. A volume's only view
/// is its whole self. The default view covers the whole texture.
/// </summary>
internal readonly record struct ViewDescription(int BaseMip = 0, int Mips = 0, int BaseLayer = 0, int Layers = 0, bool Array = false)
{
    public bool Cube { get; init; }

    /// <summary>
    /// How many mips and layers the view covers of a texture made as <paramref name="made"/>, throwing, with why, when
    /// they fall outside it, a cube view isn't six layers a cube, or a view of a volume picks slices. A volume's view
    /// covers one layer, as Vulkan counts its slices as depth.
    /// </summary>
    public (int Mips, int Layers) CoverIn(in TextureDescription made)
    {
        if (made.Volume)
        {
            return (CoverVolume(made), 1);
        }

        int mips = Mips == 0 ? made.Mips - BaseMip : Mips;
        int layers = Layers == 0 ? made.Layers - BaseLayer : Layers;
        if (mips <= 0 || layers <= 0 || BaseMip + mips > made.Mips || BaseLayer + layers > made.Layers)
        {
            throw new ArgumentException(
                $"The view covers mips {BaseMip}+{mips} and layers {BaseLayer}+{layers}, " +
                $"but the texture has {made.Mips} mips and {made.Layers} layers.", "description");
        }

        CheckCube(made.Cube, layers);
        return (mips, layers);
    }

    private int CoverVolume(in TextureDescription made)
    {
        if (BaseLayer != 0 || Layers != 0 || Array || Cube)
        {
            throw new ArgumentException($"A view of a volume covers all of its {made.Layers} slices, as one 3D view, but this picks " +
                $"slices {BaseLayer}+{(Layers == 0 ? made.Layers - BaseLayer : Layers)}.", "description");
        }

        int mips = Mips == 0 ? made.Mips - BaseMip : Mips;
        if (mips <= 0 || BaseMip + mips > made.Mips)
        {
            throw new ArgumentException($"The view covers mips {BaseMip}+{mips}, but the volume has {made.Mips} mips.", "description");
        }

        return mips;
    }

    private void CheckCube(bool madeAsCube, int layers)
    {
        if (Cube && (!madeAsCube || layers % 6 != 0))
        {
            throw new ArgumentException($"A cube view is 6 layers a cube of a texture made as a cube, but this is {layers} layers of one made " +
                $"{(madeAsCube ? "as" : "not as")} a cube.", "description");
        }
    }
}

/// <summary>
/// Where <see cref="GpuDevice.WriteTexture"/> puts its bytes: rows <see cref="FirstRow"/> on of one mip of one layer,
/// <see cref="Rows"/> of them, where 0 means every row left.
/// </summary>
internal readonly record struct TextureWrite(int Mip = 0, int Layer = 0, int FirstRow = 0, int Rows = 0)
{
    /// <summary>
    /// How many rows the write covers in a texture made as <paramref name="made"/>, throwing, with why, when it falls
    /// outside the texture, splits a block row, or <paramref name="byteCount"/> is not the rows' size.
    /// </summary>
    public int RowsIn(in TextureDescription made, int byteCount)
    {
        if (!made.Usage.HasFlag(TextureUsage.CopyDestination))
        {
            throw new InvalidOperationException($"Only a texture made with {nameof(TextureUsage.CopyDestination)} can be written.");
        }

        int height = Math.Max(made.Height >> Mip, 1);
        int rows = Rows == 0 ? height - FirstRow : Rows;
        if (Mip < 0 || Mip >= made.Mips || Layer < 0 || Layer >= made.Layers || FirstRow < 0 || rows <= 0 || FirstRow + rows > height)
        {
            throw new ArgumentException(
                $"Mip {Mip} of layer {Layer}, rows {FirstRow} to {FirstRow + rows}, is outside a texture of {made.Mips} mips and " +
                $"{made.Layers} layers whose mip {Mip} has {height} rows.", "write");
        }

        CheckBlocks(made.Format, rows, height);
        CheckSize(made, rows, byteCount);
        return rows;
    }

    private void CheckBlocks(GpuFormat format, int rows, int height)
    {
        int block = GpuFormats.BlockRows(format);
        if (FirstRow % block != 0 || (rows % block != 0 && FirstRow + rows != height))
        {
            throw new ArgumentException(
                $"{format} is in blocks of {block} rows, so a band starts on one and holds whole ones unless it reaches the " +
                $"bottom, but rows {FirstRow} to {FirstRow + rows} were given.", "write");
        }
    }

    private void CheckSize(in TextureDescription made, int rows, int byteCount)
    {
        int width = Math.Max(made.Width >> Mip, 1);
        int size = GpuFormats.Size(made.Format, width, rows);
        if (byteCount != size)
        {
            throw new ArgumentException(
                $"Rows {FirstRow} to {FirstRow + rows} of mip {Mip} are {width} wide in {made.Format}, which is {size} bytes, " +
                $"but {byteCount} were given.", "bytes");
        }
    }
}
