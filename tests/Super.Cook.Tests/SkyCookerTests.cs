using System.Numerics;
using System.Text;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Rendition;
using Super.Testing;

namespace Super.Cook.Tests;

public sealed class SkyCookerTests
{
    [Fact]
    public void A_uniform_image_gives_uniform_faces_at_every_level_and_no_sun()
    {
        var color = new Vector3(0.5f, 0.25f, 0.125f);
        var sky = SkyCooker.FromEquirect(Equirect(64, 32, _ => color), 64, 32, faceSize: 8);

        Assert.Equal(6, sky.Faces.Length);
        foreach (var face in sky.Faces)
        {
            Assert.Equal(TextureFormat.Rgba16f, face.Format);
            Assert.Equal(4, face.Mips.Length); // 8, 4, 2, 1.
            foreach (var mip in face.Mips)
            {
                foreach (var texel in Texels(mip))
                {
                    Assert.Equal(color.X, texel.X, 0.002f);
                    Assert.Equal(color.Y, texel.Y, 0.002f);
                    Assert.Equal(color.Z, texel.Z, 0.002f);
                }
            }
        }

        Assert.Equal(Vector3.Zero, sky.SunRadiance);
        Assert.Equal(Vector3.Zero, sky.SunDirection);
    }

    [Fact]
    public void Faces_are_laid_out_as_Vulkan_samples_a_cube()
    {
        // Red towards +X, green towards -Z (the middle of the image), blue up.
        static Vector3 Paint(Vector3 d) => new(MathF.Max(d.X, 0f), MathF.Max(-d.Z, 0f), MathF.Max(d.Y, 0f));
        var sky = SkyCooker.FromEquirect(Equirect(256, 128, Paint), 256, 128, faceSize: 16);

        AssertNear(new Vector3(1f, 0f, 0f), Centre(sky.Faces[0]), 0.08f);
        AssertNear(Vector3.Zero, Centre(sky.Faces[1]), 0.08f);
        AssertNear(new Vector3(0f, 0f, 1f), Centre(sky.Faces[2]), 0.08f);
        AssertNear(Vector3.Zero, Centre(sky.Faces[4]), 0.08f);
        AssertNear(new Vector3(0f, 1f, 0f), Centre(sky.Faces[5]), 0.08f);

        // Vulkan stores the -Z face with its first column towards +X and its last towards -X.
        var minusZ = Texels(sky.Faces[5].Mips[0]).ToArray();
        Assert.True(minusZ[8 * 16 + 0].X > 0.5f, $"first column of -Z is {minusZ[8 * 16 + 0]}");
        Assert.True(minusZ[8 * 16 + 15].X < 0.01f, $"last column of -Z is {minusZ[8 * 16 + 15]}");
    }

