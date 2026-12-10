using System.Numerics;
using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

/// <summary>
/// How many words each command takes, which the browser's layer and the test devices walk a list with. A length that
/// is off by one lands the walk inside the next command's arguments.
/// </summary>
public class CommandLengthTests
{
    [Fact]
    public void Walking_a_list_of_every_command_lands_on_each_command_in_turn()
    {
        var list = new CommandList();
        var texture = new TextureId(4);
        var buffer = new BufferId(5);
        list.ClearBuffer(buffer, 0, 16);
        list.Copy(buffer, 0, new BufferId(6), 0, 16);
        list.Copy(new TextureCopy(texture, 0, 0, 0, 1, 1, 0, 1), buffer, 0, 4);
        list.Copy(new TextureCopy(texture, 0, 0, 0, 1, 1, 0, 1), new TextureCopy(new TextureId(7), 0, 0, 0, 1, 1, 0, 1));
        list.WriteTimestamp(new QuerySetId(8), 0);
        list.BeginRenderPass([new ColorTarget(new ViewId(1), LoadOp.Clear, Vector4.Zero), new ColorTarget(new ViewId(2), LoadOp.Load, Vector4.One)],
            new DepthTarget(new ViewId(3), LoadOp.Clear, 0, ReadOnly: false));
        list.SetPipeline(new PipelineId(9));
        list.SetBindGroup(0, new BindGroupId(10));
        list.SetVertexBuffer(0, buffer, 0);
        list.SetIndexBuffer(buffer, 0);
        list.SetViewport(0, 0, 8, 8);
        list.SetScissor(0, 0, 8, 8);
        list.SetConstants(4, [1, 2, 3, 4, 5]);
        list.Draw(3, 1, 0, 0);
        list.DrawIndexed(3, 1, 0, 0, 0);
        list.DrawIndirect(buffer, 0);
        list.DrawIndirect(buffer, 0, indexed: true);
        list.EndPass();
        list.BeginComputePass();
        list.Dispatch(1, 1, 1);
        list.EndPass();

        var words = list.Words;
        var walked = new List<Command>();
        int at = 0;
        while (at < words.Length)
        {
            walked.Add((Command)words[at]);
            at += CommandListExtensions.LengthOf(words[at..]);
        }

        Assert.Equal(words.Length, at);
        Assert.Equal(
            [
                Command.ClearBuffer, Command.CopyBuffer, Command.CopyTextureToBuffer, Command.CopyTextureToTexture,
                Command.WriteTimestamp, Command.BeginRenderPass, Command.SetPipeline, Command.SetBindGroup,
                Command.SetVertexBuffer, Command.SetIndexBuffer, Command.SetViewport, Command.SetScissor,
                Command.SetConstants, Command.Draw, Command.DrawIndexed, Command.DrawIndirect, Command.DrawIndexedIndirect, Command.EndPass,
                Command.BeginComputePass, Command.Dispatch, Command.EndPass,
            ],
            walked);
    }

    [Fact]
    public void A_number_no_command_has_is_named()
    {
        var error = Assert.Throws<NotSupportedException>(() => CommandListExtensions.LengthOf([0]));

        Assert.Equal("There is no command 0.", error.Message);
    }
}
