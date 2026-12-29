using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What <see cref="ParticlePass"/> keeps for one view: the group over its depth, its camera's axes, and the frame's
/// particles sorted for its camera, in a buffer for each frame in flight. The buffers start small and grow with the
/// particles, as most pictures show few.
/// </summary>
internal sealed class ParticleView(GpuDevice gpu, int framesInFlight, SamplerId sampler) : IDisposable
{
    private const int FirstRoom = 256;

    private static readonly int ParticleSize = Marshal.SizeOf<Particle>();

    private readonly FrameBuffers _vertices = new(gpu, framesInFlight, (long)FirstRoom * ParticleSize, BufferUsage.Vertex);
    private readonly ParticleOrder _order = new();
    private ParticlePass.CameraConstants _camera;

    /// <summary>What the particles read: the view's depth, the shadow map and the sky.</summary>
    public ImageGroup Group { get; } = new(gpu, sampler);

    /// <summary>The camera's axes, which turn each particle to face the screen.</summary>
    public ref readonly ParticlePass.CameraConstants Camera => ref _camera;

    /// <summary>This frame's particles as uploaded, furthest first.</summary>
    public ReadOnlySpan<Particle> Sorted => _order.Sorted;

    /// <summary>The buffer that holds <see cref="Sorted"/> for a frame slot.</summary>
    public BufferId Vertices(int frameIndex) => _vertices[frameIndex];

    /// <summary>
    /// Copies as many of the frame's particles as fit in one frame to the GPU, furthest first for a camera at
    /// <paramref name="eye"/>, and keeps the camera's axes, which the view matrix holds in its columns. The GPU must be
    /// done with the slot's last frame.
    /// </summary>
    public void Upload(int frameIndex, ReadOnlySpan<Particle> particles, in Matrix4x4 view, Vector3 eye)
    {
        var forward = -new Vector3(view.M13, view.M23, view.M33);
        _camera = new ParticlePass.CameraConstants
        {
            Right = new Vector4(view.M11, view.M21, view.M31, 0f),
            Up = new Vector4(view.M12, view.M22, view.M32, 0f),
            Forward = new Vector4(forward, 0f),
        };
        var sorted = _order.Sort(particles, eye, forward);
        long bytes = (long)sorted.Length * ParticleSize;
        if (_vertices.Size(frameIndex) < bytes)
        {
            _vertices.Grow(frameIndex, (long)BitOperations.RoundUpToPowerOf2((uint)sorted.Length) * ParticleSize);
        }

        _vertices.Write(frameIndex, sorted);
    }

    public void Dispose()
    {
        _vertices.Dispose();
        Group.Dispose();
    }
}
