using System.Numerics;
using Rendition;

namespace Super.Cook.Tests;

public sealed class ModelSocketTests : TempFolders
{
    private const string Walk = """{ "file": "walk.gltf", "name": "Walk" }""";

    private static string Sidecar(string sockets) => $$"""{ "animations": [{{Walk}}], "sockets": [{{sockets}}] }""";

    private string Problem(string sockets)
    {
        var (result, _) = WalkingRig.Cook(Temp(), Sidecar(sockets));
        Assert.False(result.Succeeded);
        return Assert.Single(result.Problems, p => p.IsError).Message;
    }

    [Fact]
    public void Sockets_in_the_settings_are_on_the_cooked_skeleton()
    {
        var model = WalkingRig.CookModel(Temp(), Sidecar("""
            { "name": "grip", "joint": "hips", "offset": [0.1, 0.2, 0.3], "rotation": [0, 90, 0] },
            { "name": "belt", "joint": "hips" }
            """));

        var sockets = model.Skeleton!.Sockets;
        Assert.Equal(["grip", "belt"], sockets.Select(socket => socket.Name));
        Assert.All(sockets, socket => Assert.Equal(model.Skeleton.IndexOf("hips"), socket.Joint));
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), sockets[0].Position);

        // 90 degrees about y turns the socket's z onto x.
        var z = Vector3.Transform(Vector3.UnitZ, sockets[0].Rotation);
        Assert.Equal(1f, z.X, 1e-6f);
        Assert.Equal(0f, z.Z, 1e-6f);
        Assert.Equal((Vector3.Zero, Quaternion.Identity), (sockets[1].Position, sockets[1].Rotation));
    }

    [Fact]
    public void A_model_without_sockets_cooks_the_same_bytes_as_before_sockets()
    {
        var model = WalkingRig.CookModel(Temp(), $$"""{ "animations": [{{Walk}}] }""");

        // The rig comes after the header and the mesh names, and starts with 1 for a skeleton without sockets.
        using var reader = new BinaryReader(new MemoryStream(model.ToBytes()));
        reader.ReadUInt32();
        reader.ReadInt32();
        int meshNames = reader.ReadInt32();
        for (int i = 0; i < meshNames; i++)
        {
            reader.ReadString();
        }

        Assert.Equal(1, reader.ReadByte());
        Assert.Empty(model.Skeleton!.Sockets);
    }

    [Fact]
    public void A_socket_on_an_unknown_joint_lists_the_joints()
    {
        Assert.StartsWith(
            "Socket \"grip\" names the joint \"hand\", but the model has none called that. It has: ",
            Problem("""{ "name": "grip", "joint": "hand" }"""));
    }

    [Fact]
    public void A_socket_named_like_a_joint_is_an_error()
    {
        Assert.Equal(
            "Socket \"hips\" has the name of a joint. Give it a name of its own, so a name finds one place.",
            Problem("""{ "name": "hips", "joint": "hips" }"""));
    }

    [Fact]
    public void Two_sockets_with_one_name_are_an_error()
    {
        Assert.Equal(
            "Socket \"grip\" is named twice. Give each socket its own name.",
            Problem("""{ "name": "grip", "joint": "hips" }, { "name": "grip", "joint": "hips", "offset": [0, 1, 0] }"""));
    }

    [Fact]
    public void A_socket_needs_a_name()
    {
        Assert.Equal(
            "Socket \"\" has no name. Name it, such as \"weapon_r\", to attach things to it by that name.",
            Problem("""{ "joint": "hips" }"""));
    }

    [Fact]
    public void An_offset_without_three_numbers_is_an_error()
    {
        Assert.Equal(
            "Socket \"grip\" needs three numbers for its offset and its rotation: x, y and z.",
            Problem("""{ "name": "grip", "joint": "hips", "offset": [0, 1] }"""));
    }
}
