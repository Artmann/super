namespace Super.Ui;

/// <summary>
/// Shows <paramref name="Content"/>, and something else in its place when describing it fails: when the <c>Body</c> of
/// a component in it throws. The rest of the interface is drawn as usual. It's for a part that comes from somewhere a
/// game can't vouch for, such as a mod, so one mistake there doesn't stop the game.
/// </summary>
/// <param name="Content">What to show.</param>
/// <param name="Otherwise">
/// Gives what to show when the content failed, from what was thrown. It runs each time it fails, so it's also the place
/// to write the mistake down. The content is tried again when this view is described anew.
/// </param>
/// <remarks>
/// It catches what's thrown while the content is described, the first time or after its state changed. It doesn't
/// catch what a click handler throws, or a function given to <c>Use</c> when it's run again between descriptions.
/// </remarks>
public sealed record Guarded(UiView Content, Func<Exception, UiView> Otherwise) : UiView
{
    public override UiView Body => Content;
}

/// <summary>
/// Brings a component's node up to date, and when the component is a <see cref="Guarded"/> view, catches what's thrown
/// below it and shows what the view has for that.
/// </summary>
internal static class UiGuard
{
    /// <summary>Runs the component's Body and brings the node's one child up to date with it.</summary>
    public static void Describe(UiNode node, UiBodyHooks hooks)
    {
        try
        {
            var body = hooks.Run(node.View, node.Environment, static component => component.Body);
            Show(node, body);
        }
        catch (Exception error) when (node.View is Guarded guarded)
        {
            Fail(node, guarded, error);
        }
    }

    /// <summary>Nothing about the node changed, but something below it did. Returns whether anything changed.</summary>
    public static bool UpdateBelow(UiNode node, UiEnvironment inherited)
    {
        try
        {
            return UiChildren.UpdateInPlace(node.Children, inherited);
        }
        catch (Exception error) when (node.View is Guarded guarded)
        {
            Fail(node, guarded, error);
            return true;
        }
    }

    /// <summary>What was built of the content is in no state to keep, so it's all let go before the other view is shown.</summary>
    private static void Fail(UiNode node, Guarded guarded, Exception error)
    {
        foreach (var child in node.Children)
        {
            child?.Unmount();
        }

        node.Children.Clear();
        Show(node, guarded.Otherwise(error));
    }

    private static void Show(UiNode node, UiView body) =>
        UiChildren.Reconcile(node, node.Children, UiChildViews.One(body), node.Environment, static (parent, child) => new UiNode(parent.Tree, parent, child));
}
