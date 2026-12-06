using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.CodeGraph.Contracts;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Features.Graph;
using CSharpCodeAnalyst.Features.Graph.RenderOptions;
using CSharpCodeAnalyst.Features.Help;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Contracts;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Wpf;
using Microsoft.Web.WebView2.Core;

namespace CSharpCodeAnalyst.Features.WebGraph;

/// <summary>
///     Hosts a WebView2 that renders the code graph with Cytoscape.js.
///     It is a render adapter over the shared <see cref="GraphViewState" />: it observes
///     <see cref="GraphViewState.Changed" />, serializes the model's graph, and drives the
///     model back (expand/collapse, …). User interactions are translated into existing
///     MessageBus messages (e.g. a node click fills the Info panel), so no new UI is needed.
///     Assets are served strictly offline from the output directory via a virtual host.
/// </summary>
public partial class WebGraphControl : UserControl
{

    // Virtual host. The page is reachable under https://csharp-code-analyst.local/index.html
    private const string VirtualHost = "csharp-code-analyst.local";

    private static readonly JsonSerializerOptions MessageJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // Coalesces bursts of GraphChanged events into a single (expensive) re-layout.
    private readonly DispatcherTimer _renderDebounce;

    // Relationships behind each drawn edge, keyed by edge id, captured at render time
    // A click/right-click on an edge looks it up here.
    private IReadOnlyDictionary<string, WebEdgeInfo> _edgeInfos = new Dictionary<string, WebEdgeInfo>();

    private bool _initialized;

    // True once the JS side reported {type:"ready"} and can accept renderGraph() calls.
    private bool _isWebReady;

    // A graph change arrived while the tab was hidden; render when it becomes visible.
    private bool _pendingRender;
    private IPublisher? _publisher;

    // Full-model explorer, queried only when the missing-neighbor badge option is enabled.
    private ICodeGraphExplorer? _explorer;

    // Used for the large-graph warning limit (read live so Settings changes take effect).
    private AppSettings? _settings;

    private GraphViewState? _state;
    private IUserNotification? _userNotification;

    public WebGraphControl()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        // Cytoscape needs a correctly sized container. While the tab is hidden the
        // WebView has no size, so we defer rendering and re-fit once it is shown again.
        IsVisibleChanged += OnIsVisibleChanged;

