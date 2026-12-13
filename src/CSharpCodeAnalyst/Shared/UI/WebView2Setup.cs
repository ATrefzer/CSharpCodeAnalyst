using System.Drawing;
using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace CSharpCodeAnalyst.Shared.UI;

/// <summary>
///     Shared initialisation for the embedded WebView2 views (Code Explorer graph, Feature Map): one
///     user-data folder, offline assets from a folder next to the executable served under a virtual
///     host, and the same development settings everywhere.
/// </summary>
internal static class WebView2Setup
{
    /// <summary>
    ///     Creates the browser for <paramref name="webView" /> and maps
    ///     <c>https://<paramref name="virtualHost" />/</c> to <paramref name="webFolder" /> (relative to the
    ///     application directory). The caller subscribes its events and then sets <c>Source</c>.
    /// </summary>
    /// <returns>The core, or null when the control was torn down during the async init (e.g. the app is closing).</returns>
    public static async Task<CoreWebView2?> InitializeAsync(WebView2 webView, string virtualHost, string webFolder)
    {
        // Use an explicit, writable user-data folder so the app also works when
        // installed under a read-only location (e.g. Program Files).
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CSharpCodeAnalyst", "WebView2");
        Directory.CreateDirectory(userDataFolder);

        // Transparent default background: until the page paints (during the cold start) the
        // WPF LoadingOverlay behind the WebView shows through instead of a white flash.
        webView.DefaultBackgroundColor = Color.Transparent;

        var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await webView.EnsureCoreWebView2Async(environment);

        var core = webView.CoreWebView2;
        if (core is null)
        {
            return null;
        }

        // Development: never serve cached HTML/JS so edited assets always take effect.
        await core.CallDevToolsProtocolMethodAsync(
            "Network.setCacheDisabled", "{\"cacheDisabled\":true}");

        // Serve the local Web folder (copied next to the exe) under the virtual host.
        var webRoot = Path.Combine(AppContext.BaseDirectory, webFolder);
        core.SetVirtualHostNameToFolderMapping(
            virtualHost, webRoot, CoreWebView2HostResourceAccessKind.Allow);

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = true; // helpful during development
        return core;
    }
}
