using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The grade baked into a table: grade_lut.comp works out, for <see cref="Size"/> cubed levels of light, what the grade,
/// the curve, the tones and the artist's table make of each, and the tonemap reads it once a pixel. It bakes only when
/// what goes into it changes, compared on the CPU, so a still grade costs one look-up a pixel and nothing else. The
/// artists' tables it reads are in <see cref="Luts"/>. See "The grade's table" in docs/design/post-processing.md.
/// </summary>
internal sealed class GradeLut : IDisposable
{
    /// <summary>The table's cells a side. Must match GRADE_LUT_SIZE in grade_lut.glsl.</summary>
    public const int Size = 64;

    // Must match local_size in grade_lut.comp.
    private const int GroupSize = 4;

    /// <summary>The artists' tables <see cref="RendererLuts.Create"/> made, and the neutral one.</summary>
    public readonly ColorLuts Luts;

    // The table for the tonemap, as one sampled 3D texture at binding 0 of a one-texture group.
    private readonly ImageGroup _read;

    private readonly GpuDevice _gpu;
    private readonly Func<int> _shaderReloads;
    private readonly CellVolume _table;
    private readonly ComputePass _bake;

    // One group a frame slot, as the artist's table the bake reads can change between bakes.
    private readonly ImageGroup[] _bakeGroups = new ImageGroup[FrameRing.Count];

    // Nothing is baked to begin with, and its reload count of 0 matches no wanted bake, which counts from 1.
    private BakeKey _baked;
    private BakeKey _wanted;
    private int _slot;
    private bool _enabled;

    /// <summary>
    /// The table and its bake. The tonemap reads it through <see cref="ReadGroup"/>; the bake shares the frame's group
    /// layout. <paramref name="shaderReloads"/> counts the live shader reloads, after which the table bakes again.
    /// </summary>
    public GradeLut(GpuDevice device, DescriptorKit kit, Func<int> shaderReloads)
    {
        var gpu = device;
        _gpu = gpu;
        _shaderReloads = shaderReloads;
        Luts = new ColorLuts(device);
        _table = new CellVolume(device, (Size, Size, Size), new Vector4(0f, 0f, 0f, 1f));

        _read = new ImageGroup(gpu, kit.Linear);
        _read.Make(kit.GradeGroup, [new GroupImage("gradeTable", _table.Id, Use: GroupImageUse.Stored)]);

        _bake = new ComputePass(gpu, "grade_lut.comp", [kit.FrameGroup, default]);
        for (int slot = 0; slot < FrameRing.Count; slot++)
        {
            _bakeGroups[slot] = new ImageGroup(gpu, kit.Linear);
        }
    }

    /// <summary>The table for the tonemap, as one sampled 3D texture at binding 0 of a one-texture group.</summary>
    public BindGroupId ReadGroup => _read.Id;

    /// <summary>How many times the table has been baked, for tests that check it bakes only on a change.</summary>
    public int Bakes { get; private set; }

    /// <summary>
    /// Takes the grade frame slot <paramref name="slot"/> draws with, as <see cref="PostGrade.Without"/> left it. Throws,
    /// with nothing recorded yet, when its table wasn't made by <see cref="ColorLuts.Create"/>.
    /// </summary>
    public void Take(in PostSettings post, int slot)
    {
        _enabled = post.Tonemapper != Tonemapper.None;
        if (!_enabled)
        {
            return;
        }

        ViewId lut = Luts.View(post.Grade.Lut);
        var (lift, gain) = PostGrade.Tint(post);
        _wanted = new BakeKey
        {
            Tone = PostGrade.Tone(post),
            // Only contrast and saturation: exposure, the vignette and the bloom are worked out a pixel at a time.
            Grade = new Vector4(0f, 1f + post.Contrast, 1f + post.Saturation, 0f),
            Lift = lift with { W = 0f },
            Gain = gain,
            Lut = lut.Value,
            Reloads = _shaderReloads() + 1,
        };
        _slot = slot;
    }

    /// <summary>
    /// Destroys an artist's table through <see cref="ColorLuts.Destroy"/> and forgets the last bake, so a table made
    /// later whose view has the same handle still bakes.
    /// </summary>
    public void DestroyLut(ColorLut lut, RetiredSlot retired)
    {
        Luts.Destroy(lut, retired);
        _baked = default;
    }

    /// <summary>
    /// Bakes the table again when what <see cref="Take"/> took differs from the last bake, before the tonemap reads it.
    /// It waits on the GPU for nothing: the bake is a compute pass, which comes after the last frame's reads.
    /// </summary>
    public void Record(CommandList list, BindGroupId frameSet)
    {
        _wanted.Reloads = _shaderReloads() + 1;
        if (!_enabled || BakeKey.Same(_wanted, _baked))
        {
            return;
        }

        // The slot's last frame is done by now, so its group is free to be made again.
        var group = _bakeGroups[_slot];
        group.Make(_bake.Pipeline, 1,
        [
            new GroupImage("grade", _table.Id, Use: GroupImageUse.Written),
            new GroupImage("artistLut", new ViewId(_wanted.Lut), Use: GroupImageUse.Stored),
        ]);

        const int groups = (Size + GroupSize - 1) / GroupSize;
        _bake.Record(list, [frameSet, group.Id], [], (groups, groups, groups));
        _baked = _wanted;
        Bakes++;
    }

    public void Dispose()
    {
        foreach (var group in _bakeGroups)
        {
            group.Dispose();
        }

        _read.Dispose();
        _bake.Dispose();
        _table.Dispose();
        Luts.Dispose();
    }

    /// <summary>Everything the bake reads, so the same bytes mean the same table.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BakeKey
    {
        public FrameToneBlock Tone;
        public Vector4 Grade;
        public Vector4 Lift;
        public Vector4 Gain;
        public int Lut;
        // A shader reloaded while the game runs makes a new pipeline, which must bake again.
        public int Reloads;

        public static bool Same(in BakeKey a, in BakeKey b) =>
            MemoryMarshal.AsBytes(new ReadOnlySpan<BakeKey>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<BakeKey>(in b)));
    }
}