    [Fact]
    public void The_sun_is_taken_out_of_the_faces_and_kept_as_a_disc_with_its_light()
    {
        const int width = 512, height = 256;
        var background = new Vector3(0.2f, 0.3f, 0.4f);
        var sunColor = new Vector3(4000f, 3000f, 2000f);

        // A small bright patch at u = 0.75, v = 0.25: 45 degrees up, towards +X.
        var pixels = Equirect(width, height, _ => background);
        var sunPixels = new List<(int X, int Y)>();
        for (int y = 63; y <= 64; y++)
        {
            for (int x = 383; x <= 384; x++)
            {
                Set(pixels, width, x, y, sunColor);
                sunPixels.Add((x, y));
            }
        }

        var sky = SkyCooker.FromEquirect(pixels, width, height, faceSize: 32);

        var expected = Vector3.Normalize(new Vector3(1f, 1f, 0f));
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(sky.SunDirection, expected), -1f, 1f));
        Assert.True(angle < 0.01f, $"sun at {sky.SunDirection}, {angle} radians from {expected}");

        // The faces keep only the background, with no trace of the sun.
        foreach (var face in sky.Faces)
        {
            foreach (var texel in Texels(face.Mips[0]))
            {
                AssertNear(background, texel, 0.01f);
            }
        }

        // The disc gives back the light the faces lost: (sun - background) over the patch's solid angle.
        var lost = Vector3.Zero;
        foreach (var (_, y) in sunPixels)
        {
            float theta = (y + 0.5f) / height * MathF.PI;
            float solidAngle = 2f * MathF.PI / width * (MathF.PI / height) * MathF.Sin(theta);
            lost += (sunColor - background) * solidAngle;
        }

        float discSolidAngle = 2f * MathF.PI * (1f - sky.SunCosine);
        AssertNear(lost, sky.SunRadiance * discSolidAngle, lost.X * 0.01f);
    }

    [Fact]
    public void An_hdr_file_cooks_to_a_sky_of_BC6H_blocks_that_reads_back()
    {
        var color = new Vector3(0.75f, 0.5f, 0.25f);

        var sky = CookedSky(color, settings: null);

        Assert.Equal(256, sky.Faces[0].Width);
        Assert.Equal(9, sky.Faces[0].Mips.Length);
        Assert.All(sky.Faces, face => Assert.Equal(TextureFormat.Bc6h, face.Format));
        // A 256 wide level is 64 blocks of 16 bytes across. A half-float one would be 524288 bytes.
        Assert.Equal(65536, sky.Faces[3].Mips[0].Length);
        AssertNear(color, Decoded(sky.Faces[3], 0)[128 * 256 + 128], 0.01f);
        Assert.Equal(Vector3.Zero, sky.SunDirection);
    }

    [Fact]
    public void Turning_compressTextures_off_keeps_the_faces_as_half_floats()
    {
        var color = new Vector3(0.75f, 0.5f, 0.25f);

        var sky = CookedSky(color, """{ "compressTextures": false }""");

        Assert.All(sky.Faces, face => Assert.Equal(TextureFormat.Rgba16f, face.Format));
        AssertNear(color, Centre(sky.Faces[3]), 0.01f);
    }

    [Fact]
    public void A_compressed_sky_keeps_its_picture_at_every_level_and_its_sun()
    {
        // Dim blue that brightens to twice white towards +X: a sky with range in it. A block holds colours
        // along one line, so the test paints along one too.
        static Vector3 Paint(Vector3 d) => new Vector3(0.1f, 0.2f, 0.3f) + MathF.Max(d.X, 0f) * new Vector3(2f, 1.5f, 1f);
        var plain = SkyCooker.FromEquirect(Equirect(256, 128, Paint), 256, 128, faceSize: 16);
        plain = new SkyImageData
        {
            Faces = plain.Faces, SunDirection = Vector3.UnitY, SunRadiance = new Vector3(3f, 2f, 1f), SunCosine = 0.99f,
        };

        var packed = SkyCooker.Compress(plain);

        Assert.Equal(Vector3.UnitY, packed.SunDirection);
        Assert.Equal(new Vector3(3f, 2f, 1f), packed.SunRadiance);
        Assert.Equal(0.99f, packed.SunCosine);
        for (int face = 0; face < 6; face++)
        {
            Assert.Equal(16, packed.Faces[face].Width);
            Assert.Equal(5, packed.Faces[face].Mips.Length); // 16, 8, 4, 2, 1.
            for (int level = 0; level < 5; level++)
            {
                int size = 16 >> level;
                int blocks = Math.Max(size / 4, 1);
                Assert.Equal(blocks * blocks * 16, packed.Faces[face].Mips[level].Length);

                var expected = Texels(plain.Faces[face].Mips[level]).ToArray();
                var actual = Decoded(packed.Faces[face], level);
                int padded = Math.Max(size, 4);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        // The GPU reads the top left corner of a level smaller than its block.
                        var was = expected[y * size + x];
                        AssertNear(was, actual[y * padded + x], 0.03f + 0.08f * was.Length());
                    }
                }
            }
        }
    }

    [Fact]
    public void An_image_not_twice_as_wide_as_tall_is_an_error_naming_it()
    {
        var root = new MemoryRoot();
        root.Add("skies/square.hdr", TestHdr.Make(32, 32, Vector3.One));

        var result = new CookPipeline(BuiltInCookers.All, new CookOptions()).Cook([root], new MemoryStore());

        Assert.False(result.Succeeded);
        string message = Assert.Single(result.Problems, p => p.IsError).Message;
        Assert.Contains("skies/square.hdr", message);
        Assert.Contains("32x32", message);
        Assert.Contains("twice as wide as it is tall", message);
    }

    [Fact]
    public void A_broken_hdr_is_an_error_naming_it()
    {
        var root = new MemoryRoot();
        root.Add("skies/broken.hdr", Encoding.ASCII.GetBytes("not an image"));

        var result = new CookPipeline(BuiltInCookers.All, new CookOptions()).Cook([root], new MemoryStore());

        Assert.False(result.Succeeded);
        Assert.Contains("skies/broken.hdr", Assert.Single(result.Problems, p => p.IsError).Message);
    }

    private static float[] Equirect(int width, int height, Func<Vector3, Vector3> paint)
    {
        var pixels = new float[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            float theta = (y + 0.5f) / height * MathF.PI;
            for (int x = 0; x < width; x++)
            {
                float phi = ((x + 0.5f) / width - 0.5f) * 2f * MathF.PI;
                var direction = new Vector3(MathF.Sin(theta) * MathF.Sin(phi), MathF.Cos(theta), -MathF.Sin(theta) * MathF.Cos(phi));
                Set(pixels, width, x, y, paint(direction));
            }
        }

        return pixels;
    }

    private static void Set(float[] pixels, int width, int x, int y, Vector3 color)
    {
        int i = (y * width + x) * 3;
        pixels[i] = color.X;
        pixels[i + 1] = color.Y;
        pixels[i + 2] = color.Z;
    }

    private static IEnumerable<Vector3> Texels(byte[] mip)
    {
        for (int i = 0; i < mip.Length; i += 8)
        {
            yield return new Vector3(
                (float)BitConverter.ToHalf(mip, i),
                (float)BitConverter.ToHalf(mip, i + 2),
                (float)BitConverter.ToHalf(mip, i + 4));
        }
    }

    // A 64 by 32 .hdr of one colour, cooked by the whole pipeline with the sidecar's settings, if any, and read back.
    private static SkyImageData CookedSky(Vector3 color, string? settings)
    {
        var root = new MemoryRoot();
        root.Add("skies/flat.hdr", TestHdr.Make(64, 32, color));
        if (settings is not null)
        {
            root.Add("skies/flat.hdr.cook.json", Encoding.UTF8.GetBytes(settings));
        }

        var store = new MemoryStore();
        var result = new CookPipeline(BuiltInCookers.All, new CookOptions()).Cook([root], store);

        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        var entry = store.Manifest.Assets["skies/flat.hdr"];
        Assert.Equal(ContentKind.Data, entry.Kind);
        return SkyImageData.Read(new MemoryStream(store.Get(entry.Hash)), "skies/flat.hdr");
    }

    // A level of a BC6H face as colours, a block wide at least.
    private static Vector3[] Decoded(TextureData face, int level)
    {
        int size = Math.Max(face.Width >> level, 4);
        var colors = new BcDecoder().DecodeRawHdr(face.Mips[level], size, size, CompressionFormat.Bc6U);
        return [.. colors.Select(color => new Vector3(color.r, color.g, color.b))];
    }

    private static Vector3 Centre(TextureData face)
    {
        // The four texels round the middle, as an even face has no middle texel.
        var texels = Texels(face.Mips[0]).ToArray();
        int size = face.Width, half = size / 2;
        return (texels[(half - 1) * size + half - 1] + texels[(half - 1) * size + half]
            + texels[half * size + half - 1] + texels[half * size + half]) / 4f;
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance)
    {
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");
    }
}
