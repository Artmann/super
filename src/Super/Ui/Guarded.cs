namespace Super.Ui;

/// <summary>
/// Shows <paramref name="Content"/>, and something else in its place when describing it fails: when the <c>Body</c> of
/// a component in it throws, or gives no view. The rest of the interface is drawn as usual. It's for a part that comes
/// from somewhere a game can't vouch for, such as a mod, so one mistake there doesn't stop the game.
/// </summary>
/// <param name="Content">What to show. Give it a component that asks the mod in its own <c>Body</c>, so that call is caught too.</param>
/// <param name="Otherwise">
/// Gives what to show when the content failed, from what was thrown. It runs once for a failure, as the <c>Body</c> of
/// a component, so it can read the theme and keep state, and it's the place to write the mistake down.
/// </param>
/// <remarks>
/// Content that failed stays failed: it isn't described again, so a mistake that's still there isn't thrown every
/// frame, and what <paramref name="Otherwise"/> shows can be clicked and can keep its state. To try the content again,
/// give the view another <c>Id</c>. What <paramref name="Otherwise"/> itself throws isn't caught here.
/// It catches what's thrown while the content is described, the first time or after its state changed. It doesn't
/// catch what's thrown later: by a click handler, by a function given to <c>Use</c> when it's run again between
/// descriptions, or while the content is laid out and drawn, as a <c>Canvas</c> is. A tooltip or a drag preview of
/// the content is described on its own, outside the guard.
/// </remarks>
public sealed record Guarded(UiView Content, Func<Exception, UiView> Otherwise) : UiView
{
    public override UiView Body => Content;
}

/// <summary>
/// What a <see cref="Guarded"/> view shows once its content failed. It's the same view for as long as the failure is
/// the same one, whatever function the game hands in each frame, so the function runs once.
/// </summary>
internal sealed record GuardFallback(Exception Error, Func<Exception, UiView> Otherwise) : UiView
{
    public override UiView Body => Otherwise(Error);

    public bool Equals(GuardFallback? other) => other is not null && ReferenceEquals(Error, other.Error);

    public override int GetHashCode() => Error.GetHashCode();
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
        if (hooks.Failure is { } failed && node.View is Guarded stillFailed)
        {
            Show(node, new GuardFallback(failed, stillFailed.Otherwise));
            return;
        }

        try
        {
            var body = hooks.Run(node.View, node.Environment, static component => component.Body);
            // Layout would only find this later, where no guard is and nothing says whose it was.
            Show(node, body ?? throw new InvalidOperationException($"The Body of {node.View.GetType().Name} gave no view."));
        }
        catch (Exception error) when (node.View is Guarded guarded)
        {
            Fail(node, hooks, guarded, error);
        }
    }

    /// <summary>Nothing about the node changed, but something below it did. Returns whether anything changed.</summary>
    public static bool UpdateBelow(UiNode node, UiBodyHooks? hooks, UiEnvironment inherited)
    {
        try
        {
            return UiChildren.UpdateInPlace(node.Children, inherited);
        }
        catch (Exception error) when (node.View is Guarded guarded && hooks is { Failure: null })
        {
            Fail(node, hooks, guarded, error);
            return true;
        }
    }

    /// <summary>What was built of the content is in no state to keep, so it's all let go before the other view is shown.</summary>
    private static void Fail(UiNode node, UiBodyHooks hooks, Guarded guarded, Exception error)
    {
        foreach (var child in node.Children)
        {
            child?.Unmount();
        }

        node.Children.Clear();
        hooks.Failure = error;
        Show(node, new GuardFallback(error, guarded.Otherwise));
    }

    private static void Show(UiNode node, UiView body) =>
        UiChildren.Reconcile(node, node.Children, UiChildViews.One(body), node.Environment, static (parent, child) => new UiNode(parent.Tree, parent, child));
}
