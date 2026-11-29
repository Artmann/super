using System.Numerics;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// What Graphics.Lighting.EnvironmentLight off gives every side: the irradiance cube's average, the sky's average soft
/// light, since each face's middle already gathers the half of the sky it faces; and the reflections' average at their
/// roughest level. <see cref="Record"/> copies the face middles into a buffer the CPU reads back through the GPU layer,
/// so the shaders read one colour instead of six lookups a pixel. While a read is out nothing copies into the buffer, so
/// a copy asked for then is owed until it ends.
/// </summary>
internal sealed class EnvironmentFlat : IDisposable
{
    private readonly VulkanGpu _gpu;
    private readonly BufferId _read;
    private readonly byte[] _bytes = new byte[2 * CubeCentres.Bytes];
    private readonly CommandList _list = new();
    private readonly CubeLevel _irradiance;
    private readonly CubeLevel _roughest;
    private (Vector3 Irradiance, Vector3 Reflection) _value;
    private bool _reading;

    /// <summary>Reads the middles of <paramref name="irradiance"/> and <paramref name="roughest"/>, the roughest reflections.</summary>
    public EnvironmentFlat(VulkanGpu gpu, CubeLevel irradiance, CubeLevel roughest)
    {
        _gpu = gpu;
        _irradiance = irradiance;
        _roughest = roughest;
        _read = gpu.CreateBuffer(new BufferDescription(_bytes.Length, BufferUsage.CpuReads | BufferUsage.CopyDestination));
    }

    /// <summary>The colours of the last copy read back: black until the first is.</summary>
    public (Vector3 Irradiance, Vector3 Reflection) Value
    {
        get
        {
            Collect();
            return _value;
        }
    }

    /// <summary>Whether a copy was asked for while a read was out, which the next <see cref="Record"/> makes.</summary>
    public bool Owed { get; private set; }

    /// <summary>
    /// Records the copy of both levels' face middles, after the work that drew them, and asks for them back; or, while
    /// the last copy is still being read, owes it.
    /// </summary>
    public void Record(CommandBuffer cmd)
    {
        Collect();
        if (_reading)
        {
            Owed = true;
            return;
        }

        _list.Reset();
        CubeCentres.Copy(_list, _irradiance, _read, 0);
        CubeCentres.Copy(_list, _roughest, _read, CubeCentres.Bytes);
        _gpu.Bridge.Play(_list, cmd);
        // Asks for the bytes as they are once this frame has run.
        _reading = !_gpu.ReadBuffer(_read, _bytes);
        Owed = false;
    }

    public void Dispose() => _gpu.Destroy(_read);

    // Takes the copy being read once it is there.
    private void Collect()
    {
        if (!_reading || !_gpu.ReadBuffer(_read, _bytes))
        {
            return;
        }

        _reading = false;
        var bytes = _bytes.AsSpan();
        _value = (CubeCentres.Mean(bytes[..CubeCentres.Bytes]), CubeCentres.Mean(bytes[CubeCentres.Bytes..]));
    }
}
