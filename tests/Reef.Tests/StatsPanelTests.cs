using Microsoft.Extensions.DependencyInjection;
using Super;
using Super.Testing;

namespace Reef.Tests;

public class StatsPanelTests
{
    [Fact]
    public void The_fish_row_shows_a_count_that_changed_after_the_panel_was_made()
    {
        var reef = new GrowingReef();
        using var run = HeadlessGame.Create<ReefGame>(1, services =>
        {
            services.AddSingleton<ReefSettings>(reef);
        });
        run.Ticks(1);
        Assert.Contains(run.ShownText, shown => shown.Text == "330");

        // Only the number the panel reads changes: the fish in the water were spawned at the start.
        reef.Tuna = 70;
        run.Ticks(1);

        Assert.Contains(run.ShownText, shown => shown.Text == "370");
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "330");
    }

    private sealed class GrowingReef : ReefSettings
    {
        public int Tuna { get; set; } = 30;

        public override IReadOnlyList<Species> Species =>
        [
            new("reef/tilapia/tilapia.glb", 0.5f, 300, 3, 1.6f, 3.2f, 0.7f, 2.5f),
            new("reef/tuna/tuna.fbx", 1.8f, Tuna, 1, 4.5f, 7f, 2.5f, 5f),
        ];

        public override int CoralClusters => 2;

        public override ModelRef Model(Content content, string name) => name == Coral || name == SoftCoral ? ModelRef.Cylinder : ModelRef.Capsule;

        public override Surface Material(Content content, string name) => new();
    }
}
