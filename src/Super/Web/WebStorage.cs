using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// The page's <c>localStorage</c>, through <c>loader.js</c>. A browser that refuses it, such as one in a private window
/// that is full, says so in the console and the game plays on, keeping what it saves until the page closes.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class WebStorage : IPageStorage
{
    public string[] Kept(string prefix) => KeptPairs(prefix);

    public void Keep(string key, string text) => KeepText(key, text);

    public void Forget(string key) => ForgetKey(key);

    [JSImport("kept", "super")]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    private static partial string[] KeptPairs(string prefix);

    [JSImport("keep", "super")]
    private static partial void KeepText(string key, string text);

    [JSImport("forget", "super")]
    private static partial void ForgetKey(string key);
}
