using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public class LocalLightTests
{
    private const int Height = 720;

    // A camera at the origin looking down -z, as in most of these tests.
    private static readonly Matrix4x4 LookingDownZ = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);
    private static readonly Matrix4x4 Perspective = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 16f / 9f, 0.1f);

    [Fact]
    public void The_gpu_lights_and_tiles_match_light_data_glsl()
    {
        Assert.Equal(96, Marshal.SizeOf<GpuLocalLight>());
        Assert.Equal(80, (int)Marshal.OffsetOf<GpuLocalLight>(nameof(GpuLocalLight.Cookie)));
        Assert.Equal(64, (int)Marshal.OffsetOf<GpuLocalLight>(nameof(GpuLocalLight.Falloff)));
        Assert.Equal(96, Marshal.SizeOf<GpuShadowTile>());
        Assert.Equal(64, (int)Marshal.OffsetOf<GpuShadowTile>(nameof(GpuShadowTile.Rect)));
        Assert.Equal(80, (int)Marshal.OffsetOf<GpuShadowTile>(nameof(GpuShadowTile.Depth)));
    }

    [Theory]
    [InlineData(true, -5f)]
    [InlineData(false, -3f)]
    public void Emission_changes_the_sample_weights_without_a_spot_cookie_slot(bool tube, float tag)
    {
        var view = new View();
        view.Begin(0f);
        var light = new AreaLight(new Vector3(0f, 0f, -5f), Vector3.UnitX, Vector3.UnitY * 0.1f, Vector3.One, 4f)
        {
            Tube = tube,
            Emission = tube ? new LightCookie(4, 1, [255, 0, 0, 0]) : new LightCookie(2, 2, [0, 255, 0, 0]),
        };
        view.Lights.Area(1, light);
        var (prepared, gpu, _) = Prepare(view.Lights.DrawnLights.ToArray());
        Assert.Empty(prepared.Cookies);
        Assert.Equal(tag, gpu[0].DirectionCone.W);
        Assert.Equal(0.25f, gpu[0].RadianceShadow.X);
        Assert.Equal(4f, gpu[0].Fade.X);
        Assert.Equal(0f, gpu[0].Falloff.Y);
        Assert.Equal(0f, gpu[0].Falloff.Z);
        Assert.Equal(0f, gpu[0].Cookie.W);
    }

    [Fact]
    public void A_black_mask_emits_nothing_and_a_tube_cannot_also_be_a_disk()
    {
        var view = new View();
        view.Begin(0f);
        var light = new AreaLight(new Vector3(0f, 0f, -5f), Vector3.UnitX, Vector3.UnitY, Vector3.One, 4f)
        {
            Tube = true,
            Emission = new LightCookie(1, 1, [0]),
        };
        view.Lights.Area(1, light);
        var (_, gpu, _) = Prepare(view.Lights.DrawnLights.ToArray());
        Assert.Equal(0f, gpu[0].RadianceShadow.X);
        Assert.Equal(0f, gpu[0].Fade.X);
        Assert.Throws<ArgumentException>(() => view.Lights.Area(2, light with { Disk = true }));
    }

    [Fact]
    public void Spots_sharing_a_cookie_share_its_slot_and_point_lights_take_none()
    {
        var first = new LightCookie(1, 1, [255]);
        var second = new LightCookie(1, 1, [255]);
        var spot = new LocalLight
        {
            Position = new Vector3(0f, 2f, -5f), Radiance = Vector3.One, Range = 4f,
            Direction = -Vector3.UnitY, OuterAngle = MathF.PI / 4f,
        };
        LocalLight[] lights =
        [
            spot with { Key = 1, Cookie = first },
            spot with { Key = 2, Cookie = second },
            spot with { Key = 3, Cookie = first },
            Point(4, new Vector3(0f, 0f, -5f), 2f) with { Cookie = second },
        ];

        var (prepared, gpu, _) = Prepare(lights);

        Assert.Equal([first, second], prepared.Cookies);
        Assert.Equal([1f, 2f, 1f, 0f], gpu.Take(4).Select(light => light.Cookie.W));
        Assert.Equal(0.5f, new Vector3(gpu[0].Cookie.X, gpu[0].Cookie.Y, gpu[0].Cookie.Z).Length(), 5);
    }

    [Fact]
    public void A_cookie_too_many_or_a_roll_that_is_no_number_is_explained_when_the_light_is_added()
    {
        var spot = new SpotLight(Vector3.Zero, -Vector3.UnitY, Vector3.One, 6f) { InnerAngle = 0.3f, OuterAngle = 0.6f };
        var cookies = Enumerable.Range(0, LightCookie.MaxPerFrame + 1).Select(_ => new LightCookie(1, 1, [255])).ToArray();
        var view = new View();
        view.Begin(0f);
        for (int i = 0; i < LightCookie.MaxPerFrame; i++)
        {
            view.Lights.Spot(i, spot with { Cookie = cookies[i] });
        }

        view.Lights.Spot(50, spot with { Cookie = cookies[0] });
        var error = Assert.Throws<InvalidOperationException>(() => view.Lights.Spot(77, spot with { Cookie = cookies[^1] }));
        Assert.Equal(
            "A frame's lights can use at most 16 different cookies, and light 77 brings one more. Make each cookie once and share it.",
            error.Message);

        view.Begin(0f);
        view.Lights.Spot(77, spot with { Cookie = cookies[^1] });
        var roll = Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Spot(78, spot with { CookieRoll = float.NaN }));
        Assert.StartsWith("A spot light's cookie roll must be a finite number of radians.", roll.Message);
    }

    [Fact]
    public void A_bigger_cookie_is_averaged_down()
    {
        var values = new byte[256 * 256];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = (byte)(i % 2 == 0 ? 0 : 200);
        }

        var cookie = new LightCookie(256, 256, values);

        Assert.All(cookie.Texels.ToArray(), texel => Assert.Equal(100, texel));
    }

    [Fact]
    public void Lights_whose_reach_misses_the_view_are_left_out()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f),
            Point(2, new Vector3(0f, 0f, 5f), 2f),     // Behind the camera, out of reach.
            Point(3, new Vector3(0f, 0f, 1f), 2f),     // Behind, but its reach comes round in front.
            Point(4, new Vector3(40f, 0f, -5f), 2f),   // Far off to the side.
        ];

        var (prepared, gpu, _) = Prepare(lights);

        Assert.Equal(2, prepared.LightCount);
        Assert.Equal(new Vector4(0f, 0f, -5f, 2f), gpu[0].PositionRange);
        Assert.Equal(new Vector4(0f, 0f, 1f, 2f), gpu[1].PositionRange);

        // The clusters span from as near as the view starts to as far as the furthest reach.
        Assert.Equal(0.1f, prepared.NearDepth, 4);
        Assert.Equal(7f, prepared.FarDepth, 4);
        Assert.False(prepared.Parallel);
    }

    [Fact]
    public void A_point_light_marks_itself_and_a_spot_carries_its_cone()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f) with { CastsShadow = false },
            new LocalLight
            {
                Key = 2, Position = new Vector3(0f, 2f, -5f), Radiance = Vector3.One, Range = 4f,
                Direction = -Vector3.UnitY * 3f, InnerAngle = 0.2f, OuterAngle = 0.5f,
            },
        ];

        var (_, gpu, _) = Prepare(lights);

        Assert.Equal(-2f, gpu[0].DirectionCone.W);
        Assert.Equal(-1f, gpu[0].RadianceShadow.W);
        Assert.Equal(new Vector3(0f, -1f, 0f), new Vector3(gpu[1].DirectionCone.X, gpu[1].DirectionCone.Y, gpu[1].DirectionCone.Z));
        Assert.Equal(MathF.Cos(0.5f), gpu[1].DirectionCone.W, 5);
        Assert.Equal(1f / (MathF.Cos(0.2f) - MathF.Cos(0.5f)), gpu[1].Fade.X, 3);
    }

    [Fact]
    public void A_lights_radius_reaches_the_gpu_and_none_given_means_the_default()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f) with { Radius = 0.5f },
            Point(2, new Vector3(0f, 0f, -6f), 2f),
            Point(3, new Vector3(0f, 0f, -7f), 2f) with { Radius = float.NaN },
            Point(4, new Vector3(0f, 0f, -8f), 2f) with { Radius = -1f },
        ];

        var (_, gpu, _) = Prepare(lights);

        Assert.Equal(0.5f, gpu[0].Fade.Y);
        Assert.Equal(0.1f, gpu[1].Fade.Y);
        Assert.Equal(0.1f, gpu[2].Fade.Y);
        Assert.Equal(0.1f, gpu[3].Fade.Y);
    }

    [Fact]
    public void A_lights_volumetric_strength_reaches_the_gpu_and_none_given_means_full()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f) with { Volumetric = 2.5f },
            Point(2, new Vector3(0f, 0f, -6f), 2f),
            Point(3, new Vector3(0f, 0f, -7f), 2f) with { Volumetric = 0f },
        ];

        var (_, gpu, _) = Prepare(lights);

        Assert.Equal(2.5f, gpu[0].Fade.Z);
        Assert.Equal(1f, gpu[1].Fade.Z);
        Assert.Equal(0f, gpu[2].Fade.Z);
    }

    [Fact]
    public void A_lights_shadow_mask_channel_is_found_by_its_key_and_none_means_minus_one()
    {
        LocalLight[] lights =
        [
            Point(7, new Vector3(0f, 0f, -5f), 2f),
            Point(3, new Vector3(0f, 0f, -6f), 2f),
            Point(9, new Vector3(0f, 0f, -7f), 2f),
        ];

        var (_, gpu, _) = Prepare(lights, maskChannels: new Dictionary<int, int> { [3] = 2, [7] = 0 });
        Assert.Equal(0, gpu[0].MaskChannel);
        Assert.Equal(2, gpu[1].MaskChannel);
        Assert.Equal(-1, gpu[2].MaskChannel);

        // Without a bake drawn, no light reads the mask.
        var (_, unbaked, _) = Prepare(lights);
        Assert.Equal(-1, unbaked[0].MaskChannel);
        Assert.Equal(-1, unbaked[1].MaskChannel);
        Assert.Equal(-1, unbaked[2].MaskChannel);
    }

    [Fact]
    public void A_light_keeps_both_its_shadow_mark_and_its_mask_channel()
    {
        // In front, in reach, and behind the camera, where only the light probes see it: both keep both marks.
        LocalLight[] lights =
        [
            Point(3, new Vector3(0f, 0f, -5f), 2f) with { CastsShadow = true },
            Point(7, new Vector3(0f, 0f, 10f), 2f) with { CastsShadow = true },
            Point(9, new Vector3(0f, 0f, -6f), 2f) with { CastsShadow = false },
        ];

        var (_, gpu, _) = Prepare(lights, maskChannels: new Dictionary<int, int> { [3] = 2, [7] = 3, [9] = 0 });

        // Hand-worked packing, which light_data.glsl reads back: 1 for the shadow plus twice one more than the channel.
        Assert.Equal(7f, gpu[0].Fade.W);
        Assert.Equal(2f, gpu[1].Fade.W);
        Assert.Equal(9f, gpu[2].Fade.W);
        Assert.True(gpu[0].CastsShadow);
        Assert.Equal(2, gpu[0].MaskChannel);
        Assert.False(gpu[1].CastsShadow);
        Assert.Equal(0, gpu[1].MaskChannel);
        Assert.True(gpu[2].CastsShadow);
        Assert.Equal(3, gpu[2].MaskChannel);
    }

    [Fact]
    public void A_point_lights_shadow_takes_six_tiles_and_a_spots_one()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f),
            new LocalLight
            {
                Key = 2, Position = new Vector3(0f, 2f, -5f), Radiance = Vector3.One, Range = 4f,
                Direction = -Vector3.UnitY, OuterAngle = 0.5f, CastsShadow = true,
            },
        ];

        var (prepared, gpu, _) = Prepare(lights);

        Assert.Equal(7, prepared.Tiles.Length);
        int point = (int)gpu[0].RadianceShadow.W;
        int spot = (int)gpu[1].RadianceShadow.W;
        Assert.Equal(Enumerable.Range(0, 7), Enumerable.Range(point, 6).Append(spot).Order());
    }

    [Fact]
    public void With_light_shadows_off_no_tiles_are_drawn_and_every_light_still_shines()
    {
        LocalLight[] lights =
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f),
            Point(2, new Vector3(1f, 0f, -5f), 2f),
        ];

        var (prepared, gpu, _) = Prepare(lights, shadows: false);

        Assert.Equal(0, prepared.Tiles.Length);
        Assert.Equal(2, prepared.LightCount);
        Assert.Equal(-1f, gpu[0].RadianceShadow.W);
        Assert.Equal(-1f, gpu[1].RadianceShadow.W);
    }

    [Fact]
    public void Many_big_lights_share_the_atlas_with_coarser_shadows_before_any_goes_without()
    {
        // Thirty lamps right in front of the camera, each big enough for the largest tile: the atlas holds ten of those.
        var lights = Enumerable.Range(0, 30)
            .Select(i => Point(i, new Vector3(i % 6 - 2.5f, i / 6 - 2f, -4f), 3f))
            .ToArray();

        var (prepared, gpu, _) = Prepare(lights);

        var tiles = prepared.Tiles.ToArray();
        Assert.Equal(30, prepared.LightCount);
        Assert.Equal(30 * 6, tiles.Length);
        Assert.All(Enumerable.Range(0, 30), light => Assert.True(gpu[light].RadianceShadow.W >= 0f, $"lamp {light} has no shadow"));
        Assert.All(tiles, tile => Assert.Equal(LocalLights.MaxTile / 2, tile.Size));
    }

    [Fact]
    public void Lights_that_keep_last_frames_size_still_leave_room_for_the_rest()
    {
        // Forty lamps fill most of the atlas at 256. They move off until they ask for 128, and keep 256 while they
        // are near the line. Fifty small lamps then come into view: all ninety must still get a shadow.
        LocalLight[] Big(float z) => [.. Enumerable.Range(0, 40).Select(i => Point(i, new Vector3(i % 8 * 0.1f - 0.35f, i / 8 * 0.1f - 0.2f, z), 2f))];
        var prepared = new LocalLights();
        var gpu = new GpuLocalLight[LocalLight.MaxPerFrame];
        var tiles = new GpuShadowTile[LocalLights.MaxTiles];
        prepared.Prepare(Big(-6f), (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.All(prepared.Tiles.ToArray(), tile => Assert.Equal(256, tile.Size));

        LocalLight[] crowd = [.. Big(-11f), .. Enumerable.Range(0, 50).Select(i => Point(100 + i, new Vector3(i % 10 * 0.4f - 2f, i / 10 * 0.4f, -20f), 0.6f))];
        prepared.Prepare(crowd, (LookingDownZ, Perspective, Height), gpu, tiles);

        Assert.Equal(90, prepared.LightCount);
        Assert.All(Enumerable.Range(0, 90), light => Assert.True(gpu[light].RadianceShadow.W >= 0f, $"lamp {light} has no shadow"));
        Assert.Equal(128, prepared.Tiles.ToArray().Max(tile => tile.Size));
    }

    [Fact]
    public void The_shared_size_goes_back_up_only_when_there_is_room_to_spare()
    {
        // Ten big lamps just fit at the largest size; an eleventh makes them all halve. When it leaves again the ten
        // fill nearly all of the atlas at the largest size, so they keep the smaller one.
        LocalLight[] Lamps(int count) => [.. Enumerable.Range(0, count).Select(i => Point(i, new Vector3(i % 6 - 2.5f, i / 6 - 0.5f, -4f), 3f))];
        var prepared = new LocalLights();
        var gpu = new GpuLocalLight[LocalLight.MaxPerFrame];
        var tiles = new GpuShadowTile[LocalLights.MaxTiles];

        prepared.Prepare(Lamps(10), (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.All(prepared.Tiles.ToArray(), tile => Assert.Equal(LocalLights.MaxTile, tile.Size));
        prepared.Prepare(Lamps(11), (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.All(prepared.Tiles.ToArray(), tile => Assert.Equal(LocalLights.MaxTile / 2, tile.Size));
        prepared.Prepare(Lamps(10), (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.All(prepared.Tiles.ToArray(), tile => Assert.Equal(LocalLights.MaxTile / 2, tile.Size));

        // With few enough lamps there is room to spare, and they are sharp again.
        prepared.Prepare(Lamps(7), (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.All(prepared.Tiles.ToArray(), tile => Assert.Equal(LocalLights.MaxTile, tile.Size));
    }

    [Fact]
    public void Tiles_fill_the_atlas_without_overlapping_and_the_biggest_on_screen_get_the_sharpest()
    {
        // Rows of lamps going away from the camera, more than the atlas holds even at its smallest
        // tiles: 4096 of them, and 1000 point lights would need 6000.
        var lights = Enumerable.Range(0, 1000)
            .Select(i => Point(i, Spread(i, 2f + i * 0.15f), 1.5f))
            .ToArray();

        var (prepared, gpu, _) = Prepare(lights);

        var tiles = prepared.Tiles.ToArray();
        Assert.NotEmpty(tiles);
        foreach (var tile in tiles)
        {
            Assert.True(BitOperations.IsPow2(tile.Size), $"{tile.Size} isn't a power of two");
            Assert.InRange(tile.Size, LocalLights.MinTile, LocalLights.MaxTile);
            Assert.InRange(tile.X, 0, prepared.AtlasSize - tile.Size);
            Assert.InRange(tile.Y, 0, prepared.AtlasSize - tile.Size);
        }

        for (int a = 0; a < tiles.Length; a++)
        {
            for (int b = a + 1; b < tiles.Length; b++)
            {
                bool apart = tiles[a].X + tiles[a].Size <= tiles[b].X || tiles[b].X + tiles[b].Size <= tiles[a].X
                    || tiles[a].Y + tiles[a].Size <= tiles[b].Y || tiles[b].Y + tiles[b].Size <= tiles[a].Y;
                Assert.True(apart, $"tiles {a} and {b} overlap");
            }
        }

        // The atlas ran out, so the furthest lamps have no shadow, and nearer ones never have smaller tiles.
        Assert.Equal(1000, prepared.LightCount);
        Assert.Equal(-1f, gpu[prepared.LightCount - 1].RadianceShadow.W);
        int SizeOf(int light) => gpu[light].RadianceShadow.W < 0f ? 0 : tiles[(int)gpu[light].RadianceShadow.W].Size;
        var byDistance = Enumerable.Range(0, prepared.LightCount).OrderBy(light => lights[light].Position.Length()).ToArray();
        for (int i = 1; i < byDistance.Length; i++)
        {
            Assert.True(
                SizeOf(byDistance[i - 1]) >= SizeOf(byDistance[i]),
                $"lamp {byDistance[i]} has a bigger tile than the nearer lamp {byDistance[i - 1]}");
        }
    }

    [Fact]
    public void A_tile_sees_its_face_of_the_cube_with_near_at_one_and_the_range_at_zero()
    {
        var eye = new Vector3(1f, 2f, 3f);
        var matrix = ShadowTileAtlas.TileMatrix(eye, Vector3.UnitX, Vector3.UnitY, 1f, 5f);

        static Vector3 Ndc(Vector4 clip) => new(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);
        var ahead = Ndc(Vector4.Transform(new Vector4(eye + new Vector3(2f, 0f, 0f), 1f), matrix));
        Assert.Equal(0f, ahead.X, 5);
        Assert.Equal(0f, ahead.Y, 5);
        Assert.Equal(1f, Ndc(Vector4.Transform(new Vector4(eye + Vector3.UnitX * LocalLights.ShadowNear, 1f), matrix)).Z, 4);
        Assert.Equal(0f, Ndc(Vector4.Transform(new Vector4(eye + Vector3.UnitX * 5f, 1f), matrix)).Z, 4);

        // Up in the world is up the tile, which like the camera's has y flipped.
        Assert.True(Ndc(Vector4.Transform(new Vector4(eye + new Vector3(2f, 1f, 0f), 1f), matrix)).Y < 0f);
    }

    [Fact]
    public void Lights_with_tiles_of_one_size_keep_their_places_in_the_atlas_when_their_order_changes()
    {
        // More lamps than a sort does by insertion, so an unstable sort would shuffle them. Every lamp is at almost the
        // same distance, so all get one size, and the next frame lists them the other way round and nearest last.
        var prepared = new LocalLights();
        var gpu = new GpuLocalLight[LocalLight.MaxPerFrame];
        var tiles = new GpuShadowTile[LocalLights.MaxTiles];
        var first = Enumerable.Range(0, 40).Select(i => Point(i, Spread(i, 8f + i * 0.001f), 1.5f)).ToArray();
        var second = Enumerable.Range(0, 40).Reverse().Select(i => Point(i, Spread(i, 8.04f - i * 0.001f), 1.5f)).ToArray();

        Dictionary<int, (int X, int Y, int Size)> Places(LocalLight[] lights)
        {
            prepared.Prepare(lights, (LookingDownZ, Perspective, Height), gpu, tiles);
            Assert.Equal(lights.Length, prepared.LightCount);
            var places = new Dictionary<int, (int X, int Y, int Size)>();
            for (int light = 0; light < lights.Length; light++)
            {
                var tile = prepared.Tiles[(int)gpu[light].RadianceShadow.W];
                places[lights[light].Key] = (tile.X, tile.Y, tile.Size);
            }

            return places;
        }

        var before = Places(first);
        var after = Places(second);

        Assert.Single(before.Values.Select(place => place.Size).Distinct());
        Assert.Equal(before.OrderBy(pair => pair.Key), after.OrderBy(pair => pair.Key));
    }

    [Fact]
    public void A_light_near_the_line_between_two_sizes_keeps_last_frames()
    {
        var prepared = new LocalLights();
        var gpu = new GpuLocalLight[LocalLight.MaxPerFrame];
        var tiles = new GpuShadowTile[LocalLights.MaxTiles];

        int SizeAt(float distance)
        {
            LocalLight[] lights = [Point(7, new Vector3(0f, 0f, -distance), 1f)];
            prepared.Prepare(lights, (LookingDownZ, Perspective, Height), gpu, tiles);
            return prepared.Tiles[0].Size;
        }

        int far = SizeAt(40f);
        int near = SizeAt(4f);
        Assert.True(near > far);

        // Halfway back, it's still as sharp as it was, though a light arriving there wouldn't be.
        var fresh = new LocalLights();
        LocalLight[] halfway = [Point(8, new Vector3(0f, 0f, -6f), 1f)];
        fresh.Prepare(halfway, (LookingDownZ, Perspective, Height), gpu, tiles);
        Assert.True(fresh.Tiles[0].Size < near, "the test needs a distance where a new light gets a smaller tile");
        Assert.Equal(near, SizeAt(6f));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void A_light_out_of_view_has_no_tile_but_is_still_marked_as_casting_a_shadow(bool castsShadow, bool shadows, bool marked)
    {
        // Behind the camera, which looks down -z, and too short to reach the view: only the light probes see it.
        var light = Point(3, new Vector3(0f, 0f, 10f), 2f) with { CastsShadow = castsShadow };

        var (prepared, gpu, _) = Prepare([light], shadows);

        Assert.Equal(0, prepared.LightCount);
        Assert.Equal(1, prepared.ProbeLightCount);
        Assert.Equal(-1f, gpu[0].RadianceShadow.W);
        Assert.Equal(marked, gpu[0].CastsShadow);
    }

    [Fact]
    public void More_lights_than_a_frame_holds_is_explained()
    {
        var lights = new LocalLight[LocalLight.MaxPerFrame + 1];

        var error = Assert.Throws<ArgumentException>(() => Prepare(lights));

        Assert.StartsWith($"A frame can have at most {LocalLight.MaxPerFrame} point and spot lights, not {LocalLight.MaxPerFrame + 1}.", error.Message);
    }

    [Fact]
    public void A_view_keeps_its_lights_until_the_next_frame()
    {
        var view = new View();
        view.Begin(0f);

        view.Lights.Point(1, new PointLight(new Vector3(1f, 2f, 3f), new Vector3(2f, 1f, 0.5f), 4f));
        view.Lights.Spot(2, new SpotLight(Vector3.Zero, new Vector3(0f, -2f, 0f), Vector3.One, 6f) { InnerAngle = 0.3f, OuterAngle = 0.6f, Shadows = false });

        Assert.Equal(2, view.Lights.DrawnLights.Length);
        Assert.Equal(new Vector3(1f, 2f, 3f), view.Lights.DrawnLights[0].Position);
        Assert.True(view.Lights.DrawnLights[0].CastsShadow);
        Assert.False(view.Lights.DrawnLights[0].IsSpot);
        Assert.Equal(-Vector3.UnitY, view.Lights.DrawnLights[1].Direction);
        Assert.False(view.Lights.DrawnLights[1].CastsShadow);
        Assert.Equal(0.1f, view.Lights.DrawnLights[0].Radius);
        Assert.Equal(0.1f, view.Lights.DrawnLights[1].Radius);

        view.Lights.Point(3, new PointLight(Vector3.Zero, Vector3.One, 9f) { Radius = 0.5f });
        view.Lights.Spot(4, new SpotLight(Vector3.Zero, -Vector3.UnitY, Vector3.One, 6f) { InnerAngle = 0.3f, OuterAngle = 0.6f, Radius = 0.25f });
        Assert.Equal(0.5f, view.Lights.DrawnLights[2].Radius);
        Assert.Equal(0.25f, view.Lights.DrawnLights[3].Radius);

        view.Begin(0f);
        Assert.Equal(0, view.Lights.DrawnLights.Length);
    }

    [Fact]
    public void A_light_left_alone_is_physical_and_a_drawn_falloff_and_wrap_reach_the_shaders()
    {
        var (_, plain, _) = Prepare([Point(1, new Vector3(0f, 0f, -5f), 2f)]);
        Assert.Equal(Vector4.Zero, plain[0].Falloff);

        var (_, drawn, _) = Prepare(
        [
            Point(1, new Vector3(0f, 0f, -5f), 2f) with { Falloff = new LightFalloff(0.02f, 0.6f, 3f), Wrap = 0.5f },
            Point(2, new Vector3(0f, 0f, -5f), 2f) with { Falloff = new LightFalloff() },
        ]);
        Assert.Equal(new Vector4(0.6f, 0.02f, 3f, 0.5f), drawn[0].Falloff);
        Assert.Equal(new Vector4(1f, LightFalloff.DefaultFadeStart, 0f, 0f), drawn[1].Falloff);
    }

    [Fact]
    public void A_frame_has_no_light_limit_or_daylight_fade_until_it_asks()
    {
        Assert.Equal(Vector4.Zero, default(LightResponse).Pack());
        Assert.Equal(new Vector4(1.2f, 0.6f, 0f, 0f), new LightResponse(new LightLimit(1.2f), default).Pack());
        Assert.Equal(new Vector4(-1.2f, 0.6f, 0f, 0f), new LightResponse(new LightLimit(1.2f, OwnLight: true), default).Pack());
        Assert.Equal(new Vector4(0f, 0f, 0.25f, 1f), new LightResponse(default, new LocalLightFade(0.25f, 1f)).Pack());
        Assert.Equal(Vector4.Zero, new LightResponse(new LightLimit(float.NaN), new LocalLightFade(1f, 1f)).Pack());

        var view = new View();
        view.Begin(0f);
        view.Lights.Response.Limit(1.2f);
        view.Lights.Response.FadeInDaylight(0.25f, 1f);
        Assert.Equal(new LightResponse(new LightLimit(1.2f, 0.6f), new LocalLightFade(0.25f, 1f)), view.Lights.Response.Value);

        view.Begin(0f);
        Assert.Equal(default, view.Lights.Response.Value);
    }

    [Fact]
    public void A_falloff_wrap_limit_or_fade_that_cant_be_is_explained()
    {
        var view = new View();
        view.Begin(0f);
        var light = new PointLight(Vector3.Zero, Vector3.One, 2f);

        Assert.Contains(
            "A light's wrap must be from 0 to 1.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, light with { Wrap = 1.5f })).Message);
        Assert.Contains(
            "A light falloff's fade start must be from 0 to 0.99 of the range.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, light with { Falloff = new LightFalloff(1f) })).Message);
        Assert.Contains(
            "A light falloff's curve must be more than 0.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, light with { Falloff = new LightFalloff(Curve: 0f) })).Message);
        Assert.Contains(
            "A light falloff's core must be 0 or more.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, light with { Falloff = new LightFalloff(Core: -1f) })).Message);
        Assert.Contains(
            "The light limit must be more than 0 times a surface's base color.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Response.Limit(0f)).Message);
        Assert.Contains(
            "The light limit's knee must be from 0 to 1.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Response.Limit(1f, 2f)).Message);
        Assert.Contains(
            "The fade's end must be more than its start.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Response.FadeInDaylight(0.5f, 0.5f)).Message);
        Assert.Contains(
            "The fade's start must be 0 or more.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Response.FadeInDaylight(-1f, 0.5f)).Message);
    }

    [Fact]
    public void A_light_that_cant_be_is_explained()
    {
        var view = new View();
        view.Begin(0f);

        Assert.Contains(
            "A light's range must be more than 0 metres.",
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, new PointLight(Vector3.Zero, Vector3.One, 0f))).Message);
        const string radius = "A light's radius must be more than 0 metres and less than its range.";
        Assert.Contains(radius, Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, new PointLight(Vector3.Zero, Vector3.One, 2f) { Radius = 0f })).Message);
        Assert.Contains(radius, Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, new PointLight(Vector3.Zero, Vector3.One, 2f) { Radius = 2f })).Message);
        Assert.Contains(radius, Assert.Throws<ArgumentOutOfRangeException>(() => view.Lights.Point(1, new PointLight(Vector3.Zero, Vector3.One, 2f) { Radius = float.NaN })).Message);
        Assert.Contains(
            radius,
            Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Lights.Spot(1, new SpotLight(Vector3.Zero, Vector3.UnitY, Vector3.One, 2f) { InnerAngle = 0.1f, OuterAngle = 0.4f, Radius = -1f })).Message);
        Assert.Contains(
            "A light's color can't be negative",
            Assert.Throws<ArgumentException>(() => view.Lights.Point(1, new PointLight(Vector3.Zero, -Vector3.One, 1f))).Message);
        Assert.Contains(
            "A spot light's outer angle must be more than 0 and less than π/2 radians.",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Lights.Spot(1, new SpotLight(Vector3.Zero, Vector3.UnitY, Vector3.One, 1f) { InnerAngle = 0f, OuterAngle = MathF.PI / 2f })).Message);
        Assert.Contains(
            "A spot light's inner angle must be from 0 up to its outer angle.",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Lights.Spot(1, new SpotLight(Vector3.Zero, Vector3.UnitY, Vector3.One, 1f) { InnerAngle = 0.5f, OuterAngle = 0.4f })).Message);
        Assert.Contains(
            "A spot light needs a direction to shine in",
            Assert.Throws<ArgumentException>(
                () => view.Lights.Spot(1, new SpotLight(Vector3.Zero, Vector3.Zero, Vector3.One, 1f) { InnerAngle = 0.1f, OuterAngle = 0.4f })).Message);

        for (int i = 0; i < LocalLight.MaxPerFrame; i++)
        {
            view.Lights.Point(i, new PointLight(Vector3.Zero, Vector3.One, 1f));
        }

        Assert.Equal(
            $"A frame can have at most {LocalLight.MaxPerFrame} point and spot lights. Leave out those too far away to see.",
            Assert.Throws<InvalidOperationException>(() => view.Lights.Point(0, new PointLight(Vector3.Zero, Vector3.One, 1f))).Message);
    }

    // The tenth of a row of ten that the lamp is, spread across most of the view at that depth.
    private static Vector3 Spread(int lamp, float depth) => new((lamp % 10 - 4.5f) / 4.5f * 0.6f * depth, 0f, -depth);

    private static LocalLight Point(int key, Vector3 position, float range) => new()
    {
        Key = key,
        Position = position,
        Radiance = Vector3.One,
        Range = range,
        CastsShadow = true,
    };

    private static (LocalLights Prepared, GpuLocalLight[] Lights, GpuShadowTile[] Tiles) Prepare(
        LocalLight[] lights, bool shadows = true, IReadOnlyDictionary<int, int>? maskChannels = null)
    {
        var prepared = new LocalLights();
        var gpu = new GpuLocalLight[LocalLight.MaxPerFrame];
        var tiles = new GpuShadowTile[LocalLights.MaxTiles];
        prepared.Prepare(lights, (LookingDownZ, Perspective, Height), gpu, tiles, shadows, maskChannels);
        return (prepared, gpu, tiles);
    }
}
