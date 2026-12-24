using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

public sealed class ModelRetargetTests : TempFolders
{
    private static string[] Messages(CookResult result, bool errors) =>
        [.. result.Problems.Where(problem => problem.IsError == errors).Select(problem => problem.Message)];

    /// <summary>A clip file whose hips stand <paramref name="hipsUp"/> up and hold a tail that wags, and that sway too when <paramref name="sway"/>.</summary>
    private static void WriteWag(string folder, float hipsUp, bool sway)
    {
        var gltf = new GltfBuilder();
        int times = gltf.Accessor(GltfBuilder.Floats([0f, 1f]), 5126, 2, "SCALAR", min: [0f], max: [1f]);
        int turns = gltf.Accessor(GltfBuilder.Floats([0f, 0f, 0f, 1f, 0f, 0.38268343f, 0f, 0.9238795f]), 5126, 2, "VEC4");
        var channels = new JsonArray(new JsonObject { ["sampler"] = 0, ["target"] = new JsonObject { ["node"] = 1, ["path"] = "rotation" } });
        if (sway)
        {
            channels.Add(new JsonObject { ["sampler"] = 0, ["target"] = new JsonObject { ["node"] = 0, ["path"] = "rotation" } });
        }

        gltf.Write(Path.Combine(folder, "wag.gltf"), new JsonObject
        {
            ["nodes"] = new JsonArray
            {
                new JsonObject { ["name"] = "hips", ["translation"] = new JsonArray(0f, hipsUp, 0f), ["children"] = new JsonArray(1) },
                new JsonObject { ["name"] = "tail", ["translation"] = new JsonArray(0f, 0f, -0.2f) },
            },
            ["animations"] = new JsonArray(new JsonObject
            {
                ["name"] = "wag",
                ["samplers"] = new JsonArray(new JsonObject { ["input"] = times, ["output"] = turns }),
                ["channels"] = channels,
            }),
        });
    }

    [Fact]
    public void Fails_a_cook_whose_clips_are_for_another_skeleton_that_cant_be_retargeted()
    {
        string folder = Temp();
        WriteWag(folder, hipsUp: 1f, sway: false);

        var (result, _) = WalkingRig.Cook(folder, """{ "animations": [{ "file": "wag.gltf" }] }""");

        Assert.False(result.Succeeded);
        string error = Assert.Single(Messages(result, errors: true), message => message.Contains("wag.gltf", StringComparison.Ordinal));
        Assert.Contains(
            "The clips in wag.gltf are for another skeleton, and can't be retargeted, as the model isn't a humanoid: it has no Spine, Head, "
            + "LeftUpperArm, LeftLowerArm, LeftHand, RightUpperArm, RightLowerArm, RightHand, LeftUpperLeg, LeftLowerLeg, LeftFoot, "
            + "RightUpperLeg, RightLowerLeg or RightFoot. It has Hips (hips). Name the missing joints in \"humanoid\" in the settings.",
            error);
    }

    [Fact]
    public void Reads_clips_by_name_with_a_warning_when_their_skeleton_differs_but_isnt_a_humanoid()
    {
        string folder = Temp();
        WriteWag(folder, hipsUp: 2f, sway: true);

        var (result, store) = WalkingRig.Cook(folder, """{ "animations": [{ "file": "wag.gltf" }] }""");

        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        Assert.Contains(Messages(result, errors: false), message => message.Contains(
            "the skeleton in wag.gltf isn't the model's, and its clips can't be retargeted, as the model isn't a humanoid", StringComparison.Ordinal));
        var entry = store.Manifest.Assets["rig.gltf"];
        var model = ModelFile.Read(new MemoryStream(ModelCookers.StandAlone(store, entry.Hash, "rig.gltf")), "rig.gltf");
        Assert.Contains(model.Clips, clip => clip.Name == "wag");
    }

