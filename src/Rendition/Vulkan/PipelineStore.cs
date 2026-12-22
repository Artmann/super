using System.Buffers.Binary;
using Rendition.Gpu;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// What every pipeline is built through. The driver's pipeline cache holds what it built on earlier runs, kept in a
/// file so the next start builds them faster. A file another GPU or driver wrote, or one that's damaged, is left out,
/// so the run starts with an empty cache instead. The file is written again when the device goes, if a pipeline was
/// added. Without a file it's an empty cache that lasts as long as the device.
/// </summary>
internal sealed unsafe class PipelineStore : IDisposable
{
    /// <summary>The size of <c>VkPipelineCacheHeaderVersionOne</c>, which every pipeline cache's data starts with.</summary>
    private const int HeaderSize = 32;

    private readonly Vk _api;
    private readonly Device _device;
    private readonly string? _file;
    private readonly byte[] _loaded;

    public PipelineStore(Vk api, PhysicalDevice physicalDevice, Device device, string? file, bool liveShaders)
    {
        Live = liveShaders ? [] : null;
        _api = api;
        _device = device;
        _file = file;
        api.GetPhysicalDeviceProperties(physicalDevice, out var properties);
        byte[] read = file is null ? [] : Read(file);
        _loaded = Matches(read, properties.VendorID, properties.DeviceID, new ReadOnlySpan<byte>(properties.PipelineCacheUuid, (int)Vk.UuidSize))
            ? read
            : [];
        fixed (byte* data = _loaded)
        {
            var info = new PipelineCacheCreateInfo
            {
                SType = StructureType.PipelineCacheCreateInfo,
                InitialDataSize = (nuint)_loaded.Length,
                PInitialData = data,
            };
            PipelineCache handle;
            api.CreatePipelineCache(device, &info, null, &handle).Check();
            Handle = handle;
        }
    }

    /// <summary>The cache every pipeline is built through.</summary>
    public PipelineCache Handle { get; }

    /// <summary>
    /// The threads pipelines are built on: half the CPU's, and 7 at most. The thread that starts the game has the rest
    /// of the renderer to make, and on a CPU with 16 threads, 15 of them building made the first frame later than 7 did.
    /// </summary>
    public BackgroundBuilds Builds { get; } = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 7));

    /// <summary>
    /// Every pipeline there is, with <see cref="RendererOptions.LiveShaders"/>, so a changed shader can find the
    /// ones to build again. Null otherwise, and then pipelines keep nothing.
    /// </summary>
    public HashSet<LivePipeline>? Live { get; }

    /// <summary>How many bytes of an earlier run's cache this one started from: zero when there was none to use.</summary>
    public int LoadedBytes => _loaded.Length;

    /// <summary>
    /// Whether <paramref name="data"/> is a cache this GPU and driver can start from: its header names the same
    /// vendor, device and cache UUID, which a driver changes when its pipelines change. Drivers check that too, but not
    /// every one checks well, so a file from another machine or driver never reaches them.
    /// </summary>
    internal static bool Matches(ReadOnlySpan<byte> data, uint vendor, uint device, ReadOnlySpan<byte> uuid) =>
        data.Length > HeaderSize
        && BinaryPrimitives.ReadUInt32LittleEndian(data) == HeaderSize
        && BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) == (uint)PipelineCacheHeaderVersion.One
        && BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) == vendor
        && BinaryPrimitives.ReadUInt32LittleEndian(data[12..]) == device
        && data.Slice(16, (int)Vk.UuidSize).SequenceEqual(uuid);

    public void Dispose()
    {
        // Builds go through the cache and the device, so none may still run when those go.
        Builds.Dispose();
        if (_file is not null)
        {
            Save(_file);
        }

        _api.DestroyPipelineCache(_device, Handle, null);
    }

    /// <summary>Writes the cache when it holds more than it started with, through a file of its own so a reader never sees half.</summary>
    private void Save(string file)
    {
        nuint size;
        _api.GetPipelineCacheData(_device, Handle, &size, null).Check();
        byte[] data = new byte[size];
        fixed (byte* bytes = data)
        {
            _api.GetPipelineCacheData(_device, Handle, &size, bytes).Check();
        }

        if (data.AsSpan(0, (int)size).SequenceEqual(_loaded))
        {
            return;
        }

        // Losing the cache only makes the next start slower, so a folder that can't be written is no reason to stop.
        string temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            File.WriteAllBytes(temporary, data[..(int)size]);
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
        }
    }

    private static byte[] Read(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllBytes(file) : [];
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
