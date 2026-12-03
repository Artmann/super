using System.Numerics;
using Rendition.Vulkan;
using static Rendition.LightBakeBinary;

namespace Rendition;

/// <summary>How a <see cref="LightBakePage"/>'s pixels are stored. The baker writes the first two; the cooker rewrites pages as the others.</summary>
public enum LightBakePageFormat : byte
{
    Rgba16f = 0,
    Rgba8 = 1,
    Bc6h = 2,
    Bc7 = 3,
}

/// <summary>
/// How a .lightbake file compresses its pages' pixels. The baker writes Brotli, which packs smaller; the cooker writes
/// Deflate for the web, since the browser's .NET has no Brotli.
/// </summary>
public enum LightBakePacking : byte
{
    Brotli = 0,
    Deflate = 1,
}

/// <summary>One image of a bake: <paramref name="Pixels"/> are the bytes of <paramref name="Format"/>, not compressed.</summary>
public sealed record LightBakePage(int Width, int Height, LightBakePageFormat Format, byte[] Pixels);

/// <summary>What a bake found out about itself, kept so a tool can show it without baking again.</summary>
/// <param name="LightsWithoutChannel">The <see cref="LocalLight.Key"/>s of Mixed lights that found no shadow mask channel.</param>
/// <param name="InvalidTexelShare">The share of lightmap texels that no ray found a front face for, 0 to 1.</param>
/// <param name="Samples">The rays shot for each texel.</param>
/// <param name="Time">How long the bake took.</param>
public sealed record LightBakeReport(
    IReadOnlyList<int> LightsWithoutChannel, float InvalidTexelShare, int Samples, TimeSpan Time);

/// <summary>
/// A chunk's transfer: how much sky and sun light reaches each lightmap texel, as the four L1 spherical harmonic
/// coefficients (see <see cref="ShL1"/>) in each texel of an RGBA16F page, so the light can be put together at run time
/// from the sky and sun of the moment. The sun's coefficients are one set shared by every colour, and <paramref name="SunTint"/>
/// scales them per texel: its RGB is the tint divided by its largest channel, and <paramref name="Sun"/> holds that
/// channel's share.
/// </summary>
/// <param name="SkyRed">The sky's transfer for red, RGBA16F.</param>
/// <param name="SkyGreen">The sky's transfer for green, RGBA16F.</param>
/// <param name="SkyBlue">The sky's transfer for blue, RGBA16F.</param>
/// <param name="Sun">The sun's transfer shared by all three colours, RGBA16F.</param>
/// <param name="SunTint">The per texel RGB tint of the sun's transfer, RGBA8.</param>
public sealed record LightBakeTransfer(
    LightBakePage SkyRed, LightBakePage SkyGreen, LightBakePage SkyBlue, LightBakePage Sun, LightBakePage SunTint);

