using Rendition;

namespace Super.Tests.Animation;

public class HumanoidTests
{
    [Theory]
    // Mixamo, with and without the namespace, and with the prefix Blender's importer leaves.
    [InlineData("mixamorig:Hips", HumanBone.Hips)]
    [InlineData("mixamorig:LeftUpLeg", HumanBone.LeftUpperLeg)]
    [InlineData("mixamorig:RightLeg", HumanBone.RightLowerLeg)]
    [InlineData("mixamorig:LeftArm", HumanBone.LeftUpperArm)]
    [InlineData("mixamorig:RightForeArm", HumanBone.RightLowerArm)]
    [InlineData("mixamorig:LeftToeBase", HumanBone.LeftToes)]
    [InlineData("mixamorig:LeftHandIndex1", HumanBone.LeftIndex1)]
    [InlineData("mixamorig:RightHandPinky3", HumanBone.RightLittle3)]
    [InlineData("mixamorig1_LeftShoulder", HumanBone.LeftShoulder)]
    [InlineData("Neck", HumanBone.Neck)]
    // Unreal's mannequin, and Quaternius' Universal Animation Library, which names its joints the same way.
    [InlineData("pelvis", HumanBone.Hips)]
    [InlineData("neck_01", HumanBone.Neck)]
    [InlineData("clavicle_l", HumanBone.LeftShoulder)]
    [InlineData("upperarm_r", HumanBone.RightUpperArm)]
    [InlineData("lowerarm_l", HumanBone.LeftLowerArm)]
    [InlineData("thigh_r", HumanBone.RightUpperLeg)]
    [InlineData("calf_l", HumanBone.LeftLowerLeg)]
    [InlineData("ball_r", HumanBone.RightToes)]
    [InlineData("index_01_l", HumanBone.LeftIndex1)]
    [InlineData("thumb_03_r", HumanBone.RightThumb3)]
    // Blender's own, as KayKit's and XCVG's rigs have them.
    [InlineData("upperleg.l", HumanBone.LeftUpperLeg)]
    [InlineData("wrist.r", HumanBone.RightHand)]
    [InlineData("Shin.L", HumanBone.LeftLowerLeg)]
    [InlineData("IndexP.L", HumanBone.LeftIndex1)]
    [InlineData("MiddleI.R", HumanBone.RightMiddle2)]
    [InlineData("ThumbD.L", HumanBone.LeftThumb3)]
    // VRM.
    [InlineData("J_Bip_C_Hips", HumanBone.Hips)]
    [InlineData("J_Bip_L_UpperArm", HumanBone.LeftUpperArm)]
    [InlineData("J_Bip_L_UpperLeg", HumanBone.LeftUpperLeg)]
    [InlineData("J_Bip_R_Little2", HumanBone.RightLittle2)]
    // Rigify's deform bones.
    [InlineData("DEF-upper_arm.L", HumanBone.LeftUpperArm)]
    [InlineData("DEF-thigh.R", HumanBone.RightUpperLeg)]
    [InlineData("DEF-thigh.L", HumanBone.LeftUpperLeg)]
    [InlineData("DEF-f_ring.03.L", HumanBone.LeftRing3)]
    // 3ds Max Biped, whose fingers are numbered from the thumb.
    [InlineData("Bip01 Pelvis", HumanBone.Hips)]
    [InlineData("Bip01 L Thigh", HumanBone.LeftUpperLeg)]
    [InlineData("Bip001 R Toe0", HumanBone.RightToes)]
    [InlineData("Bip01 L Finger0", HumanBone.LeftThumb1)]
    [InlineData("Bip01 L Finger01", HumanBone.LeftThumb2)]
    [InlineData("Bip01 R Finger12", HumanBone.RightIndex3)]
    [InlineData("Bip01 L Finger4", HumanBone.LeftLittle1)]
    // Unity's humanoid names.
    [InlineData("LeftUpperArm", HumanBone.LeftUpperArm)]
    [InlineData("LeftUpperLeg", HumanBone.LeftUpperLeg)]
    [InlineData("Right Index Proximal", HumanBone.RightIndex1)]
    [InlineData("Left Ring Intermediate", HumanBone.LeftRing2)]
    [InlineData("Left Thumb Distal", HumanBone.LeftThumb3)]
    public void Recognises_each_naming_convention(string name, HumanBone bone)
    {
        Assert.Equal(bone, HumanBoneNames.Recognise(name));
    }

    [Theory]
    [InlineData("mixamorig:Spine1")]
    [InlineData("mixamorig:HeadTop_End")]
    [InlineData("mixamorig:LeftHandIndex4")]
    [InlineData("mixamorig:LeftToe_End")]
    [InlineData("kneeIK.l")]
    [InlineData("handslot.r")]
    [InlineData("Bip01")]
    [InlineData("Bip01 L Finger13")]
    [InlineData("Armature")]
    // A side is a bone's own, so a middle bone with one, or a limb without one, isn't a bone.
    [InlineData("head.l")]
    [InlineData("upperarm")]
    [InlineData("hand_l_r")]
    public void Recognises_no_bone_in_other_joints(string name)
    {
        Assert.Null(HumanBoneNames.Recognise(name));
    }

