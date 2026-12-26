using System.Text;

namespace Super.Tests.Link;

public class LinkOutboxTests
{
    [Fact]
    public void Drops_what_the_game_prints_when_too_much_waits_and_never_an_answer()
    {
        var outbox = new LinkOutbox();
        for (int i = 0; i < LinkOutbox.Most + 3; i++)
        {
            outbox.Print("log");
        }

        outbox.Say("ok 1");
        Assert.Equal(1, outbox.Said);

        var lines = new LinkLines();
        outbox.Empty(lines);
        string[] sent = Encoding.UTF8.GetString(lines.Written.Span).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(LinkOutbox.Most + 2, sent.Length);
        Assert.Equal(["ok 1", "dropped 3"], sent[^2..]);
        Assert.Equal(0, outbox.Said);
    }

    [Fact]
    public void Has_room_again_once_it_was_emptied()
    {
        var outbox = new LinkOutbox();
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < LinkOutbox.Most; i++)
            {
                outbox.Print("log");
            }

            var lines = new LinkLines();
            outbox.Empty(lines);
            Assert.DoesNotContain("dropped", Encoding.UTF8.GetString(lines.Written.Span));
        }
    }
}
