using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.Help;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.Tabs;
using Microsoft.Web.WebView2.Core;

namespace CSharpCodeAnalyst.Features.FeatureMap;

/// <summary>
///     Hosts a WebView2 rendering the interactive Feature Map (Treemap Spotlight, 2D Subway
///     Swimlanes, and Expanding Trace Columns). All graph traversal runs in C# via
///     <see cref="FeatureMapEngine" />; the web layer is a thin modular SVG/HTML renderer served
///     strictly offline from <c>Features/FeatureMap/Web</c>.
/// </summary>
public partial class FeatureMapView : UserControl
{
    private const string VirtualHost = "feature-map.csharp-code-analyst.local";

    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions MessageJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<IReadOnlyDictionary<string, string>> IconDataUris = new(LoadIconDataUris);

    private FeatureMapTabViewModel? _viewModel;
    private bool _initialized;
    private bool _isWebReady;
    private bool _isDisposed;

    public FeatureMapView(FeatureMapTabViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        viewModel.ModelUpdated += OnModelUpdated;
        viewModel.StartTypeRequested += OnStartTypeRequested;

        Loaded += OnLoaded;
    }

    public void DisposeWebView()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isWebReady = false;

        if (_viewModel is not null)
        {
            _viewModel.ModelUpdated -= OnModelUpdated;
            _viewModel.StartTypeRequested -= OnStartTypeRequested;
            _viewModel = null;
        }

        if (WebView.CoreWebView2 is not null)
        {
            WebView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
        }

