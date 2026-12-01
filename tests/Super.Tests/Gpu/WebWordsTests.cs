using Rendition.Gpu;
using Rendition.Gpu.Web;

namespace Super.Tests.GpuLayer;

/// <summary>
/// How the browser's GPU layer sets bind groups: WebGPU's group for a bind group depends on the pipeline it is drawn
/// with, so a bind group is set at the draw that uses it, turned into the group made for that draw's pipeline.
/// </summary>
public class WebWordsTests
{
    private const int First = 1;
    private const int Second = 2;

    // Pipeline 1 reads groups 0 and 1, pipeline 2 only group 1. The web group for a bind group is 100 times the
    // pipeline plus 10 times the group plus the bind group.
    private static readonly WebWords Words = new(
        pipeline => pipeline == First ? 0b11 : 0b10,
        (pipeline, group, bindGroup) => pipeline * 100 + group * 10 + bindGroup);

    [Fact]
    public void A_bind_group_is_set_at_the_draw_as_the_group_made_for_its_pipeline()
    {
        var list = new CommandList();
        list.BeginRenderPass([], null);
        list.SetBindGroup(0, new BindGroupId(5));
        list.SetBindGroup(1, new BindGroupId(6));
        list.SetPipeline(new PipelineId(First));
        list.Draw(3, 1, 0, 0);
        list.SetPipeline(new PipelineId(Second));
        list.Draw(3, 1, 0, 0);
        list.EndPass();

        var sent = Sent(Words.Rewrite(list.Words));

        Assert.Equal(
            [
                "BeginRenderPass", "SetPipeline 1", "SetBindGroup 0 105", "SetBindGroup 1 116", "Draw",
                "SetPipeline 2", "SetBindGroup 1 216", "Draw", "EndPass",
            ],
            sent);
    }

    [Fact]
    public void A_group_that_stays_the_same_is_sent_once_a_pass()
    {
        var list = new CommandList();
        list.SetBindGroup(1, new BindGroupId(6));
        list.SetPipeline(new PipelineId(Second));
        for (int pass = 0; pass < 2; pass++)
        {
            list.BeginRenderPass([], null);
            list.Draw(3, 1, 0, 0);
            list.Draw(3, 1, 0, 0);
            list.EndPass();
        }

        var sent = Sent(Words.Rewrite(list.Words));

        Assert.Equal(2, sent.Count(command => command == "SetBindGroup 1 216"));
        Assert.Equal(4, sent.Count(command => command == "Draw"));
    }

    [Fact]
    public void Draws_that_change_nothing_resolve_no_groups_and_a_changed_group_is_sent_at_the_next_draw()
    {
        int resolved = 0;
        var words = new WebWords(
            pipeline => 0b11,
            (pipeline, group, bindGroup) =>
            {
                resolved++;
                return pipeline * 100 + group * 10 + bindGroup;
            });
        var list = new CommandList();
        list.BeginRenderPass([], null);
        list.SetBindGroup(0, new BindGroupId(5));
        list.SetBindGroup(1, new BindGroupId(6));
        list.SetPipeline(new PipelineId(First));
        list.Draw(3, 1, 0, 0);
        list.SetPipeline(new PipelineId(First));
        list.SetBindGroup(1, new BindGroupId(6));
        list.Draw(3, 1, 0, 0);
        list.Draw(3, 1, 0, 0);
        list.SetBindGroup(0, new BindGroupId(7));
        list.Draw(3, 1, 0, 0);
        list.EndPass();

        var sent = Sent(words.Rewrite(list.Words));

        // Two groups for the first draw, and two again for the last, after group 0 changed.
        Assert.Equal(4, resolved);
        Assert.Equal(
            [
                "BeginRenderPass", "SetPipeline 1", "SetBindGroup 0 105", "SetBindGroup 1 116", "Draw",
                "SetPipeline 1", "Draw", "Draw", "SetBindGroup 0 107", "Draw", "EndPass",
            ],
            sent);
    }

    [Fact]
    public void A_draw_without_a_group_its_pipeline_reads_is_named()
    {
        var list = new CommandList();
        list.BeginRenderPass([], null);
        list.SetBindGroup(1, new BindGroupId(6));
        list.SetPipeline(new PipelineId(First));
        list.Draw(3, 1, 0, 0);
        list.EndPass();

        var error = Assert.Throws<InvalidOperationException>(() => Words.Rewrite(list.Words));
        Assert.Equal("Pipeline 1 reads group 0, but no bind group was set there before it drew.", error.Message);
    }

    // The commands in the words, with the pipeline and bind group arguments that matter here.
    private static List<string> Sent(ReadOnlySpan<int> words)
    {
        var sent = new List<string>();
        int at = 0;
        while (at < words.Length)
        {
            var command = (Command)words[at];
            sent.Add(command switch
            {
                Command.SetPipeline => $"SetPipeline {words[at + 1]}",
                Command.SetBindGroup => $"SetBindGroup {words[at + 1]} {words[at + 2]}",
                _ => command.ToString(),
            });
            at += CommandListExtensions.LengthOf(words[at..]);
        }

        return sent;
    }
}