    [Fact]
    public void Picks_the_joint_nearest_the_root_when_two_have_a_bones_name()
    {
        // KayKit's arm ends in a wrist that holds a hand joint.
        string[] names = ["hips", "upperarm.l", "lowerarm.l", "wrist.l", "hand.l"];
        int[] parents = [-1, 0, 1, 2, 3];

        var bones = HumanoidBones.Find(names, parents);

        Assert.Equal(3, bones[HumanBone.LeftHand]);
    }

    [Theory]
    [InlineData(1, new[] { 1, -1, -1 })]
    [InlineData(2, new[] { 1, 2, -1 })]
    [InlineData(3, new[] { 1, 2, 3 })]
    [InlineData(4, new[] { 1, 2, 4 })]
    [InlineData(5, new[] { 1, 3, 5 })]
    public void Spreads_a_spine_of_any_length_over_spine_chest_and_upper_chest(int length, int[] expected)
    {
        var names = new List<string> { "hips" };
        var parents = new List<int> { -1 };
        for (int i = 0; i < length; i++)
        {
            names.Add($"vertebra{i}");
            parents.Add(i);
        }

        names.Add("neck");
        parents.Add(length);
        names.Add("head");
        parents.Add(length + 1);

        var bones = HumanoidBones.Find(names, parents);

        Assert.Equal(expected, new[] { bones[HumanBone.Spine], bones[HumanBone.Chest], bones[HumanBone.UpperChest] });
        Assert.Equal(length + 1, bones[HumanBone.Neck]);
    }

    [Fact]
    public void Finds_the_spine_up_to_the_head_when_there_is_no_neck()
    {
        string[] names = ["hips", "spine", "chest", "head"];
        int[] parents = [-1, 0, 1, 2];

        var bones = HumanoidBones.Find(names, parents);

        Assert.Equal(-1, bones[HumanBone.Neck]);
        Assert.Equal(1, bones[HumanBone.Spine]);
        Assert.Equal(2, bones[HumanBone.Chest]);
    }

    [Fact]
    public void Finds_the_hips_neck_and_head_of_a_rigify_spine()
    {
        string[] names = ["DEF-spine", "DEF-spine.001", "DEF-spine.002", "DEF-spine.003", "DEF-spine.004", "DEF-spine.005", "DEF-spine.006"];
        int[] parents = [-1, 0, 1, 2, 3, 4, 5];

        var bones = HumanoidBones.Find(names, parents);

        Assert.Equal(0, bones[HumanBone.Hips]);
        Assert.Equal(4, bones[HumanBone.Neck]);
        Assert.Equal(6, bones[HumanBone.Head]);
        Assert.Equal([1, 2, 3], new[] { bones[HumanBone.Spine], bones[HumanBone.Chest], bones[HumanBone.UpperChest] });
    }

    [Fact]
    public void Chosen_joints_win_over_names_and_keep_their_spine_bone()
    {
        string[] names = ["root", "body", "a", "b", "c", "d", "neck", "head", "LeftHand"];
        int[] parents = [-1, 0, 1, 2, 3, 4, 5, 6, 5];
        var chosen = new Dictionary<HumanBone, int> { [HumanBone.Hips] = 1, [HumanBone.Chest] = 4, [HumanBone.LeftHand] = -1 };

        var bones = HumanoidBones.Find(names, parents, chosen);

        Assert.Equal(1, bones[HumanBone.Hips]);
        Assert.Equal([2, 4, 5], new[] { bones[HumanBone.Spine], bones[HumanBone.Chest], bones[HumanBone.UpperChest] });
        Assert.Equal(-1, bones[HumanBone.LeftHand]);
    }

    [Fact]
    public void Lists_the_required_bones_a_skeleton_lacks()
    {
        string[] names = ["hips", "spine", "head", "upperarm.l", "lowerarm.l", "hand.l", "upperarm.r", "lowerarm.r", "hand.r"];
        int[] parents = [-1, 0, 1, 1, 3, 4, 1, 6, 7];

        var bones = HumanoidBones.Find(names, parents);

        Assert.Equal(
            [HumanBone.LeftUpperLeg, HumanBone.LeftLowerLeg, HumanBone.LeftFoot, HumanBone.RightUpperLeg, HumanBone.RightLowerLeg, HumanBone.RightFoot],
            bones.Missing);
    }

    [Theory]
    [InlineData(HumanBone.LeftUpperArm, HumanBone.RightUpperArm)]
    [InlineData(HumanBone.RightToes, HumanBone.LeftToes)]
    [InlineData(HumanBone.LeftLittle3, HumanBone.RightLittle3)]
    [InlineData(HumanBone.Head, HumanBone.Head)]
    public void Mirrors_a_bone_to_the_other_side(HumanBone bone, HumanBone mirrored)
    {
        Assert.Equal(mirrored, bone.Mirror());
    }
}