        WebView.Dispose();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DesignerProperties.GetIsInDesignMode(this) || _initialized || _isDisposed)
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
            Debug.WriteLine($"[FeatureMap] WebView2 init failed: {ex}");
            MessageBox.Show($"WebView2 initialization failed:\n{ex.Message}", "Feature Map",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CSharpCodeAnalyst", "WebView2");
        Directory.CreateDirectory(userDataFolder);

        WebView.DefaultBackgroundColor = Color.Transparent;

        var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await WebView.EnsureCoreWebView2Async(environment);

        var core = WebView.CoreWebView2;
        if (core is null || _isDisposed)
        {
            return;
        }

        await core.CallDevToolsProtocolMethodAsync(
            "Network.setCacheDisabled", "{\"cacheDisabled\":true}");

        var webRoot = Path.Combine(AppContext.BaseDirectory, "Features", "FeatureMap", "Web");
        core.SetVirtualHostNameToFolderMapping(
            VirtualHost, webRoot, CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnWebMessageReceived;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = true;

        // Prevent Ctrl+wheel / Ctrl++ from zooming the entire HTML UI chrome out of proportion.
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;

        WebView.Source = new Uri($"https://{VirtualHost}/index.html");
    }

    private void OnModelUpdated()
    {
        Dispatcher.Invoke(PushModelToWeb);
    }

    private void OnStartTypeRequested(string typeId)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_isWebReady || WebView.CoreWebView2 is null || _isDisposed)
            {
                return;
            }

            var jsonId = JsonSerializer.Serialize(typeId);
            _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.featureMapApi?.setStartType({jsonId});");
        });
    }

    private void PushModelToWeb()
    {
        if (!_isWebReady || WebView.CoreWebView2 is null || _viewModel is null || _isDisposed)
        {
            return;
        }

        var model = _viewModel.Engine.Model;
        var initialQuery = _viewModel.CurrentQuery;
        var spotlight = _viewModel.Engine.ComputeSpotlight(initialQuery);

        var payload = new
        {
            model = new
            {
                types = model.Types,
                defaultUtilityFanInThreshold = model.DefaultUtilityFanInThreshold,
                utilityCount = model.UtilityCount,
                hasLocMetrics = model.HasLocMetrics
            },
            icons = IconDataUris.Value,
            strings = BuildUiStrings(),
            startTypeId = initialQuery.StartTypeId,
            spotlight
        };

        var json = JsonSerializer.Serialize(payload, SerializeOptions);
        _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.featureMapApi?.loadData({json});");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_viewModel is null || _isDisposed)
        {
            return;
        }

        HostMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<HostMessage>(e.WebMessageAsJson, MessageJsonOptions);
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[FeatureMap] could not parse message: {ex.Message}");
            return;
        }

        if (message is null)
        {
            return;
        }

        switch (message.Type)
        {
            case "ready":
                _isWebReady = true;
                LoadingOverlay.Visibility = Visibility.Collapsed;
                PushModelToWeb();
                break;

            case "querySpotlight":
                HandleQuerySpotlight(message.Query);
                break;

            case "requestTraceNeighbors":
                HandleTraceNeighbors(message);
                break;

            case "selectElement":
                PublishElementQuickInfo(message.Id);
                break;

            case "selectEdge":
                PublishEdgeQuickInfo(message.SourceId, message.TargetId, message.IsBridge);
                break;

            case "locateInTree":
                if (!string.IsNullOrEmpty(message.Id))
                {
                    _viewModel.Publisher.Publish(new LocateInTreeRequest(message.Id));
                }

                break;

            case "previewCode":
                PreviewCode(message.Id);
                break;

            case "jumpToCode":
                JumpToCode(message.Id);
                break;

            case "sendToExplorer":
                SendToExplorer(message.Ids);
                break;
        }
    }

    private void HandleQuerySpotlight(QueryDto? dto)
    {
        if (_viewModel is null || WebView.CoreWebView2 is null || _isDisposed)
        {
            return;
        }

        var query = ToFeatureMapQuery(dto);
        _viewModel.UpdateQuery(query);
        var spotlight = _viewModel.Engine.ComputeSpotlight(query);
        var json = JsonSerializer.Serialize(spotlight, SerializeOptions);
        _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.featureMapApi?.applySpotlight({json});");
    }

    private void HandleTraceNeighbors(HostMessage message)
    {
        if (_viewModel is null || WebView.CoreWebView2 is null || _isDisposed)
        {
            return;
        }

        var query = ToFeatureMapQuery(message.Query);
        var sourceIds = message.SourceIds ?? [];
        var seenEarlier = message.SeenEarlierIds is { Count: > 0 }
            ? message.SeenEarlierIds.ToHashSet(StringComparer.Ordinal)
            : null;

        var neighbors = _viewModel.Engine.GetTraceNeighbors(sourceIds, query, seenEarlier);
        var payload = new
        {
            requestId = message.RequestId,
            colIndex = message.ColIndex,
            neighbors
        };

        var json = JsonSerializer.Serialize(payload, SerializeOptions);
        _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.featureMapApi?.applyTraceNeighbors({json});");
    }

    private static FeatureMapQuery ToFeatureMapQuery(QueryDto? dto)
    {
        if (dto is null)
        {
            return new FeatureMapQuery(null);
        }

        var dir = dto.Direction?.ToLowerInvariant() switch
        {
            "incoming" => FeatureMapDirection.Incoming,
            "both" => FeatureMapDirection.Both,
            _ => FeatureMapDirection.Outgoing
        };

        var muted = dto.MutedIds is { Count: > 0 }
            ? dto.MutedIds.ToHashSet(StringComparer.Ordinal)
            : null;

        return new FeatureMapQuery(
            StartTypeId: dto.StartTypeId,
            Direction: dir,
            MaxHops: Math.Clamp(dto.MaxHops, 1, 20),
            UnlimitedHops: dto.UnlimitedHops,
            UseInterfaceBridge: dto.UseInterfaceBridge,
            FoldUtilities: dto.FoldUtilities,
            MutedTypeIds: muted);
    }

    private void PublishElementQuickInfo(string? elementId)
    {
        if (string.IsNullOrEmpty(elementId) || _viewModel is null)
        {
            return;
        }

        var element = _viewModel.CodeGraph.TryGetCodeElement(elementId);
        if (element is null)
        {
            return;
        }

        var factory = new QuickInfoFactory(_viewModel.CodeGraph);
        _viewModel.Publisher.Publish(new QuickInfoUpdateRequest([factory.CreateForCodeElement(element)]));
    }

    private void PublishEdgeQuickInfo(string? sourceId, string? targetId, bool isBridge)
    {
        if (string.IsNullOrEmpty(sourceId) || string.IsNullOrEmpty(targetId) || _viewModel is null)
        {
            return;
        }

        var relationships = _viewModel.Engine.GetEdgeRelationships(sourceId, targetId, isBridge);
        if (relationships.Count == 0)
        {
            return;
        }

        var factory = new QuickInfoFactory(_viewModel.CodeGraph);
        _viewModel.Publisher.Publish(new QuickInfoUpdateRequest(factory.CreateForRelationships(relationships.ToList())));
    }

    private void PreviewCode(string? elementId)
    {
        if (string.IsNullOrEmpty(elementId) || _viewModel is null)
        {
            return;
        }

        var element = _viewModel.CodeGraph.TryGetCodeElement(elementId);
        if (element is not null && SourceLocationNavigator.CanPreview(element))
        {
            _viewModel.Publisher.Publish(new PreviewCodeRequest($"{element.ElementType}: {element.Name}", element.SourceLocations));
        }
    }

    private void JumpToCode(string? elementId)
    {
        if (string.IsNullOrEmpty(elementId) || _viewModel is null)
        {
            return;
        }

        var element = _viewModel.CodeGraph.TryGetCodeElement(elementId);
        if (element is not null && SourceLocationNavigator.CanJump(element))
        {
            SourceLocationNavigator.JumpTo(element);
        }
    }

    private void SendToExplorer(List<string>? ids)
    {
        if (ids is null || ids.Count == 0 || _viewModel is null)
        {
            return;
        }

        var elements = new List<CodeElement>(ids.Count);
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            var element = _viewModel.CodeGraph.TryGetCodeElement(id);
            if (element is not null)
            {
                elements.Add(element);
            }
        }

        if (elements.Count == 0)
        {
            return;
        }

        // Send types together with their deep connecting relationships so rolled-up path edges
        // appear immediately in Code Explorer.
        _viewModel.Publisher.Publish(new AddSubgraphToGraphRequest(elements, addCollapsed: true));
        _viewModel.ActivateCodeExplorerTab();
    }

    private static IReadOnlyDictionary<string, string> LoadIconDataUris()
    {
        var names = new[]
        {
            "Assembly", "Namespace", "Class", "Interface", "Struct",
            "Record", "Enum", "Delegate", "Other"
        };

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            try
            {
                var uri = new Uri($"pack://application:,,,/Resources/{name}_16.png", UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info?.Stream is null)
                {
                    continue;
                }

                using var ms = new MemoryStream();
                info.Stream.CopyTo(ms);
                result[name] = $"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FeatureMap] could not load icon {name}: {ex.Message}");
            }
        }

        return result;
    }

    private static Dictionary<string, string> BuildUiStrings()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["searchPlaceholder"] = Strings.FeatureMap_SearchPlaceholder,
            ["backTooltip"] = Strings.FeatureMap_BackTooltip,
            ["forwardTooltip"] = Strings.FeatureMap_ForwardTooltip,
            ["clearStartTooltip"] = Strings.FeatureMap_ClearStartTooltip,
            ["dirOutgoing"] = Strings.FeatureMap_DirectionOutgoing,
            ["dirOutgoingTooltip"] = Strings.FeatureMap_DirectionOutgoingTooltip,
            ["dirIncoming"] = Strings.FeatureMap_DirectionIncoming,
            ["dirIncomingTooltip"] = Strings.FeatureMap_DirectionIncomingTooltip,
            ["dirBoth"] = Strings.FeatureMap_DirectionBoth,
            ["dirBothTooltip"] = Strings.FeatureMap_DirectionBothTooltip,
            ["hopsLabel"] = Strings.FeatureMap_HopsLabel,
            ["hopsUnlimitedTooltip"] = Strings.FeatureMap_HopsUnlimitedTooltip,
            ["interfaceBridgeLabel"] = Strings.FeatureMap_InterfaceBridgeLabel,
            ["interfaceBridgeTooltip"] = Strings.FeatureMap_InterfaceBridgeTooltip,
            ["foldUtilitiesLabel"] = Strings.FeatureMap_FoldUtilitiesLabel,
            ["foldUtilitiesTooltip"] = Strings.FeatureMap_FoldUtilitiesTooltip,
            ["foldUtilitiesNoneTooltip"] = Strings.FeatureMap_FoldUtilitiesNoneTooltip,
            ["layoutSplit"] = Strings.FeatureMap_LayoutSplit,
            ["layoutMap"] = Strings.FeatureMap_LayoutMap,
            ["layoutFlow"] = Strings.FeatureMap_LayoutFlow,
            ["hiddenLabel"] = Strings.FeatureMap_HiddenLabel,
            ["showAllButton"] = Strings.FeatureMap_ShowAllButton,
            ["mapTitle"] = Strings.FeatureMap_MapTitle,
            ["solutionRoot"] = Strings.FeatureMap_SolutionRoot,
            ["weightLoc"] = Strings.FeatureMap_WeightLoc,
            ["weightMembers"] = Strings.FeatureMap_WeightMembers,
            ["weightEqual"] = Strings.FeatureMap_WeightEqual,
            ["flowSubway"] = Strings.FeatureMap_FlowSubway,
            ["flowTrace"] = Strings.FeatureMap_FlowTrace,
            ["laneAssemblies"] = Strings.FeatureMap_LaneAssemblies,
            ["laneNamespaces"] = Strings.FeatureMap_LaneNamespaces,
            ["sameHopEdges"] = Strings.FeatureMap_SameHopEdges,
            ["sameHopEdgesTooltip"] = Strings.FeatureMap_SameHopEdgesTooltip,
            ["backEdges"] = Strings.FeatureMap_BackEdges,
            ["backEdgesTooltip"] = Strings.FeatureMap_BackEdgesTooltip,
            ["focusPath"] = Strings.FeatureMap_FocusPath,
            ["focusPathTooltip"] = Strings.FeatureMap_FocusPathTooltip,
            ["resetTrace"] = Strings.FeatureMap_ResetTrace,
            ["sendToExplorer"] = Strings.FeatureMap_SendToExplorer,
            ["noInternalTypes"] = Strings.FeatureMap_NoInternalTypes,
            ["selectStartPrompt"] = Strings.FeatureMap_SelectStartPrompt,
            ["footerIdleHint"] = Strings.FeatureMap_FooterIdleHint,
            ["legendStart"] = Strings.FeatureMap_LegendStart,
            ["legendUnreached"] = Strings.FeatureMap_LegendUnreached,
            ["legendUtility"] = Strings.FeatureMap_LegendUtility,
            ["legendCycle"] = Strings.FeatureMap_LegendCycle,
            ["legendOutgoing"] = Strings.FeatureMap_LegendOutgoing,
            ["legendIncoming"] = Strings.FeatureMap_LegendIncoming,
            ["ctxSetStart"] = Strings.FeatureMap_CtxSetStart,
            ["ctxSendType"] = Strings.FeatureMap_CtxSendType,
            ["ctxSendPath"] = Strings.FeatureMap_CtxSendPath,
            ["ctxLocateInTree"] = Strings.FeatureMap_CtxLocateInTree,
            ["ctxPreviewCode"] = Strings.FeatureMap_CtxPreviewCode,
            ["ctxOpenInEditor"] = Strings.FeatureMap_CtxOpenInEditor,
            ["ctxHideForExploration"] = Strings.FeatureMap_CtxHideForExploration,
            ["utilitiesTouched"] = Strings.FeatureMap_UtilitiesTouched,
            ["implementationsGroup"] = Strings.FeatureMap_ImplementationsGroup,
            ["sharedUtilitiesToggle"] = Strings.FeatureMap_SharedUtilitiesToggle,
            ["moreTypesInCell"] = Strings.FeatureMap_MoreTypesInCell,
            ["noFurtherNeighbors"] = Strings.FeatureMap_NoFurtherNeighbors,
            ["noMatchingType"] = Strings.FeatureMap_NoMatchingType
        };
    }

    private sealed class HostMessage
    {
        public string? Type { get; set; }
        public string? Id { get; set; }
        public List<string>? Ids { get; set; }
        public string? SourceId { get; set; }
        public string? TargetId { get; set; }
        public bool IsBridge { get; set; }
        public QueryDto? Query { get; set; }
        public int RequestId { get; set; }
        public int ColIndex { get; set; }
        public List<string>? SourceIds { get; set; }
        public List<string>? SeenEarlierIds { get; set; }
    }

    private sealed class QueryDto
    {
        public string? StartTypeId { get; set; }
        public string? Direction { get; set; }
        public int MaxHops { get; set; } = 3;
        public bool UnlimitedHops { get; set; }
        public bool UseInterfaceBridge { get; set; } = true;
        public bool FoldUtilities { get; set; } = true;
        public List<string>? MutedIds { get; set; }
    }
}