    [Theory]
    [InlineData("""{ "Tail": "hips" }""", "\"Tail\" in the humanoid settings of the model isn't a human bone. The bones are Hips, Spine, Chest,")]
    [InlineData("""{ "hips": "pelvis" }""", "The humanoid settings of the model make Hips the joint \"pelvis\", but there's no joint called that.")]
    public void Fails_a_cook_whose_humanoid_settings_name_a_bone_or_joint_there_isnt(string humanoid, string expected)
    {
        var (result, _) = WalkingRig.Cook(Temp(), $$"""{ "humanoid": {{humanoid}} }""");

        Assert.False(result.Succeeded);
        Assert.Contains(Messages(result, errors: true), message => message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Fails_a_cook_with_an_unknown_feet_setting()
    {
        string folder = Temp();
        WriteWag(folder, hipsUp: 1f, sway: true);

        var (result, _) = WalkingRig.Cook(folder, """{ "animations": [{ "file": "wag.gltf", "feet": "glued" }] }""");

        Assert.False(result.Succeeded);
        Assert.Contains(Messages(result, errors: true), message => message.Contains("wag.gltf has an unknown feet setting 'glued'. Use free or planted.", StringComparison.Ordinal));
    }

    [Fact]
    public void Keeps_the_bones_the_settings_name_in_the_cooked_skeleton()
    {
        var plain = WalkingRig.CookModel(Temp(), "{}").Skeleton!;
        var named = WalkingRig.CookModel(Temp(), """{ "humanoid": { "Head": "armature" } }""").Skeleton!;

        // The rig is no humanoid, so without names there is nothing to keep, and its hips are found by name.
        Assert.Null(plain.StoredHumanoid);
        Assert.Equal(plain.IndexOf("hips"), plain.Humanoid[HumanBone.Hips]);
        Assert.Equal(-1, plain.Humanoid[HumanBone.Head]);
        Assert.Equal("armature", named.NameOf(HumanBone.Head));
        Assert.Equal("hips", named.NameOf(HumanBone.Hips));
    }

    [Theory]
    // One clip is named after its file, or the settings' name.
    [InlineData(null, new[] { "Take 001" }, new[] { "ual" })]
    [InlineData("Walk", new[] { "Take 001" }, new[] { "Walk" })]
    // Several keep their own names, after the settings' name.
    [InlineData(null, new[] { "Walk_Loop", "Idle_Loop" }, new[] { "Walk_Loop", "Idle_Loop" })]
    [InlineData("ual/", new[] { "Walk_Loop", "Idle_Loop" }, new[] { "ual/Walk_Loop", "ual/Idle_Loop" })]
    // Unless some have none, or share one, when they're numbered.
    [InlineData(null, new[] { "mixamo.com", "mixamo.com" }, new[] { "ual1", "ual2" })]
    [InlineData("Wave", new[] { "Wave", "" }, new[] { "Wave1", "Wave2" })]
    public void Names_the_clips_of_a_file(string? name, string[] own, string[] expected)
    {
        var source = new AnimationSource { File = "../ual/ual.glb", Name = name };

        Assert.Equal(expected, ModelReader.ClipNames(source, own));
    }

    /// <summary>Each joint's transform in the skeleton's space, in a frame of a clip.</summary>
    private static Matrix4x4[] Globals(Skeleton skeleton, AnimationClip clip, int frame)
    {
        var globals = new Matrix4x4[skeleton.Count];
        for (int joint = 0; joint < globals.Length; joint++)
        {
            var local = clip.Frames[frame * clip.JointCount + joint].Matrix;
            globals[joint] = skeleton.Parents[joint] >= 0 ? local * globals[skeleton.Parents[joint]] : local;
        }

        return globals;
    }

    private static ModelData Cooked(MemoryStore store, string name) =>
        ModelFile.Read(new MemoryStream(ModelCookers.StandAlone(store, store.Manifest.Assets[name].Hash, name)), name);

    [Fact]
    [Trait("Speed", "Slow")]
    public void Plays_the_universal_animation_library_on_the_kaykit_knight_with_its_limbs_where_the_mannequins_are()
    {
        string folder = Temp();
        string assets = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets");
        Directory.CreateDirectory(Path.Combine(folder, "knight"));
        Directory.CreateDirectory(Path.Combine(folder, "ual"));
        File.Copy(Path.Combine(assets, "knight", "knight.glb"), Path.Combine(folder, "knight", "knight.glb"));
        File.Copy(Path.Combine(assets, "ual", "ual.glb"), Path.Combine(folder, "ual", "ual.glb"));
        File.WriteAllText(Path.Combine(folder, "knight", "knight.glb.cook.json"), """
            { "animations": [{ "file": "../ual/ual.glb", "name": "ual/" }, { "file": "../ual/ual.glb", "name": "planted/", "feet": "planted" }] }
            """);

        var store = new MemoryStore();
        var result = new CookPipeline(ModelCookers.All, new CookOptions(CacheFolder: null) { CacheLimit = CacheSize.Default }).Cook([new FolderRoot(folder)], store);

        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        var knight = Cooked(store, "knight/knight.glb");
        var mannequin = Cooked(store, "ual/ual.glb");
        Assert.Equal(43, knight.Clips.Count(clip => clip.Name.StartsWith("ual/", StringComparison.Ordinal)));

        Assert.NotNull(knight.Skeleton!.StoredHumanoid);
        Assert.Equal("upperleg.l", knight.Skeleton.NameOf(HumanBone.LeftUpperLeg));

        var from = Humanoid(mannequin.Skeleton!);
        var to = Humanoid(knight.Skeleton!);
        (HumanBone From, HumanBone To)[] limbs =
        [
            (HumanBone.LeftUpperArm, HumanBone.LeftLowerArm), (HumanBone.RightLowerArm, HumanBone.RightHand),
            (HumanBone.LeftUpperLeg, HumanBone.LeftLowerLeg), (HumanBone.RightLowerLeg, HumanBone.RightFoot),
        ];
        foreach (string clipName in new[] { "Walk_Loop", "Punch_Cross", "Sitting_Idle_Loop" })
        {
            var source = mannequin.Clips.Single(clip => clip.Name == clipName);
            var target = knight.Clips.Single(clip => clip.Name == "ual/" + clipName);
            Assert.Equal(source.FrameCount, target.FrameCount);
            for (int frame = 0; frame < source.FrameCount; frame += 5)
            {
                var a = Globals(mannequin.Skeleton!, source, frame);
                var b = Globals(knight.Skeleton!, target, frame);
                foreach (var (start, end) in limbs)
                {
                    var expected = Body(from, a, start, end);
                    var actual = Body(to, b, start, end);
                    float degrees = MathF.Acos(Math.Clamp(Vector3.Dot(expected, actual), -1f, 1f)) * 180f / MathF.PI;
                    Assert.True(degrees < 2f, $"{clipName} frame {frame}: {start} points {actual} on the knight, {expected} on the mannequin, {degrees:0.0}° apart.");
                }
            }
        }

        PlantsTheFeetOfAWalk(from, to, mannequin, knight);
    }

    /// <summary>
    /// Checks that a planted walk's feet, while the mannequin's ankles are low, go as far from their rest as its do,
    /// scaled by the hips' heights, and that an unplanted one's don't.
    /// </summary>
    private static void PlantsTheFeetOfAWalk(RetargetSkeleton from, RetargetSkeleton to, ModelData mannequin, ModelData knight)
    {
        var source = mannequin.Clips.Single(clip => clip.Name == "Walk_Loop");
        var free = knight.Clips.Single(clip => clip.Name == "ual/Walk_Loop");
        var planted = knight.Clips.Single(clip => clip.Name == "planted/Walk_Loop");
        var turn = Quaternion.Concatenate(Quaternion.Inverse(from.Facing), to.Facing);
        float worstFree = 0f;
        int grounded = 0;
        for (int frame = 0; frame < source.FrameCount; frame++)
        {
            var globals = Globals(mannequin.Skeleton!, source, frame);
            foreach (var foot in new[] { HumanBone.LeftFoot, HumanBone.RightFoot })
            {
                var travel = globals[from.Bones[foot]].Translation - from.At(foot);
                if (travel.Y > 0.05f)
                {
                    continue;
                }

                grounded++;
                var expected = to.At(foot) + Vector3.Transform(travel, turn) * (to.HipHeight / from.HipHeight);
                float off = Vector3.Distance(expected, Globals(knight.Skeleton!, planted, frame)[to.Bones[foot]].Translation) / to.HipHeight;
                Assert.True(off < 0.005f, $"Frame {frame}: the {foot} is {off:P1} of the hips' height off where it stands.");
                worstFree = MathF.Max(worstFree, Vector3.Distance(expected, Globals(knight.Skeleton!, free, frame)[to.Bones[foot]].Translation) / to.HipHeight);
            }
        }

        Assert.True(grounded > 20, $"Only {grounded} feet were on the ground.");
        Assert.True(worstFree > 0.1f, $"The unplanted feet are only {worstFree:P1} off, so planting them shows nothing.");
    }

    private static RetargetSkeleton Humanoid(Skeleton skeleton) =>
        new(skeleton.Parents, skeleton.Rest, HumanoidBones.Find(skeleton.Names, skeleton.Parents));

    /// <summary>The way a limb points, from one bone to the next, with x to the body's left, y up and z to its front.</summary>
    private static Vector3 Body(RetargetSkeleton skeleton, Matrix4x4[] globals, HumanBone start, HumanBone end)
    {
        var way = globals[skeleton.Bones[end]].Translation - globals[skeleton.Bones[start]].Translation;
        return Vector3.Normalize(Vector3.Transform(way, Quaternion.Inverse(skeleton.Facing)));
    }
}