        _renderDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _renderDebounce.Tick += (_, _) =>
        {
            _renderDebounce.Stop();
            RenderCurrentGraph();
        };
    }

    /// <summary>
    ///     Wires the web view to the shared model both views use. Called once at start-up.
    /// </summary>
    public void Initialize(GraphViewState state, IPublisher publisher, ISubscriber subscriber, AppSettings settings, IUserNotification userNotification, ICodeGraphExplorer? explorer = null)
    {
        _state = state;
        _publisher = publisher;
        _settings = settings;
        _userNotification = userNotification;
        _explorer = explorer;
        _state.Changed += OnStateChanged;

        // The hover-highlight mode is chosen in the ribbon; forward changes to JS,
        // which does the actual (local, per-hover) highlighting.
        _state.HighlightModeChanged += OnHighlightModeChanged;

        // The layout algorithm is chosen in the ribbon; forward changes to JS, which
        // re-runs the matching Cytoscape layout extension on the current elements.
        _state.LayoutChanged += OnLayoutChanged;

        // Flags / search highlights restyle existing elements without a re-layout.
        _state.DecorationsChanged += OnDecorationsChanged;

        // Missing-neighbor badges toggle live without a re-layout.
        _state.MissingNeighborsVisibilityChanged += OnMissingNeighborsVisibilityChanged;

        // The ribbon's Layout split button drives render-only operations. The model is
        // unchanged, so these come over the bus rather than through GraphViewState.Changed.
        subscriber.Subscribe<RelayoutGraphRequest>(_ => Dispatcher.Invoke(Relayout));
        subscriber.Subscribe<RefitGraphRequest>(_ => Dispatcher.Invoke(Refit));

        // Emergency stop for a runaway render: kill the render process and reload.
        subscriber.Subscribe<CancelWebRenderRequest>(_ => Dispatcher.Invoke(CancelRender));

        // Image export: the web canvas can't be captured as a WPF element, so we produce it
        // in JS (cy.png) and save it here.
        subscriber.Subscribe<ExportWebGraphRequest>(msg => Dispatcher.Invoke(() => OnExportRequested(msg)));

        // Tell the page while an in-app CodeElement drag is running so it only accepts our drags.
        CodeElementDragDrop.DragActiveChanged += OnExternalDragActiveChanged;
    }

    private void OnExternalDragActiveChanged(bool isActive)
    {
        if (!_isWebReady || WebView.CoreWebView2 is null)
        {
            return;
        }

        _ = WebView.CoreWebView2.ExecuteScriptAsync($"setExternalDragActive({(isActive ? "true" : "false")});");
    }

    private void OnExportRequested(ExportWebGraphRequest request)
    {
        switch (request.Format)
        {
            case WebGraphExportFormat.Png:
                _ = ExportPngAsync();
                break;
            case WebGraphExportFormat.Svg:
                _ = ExportSvgAsync();
                break;
            case WebGraphExportFormat.ClipboardPng:
                _ = CopyPngToClipboardAsync();
                break;
        }
    }

    /// <summary>
    ///     Asks Cytoscape for a PNG of the whole graph (base64), then saves it to a file.
    ///     <c>cy.png({ output: 'base64' })</c> returns the raw base64 (no data: prefix).
    /// </summary>
    private async Task ExportPngAsync()
    {
        var core = WebView.CoreWebView2;
        if (!_isWebReady || core is null)
        {
            return;
        }

        try
        {
            var resultJson = await core.ExecuteScriptAsync("exportPngBase64()");

            // ExecuteScriptAsync returns the result JSON-encoded (a quoted string here).
            var base64 = JsonSerializer.Deserialize<string>(resultJson);
            if (string.IsNullOrEmpty(base64))
            {
                return;
            }

            var path = _userNotification?.ShowSaveFileDialog("PNG files (*.png)|*.png", "Export to PNG",
                new FileDialogOptions { DefaultExt = ".png" });
            if (path is null)
            {
                return;
            }

            await File.WriteAllBytesAsync(path, Convert.FromBase64String(base64));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WebGraph] PNG export failed: {ex}");
            MessageBox.Show($"PNG export failed:\n{ex.Message}", "Web Graph View",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    ///     Asks Cytoscape for an SVG of the whole graph (via the cytoscape-svg extension),
    ///     then saves it to a file. Returns an empty string if the extension is missing.
    /// </summary>
    private async Task ExportSvgAsync()
    {
        var core = WebView.CoreWebView2;
        if (!_isWebReady || core is null)
        {
            return;
        }

        try
        {
            var resultJson = await core.ExecuteScriptAsync("exportSvg()");

            // ExecuteScriptAsync returns the result JSON-encoded (a quoted string here).
            var svg = JsonSerializer.Deserialize<string>(resultJson);
            if (string.IsNullOrEmpty(svg))
            {
                MessageBox.Show("SVG export is unavailable (the cytoscape-svg extension did not load).",
                    "Web Graph View", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var path = _userNotification?.ShowSaveFileDialog("SVG files (*.svg)|*.svg", "Export to SVG",
                new FileDialogOptions { DefaultExt = ".svg" });
            if (path is null)
            {
                return;
            }

            await File.WriteAllTextAsync(path, svg);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WebGraph] SVG export failed: {ex}");
            MessageBox.Show($"SVG export failed:\n{ex.Message}", "Web Graph View",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Copies a PNG of the whole graph to the clipboard (no file dialog).</summary>
    private async Task CopyPngToClipboardAsync()
    {
        var core = WebView.CoreWebView2;
        if (!_isWebReady || core is null)
        {
            return;
        }

        try
        {
            var resultJson = await core.ExecuteScriptAsync("exportPngBase64()");
            var base64 = JsonSerializer.Deserialize<string>(resultJson);
            if (string.IsNullOrEmpty(base64))
            {
                return;
            }

            using var stream = new MemoryStream(Convert.FromBase64String(base64));
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // decode now so the stream can close
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            Clipboard.SetImage(bitmap);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WebGraph] copy to clipboard failed: {ex}");
            MessageBox.Show($"Copy to clipboard failed:\n{ex.Message}", "Web Graph View",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDecorationsChanged()
    {
        Dispatcher.Invoke(PushDecorations);
    }

    /// <summary>
    ///     Restyles the existing elements for flags / search highlights — no re-layout. The
    ///     elements survive from the last render, so this works even while the tab is hidden.
    /// </summary>
    private void PushDecorations()
    {
        if (!_isWebReady || _state is null)
        {
            return;
        }

        var ps = _state.PresentationState;
        var flaggedNodes = _state.CodeGraph.Nodes.Keys.Where(ps.IsFlagged).ToList();
        var searchNodes = _state.CodeGraph.Nodes.Keys.Where(ps.IsSearchHighlighted).ToList();
        var flaggedEdges = _edgeInfos
            .Where(kv => ps.IsFlagged((kv.Value.SourceId, kv.Value.TargetId)))
            .Select(kv => kv.Key)
            .ToList();

        var payload = JsonSerializer.Serialize(new { flaggedNodes, searchNodes, flaggedEdges });
        _ = WebView.CoreWebView2?.ExecuteScriptAsync($"setDecorations({payload});");
    }

    private void OnMissingNeighborsVisibilityChanged(bool show)
    {
        Dispatcher.Invoke(() => PushMissingNeighbors(show));
    }

    /// <summary>
    ///     Toggles missing-neighbor badges on the existing nodes without triggering a re-layout.
    ///     When disabled, sends an empty map directly without touching the reverse index.
    /// </summary>
    private void PushMissingNeighbors(bool show)
    {
        if (!_isWebReady || _state is null)
        {
            return;
        }

        if (!show || _explorer is null)
        {
            _ = WebView.CoreWebView2?.ExecuteScriptAsync("setMissingNeighbors({});");
            return;
        }

        var counts = WebGraphBuilder.ComputeMissingNeighbors(
            _state.CodeGraph, _state.IsCollapsed, _state.ShowFlat, _state.HideFilter, _explorer);
        var payload = JsonSerializer.Serialize(
            counts.ToDictionary(kv => kv.Key, kv => new { incoming = kv.Value.Incoming, outgoing = kv.Value.Outgoing }));
        _ = WebView.CoreWebView2?.ExecuteScriptAsync($"setMissingNeighbors({payload});");
    }

    /// <summary>
    ///     Re-runs the layout on the current elements (full reposition). When hidden we defer
    ///     to a full re-render on becoming visible, since fcose needs a sized container.
    /// </summary>
    private void Relayout()
    {
        if (!_isWebReady)
        {
            return;
        }

        if (IsVisible)
        {
            _ = WebView.CoreWebView2?.ExecuteScriptAsync("relayoutGraph();");
        }
        else
        {
            _pendingRender = true;
        }
    }

    /// <summary>Recomputes size and fits the view without re-running the layout.</summary>
    private void Refit()
    {
        if (_isWebReady && IsVisible)
        {
            _ = WebView.CoreWebView2?.ExecuteScriptAsync("refitGraph();");
        }
    }

    /// <summary>
    ///     Aborts an in-progress render. The layout runs synchronously on the WebView2 render
    ///     thread, so a blocked run cannot be stopped by messaging — we terminate the render
    ///     process(es) outright, which ends the blocked JS immediately. The page is recovered
    ///     in <see cref="OnProcessFailed" /> (Reload); afterwards the normal render path runs
    ///     again, gated by the large-graph warning so the user can decline this time.
    /// </summary>
    private void CancelRender()
    {
        var core = WebView.CoreWebView2;
        if (core is null)
        {
            return;
        }

        _isWebReady = false;

        try
        {
            foreach (var info in core.Environment.GetProcessInfos())
            {
                if (info.Kind != CoreWebView2ProcessKind.Renderer)
                {
                    continue;
                }

                try
                {
                    Process.GetProcessById(info.ProcessId).Kill();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[WebGraph] could not kill render process {info.ProcessId}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WebGraph] cancel render failed: {ex}");
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // A terminated/crashed render process leaves a blank page; reload to recover. The
        // reloaded page reports "ready" again and the normal render path resumes.
        if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive))
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            _isWebReady = false;
            WebView.CoreWebView2?.Reload();
        });
    }

    private void OnHighlightModeChanged(HighlightMode mode)
    {
        Dispatcher.Invoke(() => PushHighlightMode(mode));
    }

    private void PushHighlightMode(HighlightMode mode)
    {
        _ = WebView.CoreWebView2?.ExecuteScriptAsync($"setHighlightMode('{mode}');");
    }

    private void OnLayoutChanged(string name)
    {
        Dispatcher.Invoke(() => PushLayout(name));
    }

    private void PushLayout(string name)
    {
        _ = WebView.CoreWebView2?.ExecuteScriptAsync($"setLayout('{name}');");
    }

    private void OnStateChanged()
    {
        // Changed is raised on the UI thread, but marshal defensively.
        Dispatcher.Invoke(() =>
        {
            if (IsVisible)
            {
                // Restart the debounce: many events in a row collapse into one render.
                _renderDebounce.Stop();
                _renderDebounce.Start();
            }
            else
            {
                // Don't lay out into a zero-size container; do it when shown.
                _pendingRender = true;
            }
        });
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || !_isWebReady)
        {
            return;
        }

        if (_pendingRender)
        {
            // A change happened while hidden -> render it now with a correct size.
            RenderCurrentGraph();
        }
        else
        {
            // Nothing changed, but the viewport may be stale -> just resize and re-fit.
            _ = WebView.CoreWebView2?.ExecuteScriptAsync("refitGraph();");
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The XAML designer (WpfSurface.exe) also raises Loaded for this control. Never spin
        // up WebView2 at design time — it fails there and pops our error dialog in the designer.
        if (System.ComponentModel.DesignerProperties.GetIsInDesignMode(this))
        {
            return;
        }

        // Loaded can fire more than once (tab switches). Initialize the WebView only once.
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            await InitializeWebViewAsync();
        }
        catch (Exception ex)
        {
            // Keep a missing WebView2 runtime from taking the whole app down.
            Debug.WriteLine($"[WebGraph] WebView2 init failed: {ex}");
            MessageBox.Show($"WebView2 initialization failed:\n{ex.Message}", "Web Graph View",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        // Use an explicit, writable user-data folder so the app also works when
        // installed under a read-only location (e.g. Program Files).
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CSharpCodeAnalyst", "WebView2");
        Directory.CreateDirectory(userDataFolder);

        // Transparent default background: until the page paints (during the cold start) the
        // WPF LoadingOverlay behind the WebView shows through instead of a white flash.
        WebView.DefaultBackgroundColor = Color.Transparent;

        var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await WebView.EnsureCoreWebView2Async(environment);

        var core = WebView.CoreWebView2;
        if (core is null)
        {
            // The control was torn down during the async init (e.g. the app is closing).
            return;
        }

        // Development: never serve cached HTML/JS so edited assets always take effect.
        await core.CallDevToolsProtocolMethodAsync(
            "Network.setCacheDisabled", "{\"cacheDisabled\":true}");

        // Serve the local Web folder (copied next to the exe) under the virtual host.
        var webRoot = Path.Combine(AppContext.BaseDirectory, "Features", "WebGraph", "Web");
        core.SetVirtualHostNameToFolderMapping(
            VirtualHost, webRoot, CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnWebMessageReceived;

        // Recover the page after we terminate the render process (the "stop rendering" action).
        core.ProcessFailed += OnProcessFailed;

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = true; // helpful during development
        WebView.AllowExternalDrop = true;

        WebView.Source = new Uri($"https://{VirtualHost}/index.html");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        HostMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<HostMessage>(e.WebMessageAsJson, MessageJsonOptions);
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[WebGraph] could not parse message '{e.WebMessageAsJson}': {ex.Message}");
            return;
        }

        if (message?.Type is null)
        {
            return;
        }

        switch (message.Type)
        {
            case "ready":
                _isWebReady = true;

                // The page has painted; drop the cold-start placeholder for good.
                LoadingOverlay.Visibility = Visibility.Collapsed;

                // Push the selected layout first so the initial render uses it.
                if (_state is not null)
                {
                    PushLayout(_state.LayoutName);
                }

                RenderCurrentGraph();
                if (_state is not null)
                {
                    PushHighlightMode(_state.HighlightMode);
                }

                break;

            case "nodeClicked":
                PublishNodeInfo(message.Id);
                break;

            case "edgeClicked":
                PublishEdgeInfo(message.Id);
                break;

            case "nodeDblClicked":
                ToggleCollapse(message.Id);
                break;

            case "backgroundClicked":
                // Clicking empty canvas clears the Info panel 
                _publisher?.Publish(new ClearQuickInfoRequest());
                break;

            case "selectionChanged":
                UpdateSelection(message.Ids);
                break;

            case "exploreSelected":
                ExploreSelected(message.Action);
                break;

            case "deleteSelected":
                _publisher?.Publish(new RemoveSelectedElementsRequest());
                break;

            case "contextMenu":
                ShowContextMenu(message);
                break;

            case "externalDrop":
                HandleExternalDrop(message.Text);
                break;
        }
    }

    private void HandleExternalDrop(string? droppedText)
    {
        if (_publisher is null || !CodeElementDragDrop.TryConsumeDrop(droppedText, out var elements))
        {
            return;
        }

        _publisher.Publish(new AddNodeToGraphRequest(elements, false));
    }

    /// <summary>
    ///     Double-click invokes the matching double-clickable node command (Expand / Collapse)
    ///     registered by the view model, so undo history and presentation state stay in sync.
    /// </summary>
    private void ToggleCollapse(string? id)
    {
        if (id is null || _state is null)
        {
            return;
        }

        var element = _state.CodeGraph.TryGetCodeElement(id);
        if (element is null)
        {
            return;
        }

        var command = _state.NodeCommands.FirstOrDefault(
            c => c.IsDoubleClickable && c.CanHandle(element) && c.CanExecute(element));
        command?.Invoke(element);
    }

    /// <summary>
    ///     Translates a web-side node click into the existing Info panel update
    /// </summary>
    private void PublishNodeInfo(string? id)
    {
        if (id is null || _state is null || _publisher is null)
        {
            return;
        }

        var graph = _state.CodeGraph;
        var element = graph.TryGetCodeElement(id);
        if (element is null)
        {
            return;
        }

        var factory = new QuickInfoFactory(graph);
        _publisher.Publish(new QuickInfoUpdateRequest([factory.CreateForCodeElement(element)]));
    }

    /// <summary>
    ///     A drawn edge stands for one or more relationships (a bundle when several);
    ///     clicking it shows the full list in the Info panel. The relationships were
    ///     captured at render time (<see cref="_edgeInfos" />), so we just look them up.
    /// </summary>
    private void PublishEdgeInfo(string? edgeId)
    {
        if (edgeId is null || _state is null || _publisher is null)
        {
            return;
        }

        if (!_edgeInfos.TryGetValue(edgeId, out var edge) || edge.Relationships.Count == 0)
        {
            return;
        }

        var factory = new QuickInfoFactory(_state.CodeGraph);
        _publisher.Publish(new QuickInfoUpdateRequest(factory.CreateForRelationships(edge.Relationships)));
    }

    private void UpdateSelection(List<string>? ids)
    {
        // The web selection is now canonical in the shared model; feed it there so the
        // toolbar / global commands (in the view model) act on it.
        _state?.SetSelection(ids ?? []);
    }

    /// <summary>
    ///     A keyboard shortcut in the web graph asked to expand the current selection by
    ///     following relationships. The actual exploration lives in the graph view model
    ///     (it owns the explorer, the undo stack and AddToGraph), so we only translate the
    ///     JS action into the corresponding request and publish it.
    /// </summary>
    private void ExploreSelected(string? action)
    {
        if (_publisher is null)
        {
            return;
        }

        ExploreDirection? direction = action switch
        {
            "outgoingRelationships" => ExploreDirection.OutgoingRelationships,
            "incomingRelationships" => ExploreDirection.IncomingRelationships,
            "outgoingDeep" => ExploreDirection.OutgoingRelationshipsDeep,
            "incomingDeep" => ExploreDirection.IncomingRelationshipsDeep,
            _ => null
        };

        if (direction is null)
        {
            return;
        }

        _publisher.Publish(new ExploreSelectedRequest(direction.Value));
    }

    /// <summary>
    ///     Builds the matching WPF context menu (reusing the existing command objects)
    ///     and opens it at the cursor. The commands act on the shared graph, so any change
    ///     flows back via GraphChanged and re-renders both views.
    /// </summary>
    private void ShowContextMenu(HostMessage message)
    {
        if (_state is null)
        {
            return;
        }

        var graph = _state.CodeGraph;

        var menu = message.Kind switch
        {
            "node" => BuildNodeMenu(graph, message.Id),
            "edge" => BuildEdgeMenu(message.Id),
            "background" => WebContextMenuFactory.BuildForGlobal(
                _state.GlobalCommands, GetSelectedElements(graph)),
            _ => null
        };

        if (menu is null || menu.Items.Count == 0)
        {
            return;
        }

        menu.PlacementTarget = WebView;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private ContextMenu? BuildNodeMenu(CodeGraph.Graph.CodeGraph graph, string? id)
    {
        var element = id is null ? null : graph.TryGetCodeElement(id);
        return element is null
            ? null
            : WebContextMenuFactory.BuildForNode(_state!.NodeCommands, element);
    }

    private ContextMenu? BuildEdgeMenu(string? edgeId)
    {
        if (edgeId is null || !_edgeInfos.TryGetValue(edgeId, out var edge) || edge.Relationships.Count == 0)
        {
            return null;
        }

        return WebContextMenuFactory.BuildForEdge(_state!.EdgeCommands, edge.SourceId, edge.TargetId, edge.Relationships);
    }

    private List<CodeElement> GetSelectedElements(CodeGraph.Graph.CodeGraph graph)
    {
        return _state!.SelectedIds
            .Select(graph.TryGetCodeElement)
            .OfType<CodeElement>()
            .ToList();
    }

    private void RenderCurrentGraph()
    {
        if (!_isWebReady || _state is null)
        {
            return;
        }

        var core = WebView.CoreWebView2;
        if (core is null)
        {
            return;
        }

        _renderDebounce.Stop();
        _pendingRender = false;

        // The node a render should anchor / focus on once the layout settles (e.g. the element
        // an explore or expand/collapse action was invoked on). Consume transient directives now
        // so they apply to exactly this render.
        var focusJson = JsonSerializer.Serialize(_state.ConsumeFocusHint());
        var resetLayout = _state.ConsumeResetLayout();

        var data = WebGraphBuilder.Build(
            _state.CodeGraph, _state.IsCollapsed, _state.ShowFlat, _state.ShowInformationFlow,
            _state.HideFilter, _state.PresentationState,
            _state.ShowMissingNeighbors ? _explorer : null);

        // Large-graph guard (restored from the old MSAGL GraphViewer): if too many nodes
        // would be drawn, ask first. On "No" we draw nothing and leave the model untouched,
        // so the user can still collapse / clear and try again.
        if (_settings is not null && data.NodeCount > _settings.WarningCodeElementLimit
            && !ConfirmLargeGraph(data.NodeCount))
        {
            _state.SetSelection([]);
            _edgeInfos = new Dictionary<string, WebEdgeInfo>();
            _ = core.ExecuteScriptAsync("renderGraph({\"nodes\":[],\"edges\":[]}, null, true);");
            return;
        }

        // Incremental rendering preserves surviving nodes and their selection in JS; clear
        // immediately when the graph became empty or a full reset was requested.
        if (data.NodeCount == 0 || resetLayout)
        {
            _state.SetSelection([]);
        }

        _edgeInfos = data.Edges;
        _ = core.ExecuteScriptAsync($"renderGraph({data.Json}, {focusJson}, {(resetLayout ? "true" : "false")});");
    }

    /// <summary>
    ///     Asks the user whether to render a graph that exceeds the warning limit.
    ///     Returns true to proceed, false to skip drawing.
    /// </summary>
    private static bool ConfirmLargeGraph(int nodeCount)
    {
        var msg = string.Format(Strings.TooMuchElementsMessage, nodeCount);
        var result = MessageBox.Show(msg, Strings.TooMuchElementsTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        return result == MessageBoxResult.Yes;
    }

    private sealed class HostMessage
    {
        public string? Type { get; set; }
        public string? Kind { get; set; }

        // Node id, or — for edge messages — the edge id (source|target or source|type|target).
        public string? Id { get; set; }
        public List<string>? Ids { get; set; }

        // For "exploreSelected": which exploration the keyboard shortcut requested.
        public string? Action { get; set; }

        // For "externalDrop": the text/plain payload from the OLE drop, matched against the host drag session.
        public string? Text { get; set; }
    }
}