/// <summary>
/// A baked space or chunk on disk: the four hashes it was made from, where each draw sits on the lightmap pages, the
/// pages themselves and the shadow mask channels. A chunk also has its <see cref="Transfer"/>, and may have no plain light.
/// See "The .lightbake file" in docs/design/bakes.md.
/// </summary>
/// <param name="Irradiance">The irradiance pages, or null for a chunk with no Baked or Mixed light and no glowing surface. A space always has them.</param>
/// <param name="Direction">The direction pages, null exactly when <paramref name="Irradiance"/> is.</param>
public sealed record LightBakeFile(
    BakeInputs Inputs, BakeQuality Quality,
    IReadOnlyList<(ulong BakeId, LightmapRect Rect)> Draws,
    IReadOnlyList<LightBakePage>? Irradiance, IReadOnlyList<LightBakePage>? Direction, IReadOnlyList<LightBakePage> Mask,
    LightBakePage? ProbeIrradiance, LightBakePage? ProbeDepth, ProbeVolumeSettings? Probes,
    IReadOnlyList<(int LightKey, int Channel)> Channels, LightBakeReport Report)
{
    public const uint Magic = 0x4B41424C; // "LBAK"
    public const int Version = 3;

    /// <summary>
    /// The oldest version <see cref="Read"/> takes. Version 1 has no transfer and no chunk channels, and always has a plain
    /// light. Versions 1 and 2 have no packing byte, and their pages are Brotli.
    /// </summary>
    public const int OldestVersion = 1;

    // magic 4, version 4, four hashes 32, quality 1.
    private const int HeaderSize = 41;

    private const byte HasProbeIrradiance = 1;
    private const byte HasProbeDepth = 2;
    private const byte HasProbes = 4;
    private const byte HasTransfer = 8;
    private const byte HasPlainLight = 16;

    /// <summary>Only for a chunk: its sky and sun transfer. Null for a space.</summary>
    public LightBakeTransfer? Transfer { get; init; }

    /// <summary>
    /// Only for a chunk: which mask channel each light has, keyed by the light's chunk-space hash
    /// (<see cref="BakeInputHash.Light"/> with the chunk's transform), which every copy of a chunk shares, unlike the
    /// game's light key. A space uses <see cref="Channels"/>.
    /// </summary>
    public IReadOnlyList<(ulong LightHash, int Channel)> ChunkChannels { get; init; } = [];

    /// <summary>
    /// The file as bytes: an uncompressed header, the packing, then the rest with each page's pixels compressed as
    /// <paramref name="packing"/> says.
    /// </summary>
    public byte[] ToBytes(LightBakePacking packing = LightBakePacking.Brotli)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            WriteHeader(writer);
            writer.Write((byte)packing);
            WriteList(writer, Draws, WriteDraw);
            writer.Write(PresentFlags());
            WriteImages(writer, packing);
            WriteList(writer, Channels, (w, c) =>
            {
                w.Write(c.LightKey);
                w.Write(c.Channel);
            });
            WriteList(writer, ChunkChannels, (w, c) =>
            {
                w.Write(c.LightHash);
                w.Write(c.Channel);
            });
            WriteList(writer, Report.LightsWithoutChannel, (w, key) => w.Write(key));
            writer.Write(Report.InvalidTexelShare);
            writer.Write(Report.Samples);
            writer.Write(Report.Time.Ticks);
        }

        return stream.ToArray();
    }

    private void WriteHeader(BinaryWriter writer)
    {
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(Inputs.Draws);
        writer.Write(Inputs.Lights);
        writer.Write(Inputs.Environment);
        writer.Write(Inputs.Settings);
        writer.Write((byte)Quality);
    }

    private static void WriteDraw(BinaryWriter writer, (ulong BakeId, LightmapRect Rect) draw)
    {
        writer.Write(draw.BakeId);
        writer.Write(draw.Rect.Page);
        writer.Write(draw.Rect.Scale.X);
        writer.Write(draw.Rect.Scale.Y);
        writer.Write(draw.Rect.Offset.X);
        writer.Write(draw.Rect.Offset.Y);
    }

    // Which of the optional parts follow. Throws when only one of irradiance and direction is there.
    private byte PresentFlags()
    {
        if ((Irradiance is null) != (Direction is null))
        {
            throw new InvalidOperationException("A bake has both its irradiance and direction pages or neither.");
        }

        byte present = 0;
        present |= Irradiance is null ? (byte)0 : HasPlainLight;
        present |= ProbeIrradiance is null ? (byte)0 : HasProbeIrradiance;
        present |= ProbeDepth is null ? (byte)0 : HasProbeDepth;
        present |= Probes is null ? (byte)0 : HasProbes;
        present |= Transfer is null ? (byte)0 : HasTransfer;
        return present;
    }

    // The pages and the probe volume, in the order the flags name them.
    private void WriteImages(BinaryWriter writer, LightBakePacking packing)
    {
        if (Irradiance is not null && Direction is not null)
        {
            WritePages(writer, Irradiance, packing);
            WritePages(writer, Direction, packing);
        }

        WritePages(writer, Mask, packing);
        if (ProbeIrradiance is not null)
        {
            WritePage(writer, ProbeIrradiance, packing);
        }

        if (ProbeDepth is not null)
        {
            WritePage(writer, ProbeDepth, packing);
        }

        if (Probes is { } probes)
        {
            WriteProbes(writer, probes);
        }

        if (Transfer is { } transfer)
        {
            WritePage(writer, transfer.SkyRed, packing);
            WritePage(writer, transfer.SkyGreen, packing);
            WritePage(writer, transfer.SkyBlue, packing);
            WritePage(writer, transfer.Sun, packing);
            WritePage(writer, transfer.SunTint, packing);
        }
    }

    private static void WriteProbes(BinaryWriter writer, ProbeVolumeSettings probes)
    {
        writer.Write(probes.Min.X);
        writer.Write(probes.Min.Y);
        writer.Write(probes.Min.Z);
        writer.Write(probes.Max.X);
        writer.Write(probes.Max.Y);
        writer.Write(probes.Max.Z);
        writer.Write(probes.Spacing);
    }

    /// <summary>
    /// Reads a whole file. Throws <see cref="InvalidDataException"/> for a wrong magic or version, for cut-off bytes,
    /// and for a page larger than any bake makes: a lightmap page over <see cref="LightmapLayout.PageSize"/> a side, or
    /// a probe atlas over the size that holds <see cref="BakeFiles.MaxSpaceProbes"/> probes.
    /// </summary>
    public static LightBakeFile Read(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        try
        {
            return ReadFile(reader, stream);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException(
                $"The .lightbake file is cut off: it ends at byte {stream.Length} before all its parts were read.");
        }
    }

    private static LightBakeFile ReadFile(BinaryReader reader, MemoryStream stream)
    {
        var (inputs, quality, version) = ReadHeader(reader);
        var packing = version >= 3 ? ReadPacking(reader) : LightBakePacking.Brotli;
        var draws = ReadList(reader, stream, 28, "draws", ReadDraw);
        var (present, irradiance, direction, mask) = ReadLightmapPages(reader, stream, version, packing);
        var probeIrradiance = (present & HasProbeIrradiance) != 0
            ? ReadPage(reader, stream, packing, BakedProbeAtlas.IrradianceAtlasSize, "probe irradiance atlas")
            : null;
        var probeDepth = (present & HasProbeDepth) != 0
            ? ReadPage(reader, stream, packing, BakedProbeAtlas.DepthAtlasSize, "probe depth atlas")
            : null;
        var probes = (present & HasProbes) != 0 ? ReadProbes(reader) : (ProbeVolumeSettings?)null;
        var transfer = (present & HasTransfer) != 0 ? ReadTransfer(reader, stream, packing) : null;
        var channels = ReadList(reader, stream, 8, "channels", r => (r.ReadInt32(), r.ReadInt32()));
        var chunkChannels = version >= 2
            ? ReadList(reader, stream, 12, "chunk channels", r => (r.ReadUInt64(), r.ReadInt32()))
            : [];
        var unassigned = ReadList(reader, stream, 4, "lights without a channel", r => r.ReadInt32());
        var report = new LightBakeReport(
            unassigned, reader.ReadSingle(), reader.ReadInt32(), TimeSpan.FromTicks(reader.ReadInt64()));

        return new LightBakeFile(
            inputs, quality, draws, irradiance, direction, mask, probeIrradiance, probeDepth, probes, channels,
            report)
        {
            Transfer = transfer,
            ChunkChannels = chunkChannels,
        };
    }

    private static (ulong, LightmapRect) ReadDraw(BinaryReader reader)
    {
        var bakeId = reader.ReadUInt64();
        var page = reader.ReadInt32();
        var scale = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        var offset = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        return (bakeId, new LightmapRect(page, scale, offset));
    }

    // Version 1 has the flags after the mask pages and always has a plain light. Version 2 has them first, as whether
    // the irradiance and direction pages follow depends on them.
    private static (byte Present, List<LightBakePage>? Irradiance, List<LightBakePage>? Direction, List<LightBakePage> Mask)
        ReadLightmapPages(BinaryReader reader, MemoryStream stream, int version, LightBakePacking packing)
    {
        byte present = version >= 2 ? reader.ReadByte() : (byte)0;
        List<LightBakePage>? irradiance = null;
        List<LightBakePage>? direction = null;
        if (version < 2 || (present & HasPlainLight) != 0)
        {
            irradiance = ReadPages(reader, stream, packing);
            direction = ReadPages(reader, stream, packing);
        }

        var mask = ReadPages(reader, stream, packing);
        if (version < 2)
        {
            present = reader.ReadByte();
        }

        return (present, irradiance, direction, mask);
    }

    private static ProbeVolumeSettings ReadProbes(BinaryReader reader)
    {
        var min = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var max = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return new ProbeVolumeSettings(min, max, reader.ReadSingle());
    }

    private static LightBakeTransfer ReadTransfer(BinaryReader reader, MemoryStream stream, LightBakePacking packing)
    {
        LightBakePage Next() => ReadPage(reader, stream, packing, LightmapLayout.PageSize, "transfer page");
        return new LightBakeTransfer(Next(), Next(), Next(), Next(), Next());
    }

    private static LightBakePacking ReadPacking(BinaryReader reader)
    {
        var packing = reader.ReadByte();
        if (!Enum.IsDefined((LightBakePacking)packing))
        {
            throw new InvalidDataException($"The .lightbake packing is wrong: found {packing}, expected 0 (Brotli) or 1 (Deflate).");
        }

        return (LightBakePacking)packing;
    }

    /// <summary>Reads only the header, so a freshness check never inflates a page. Throws like <see cref="Read"/> for a wrong magic or version.</summary>
    public static BakeInputs ReadInputs(ReadOnlySpan<byte> bytes) => ReadInputsAndQuality(bytes).Inputs;

    /// <summary>Reads only the header's inputs and quality. Throws like <see cref="ReadInputs"/>.</summary>
    internal static (BakeInputs Inputs, BakeQuality Quality) ReadInputsAndQuality(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes[..Math.Min(bytes.Length, HeaderSize)].ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        try
        {
            var header = ReadHeader(reader);
            return (header.Inputs, header.Quality);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException(
                $"The .lightbake header is cut off: the file is {stream.Length} bytes and the header takes {HeaderSize}.");
        }
    }

    private static (BakeInputs Inputs, BakeQuality Quality, int Version) ReadHeader(BinaryReader reader)
    {
        var magic = reader.ReadUInt32();
        if (magic != Magic)
        {
            throw new InvalidDataException(
                $"The .lightbake magic is wrong: found 0x{magic:X8}, expected 0x{Magic:X8}.");
        }

        var version = reader.ReadInt32();
        if (version < OldestVersion || version > Version)
        {
            throw new InvalidDataException(
                $"The .lightbake version is wrong: found {version}, but this reads versions {OldestVersion} to {Version}.");
        }

        var inputs = new BakeInputs(reader.ReadUInt64(), reader.ReadUInt64(), reader.ReadUInt64(), reader.ReadUInt64());
        var quality = reader.ReadByte();
        if (!Enum.IsDefined((BakeQuality)quality))
        {
            throw new InvalidDataException($"The .lightbake quality is wrong: found {quality}, expected 0 or 1.");
        }

        return (inputs, (BakeQuality)quality, version);
    }

    private static void WritePages(BinaryWriter writer, IReadOnlyList<LightBakePage> pages, LightBakePacking packing)
    {
        WriteList(writer, pages, (w, page) => WritePage(w, page, packing));
    }

    private static List<LightBakePage> ReadPages(BinaryReader reader, MemoryStream stream, LightBakePacking packing)
    {
        return ReadList(reader, stream, 17, "pages", r => ReadPage(r, stream, packing, LightmapLayout.PageSize, "lightmap page"));
    }
}
