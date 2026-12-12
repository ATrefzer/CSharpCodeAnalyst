using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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
using CSharpCodeAnalyst.Shared.UI;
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

    /// <summary>Resource keys with this prefix are the page's UI texts; the page sees them without it.</summary>
    private const string WebStringPrefix = "FeatureMapWeb_";

    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly JsonSerializerOptions MessageJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Lazy<IReadOnlyDictionary<string, string>> IconDataUris = new(LoadIconDataUris);
    private static readonly Lazy<Dictionary<string, string>> UiStrings = new(LoadUiStrings);

    private FeatureMapTabViewModel? _viewModel;
    private bool _initialized;
    private bool _isWebReady;
    private bool _isDisposed;

    public FeatureMapView(FeatureMapTabViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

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
        var core = await WebView2Setup.InitializeAsync(
            WebView, VirtualHost, Path.Combine("Features", "FeatureMap", "Web"));
        if (core is null || _isDisposed)
        {
            return;
        }

        core.WebMessageReceived += OnWebMessageReceived;

        // Prevent Ctrl+wheel / Ctrl++ from zooming the entire HTML UI chrome out of proportion.
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;

        WebView.Source = new Uri($"https://{VirtualHost}/index.html");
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

    /// <summary>
    ///     Sends the model, icons and UI texts. No spotlight is computed here: the page owns the
    ///     exploration state (direction, hops, ...) and asks for the spotlight itself, so the defaults
    ///     live in exactly one place.
    /// </summary>
    private void PushModelToWeb()
    {
        if (!_isWebReady || WebView.CoreWebView2 is null || _viewModel is null || _isDisposed)
        {
            return;
        }

        var model = _viewModel.Engine.Model;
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
            strings = UiStrings.Value,
            startTypeId = _viewModel.StartTypeId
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
                PublishEdgeQuickInfo(message.Edges, message.ShowFlow);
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

        var muted = dto.MutedIds is { Count: > 0 }
            ? dto.MutedIds.ToHashSet(StringComparer.Ordinal)
            : null;

        return new FeatureMapQuery(
            StartTypeId: dto.StartTypeId,
            Direction: dto.Direction,
            MaxHops: Math.Clamp(dto.MaxHops, 1, 20),
            UnlimitedHops: dto.UnlimitedHops,
            ShowFlow: dto.ShowFlow,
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

    /// <summary>
    ///     Shows the relationships bundled in one or more type-level edges (several when a trace row is
    ///     reached from more than one selected type).
    /// </summary>
    private void PublishEdgeQuickInfo(List<EdgeDto>? edges, bool showFlow)
    {
        if (edges is null || edges.Count == 0 || _viewModel is null)
        {
            return;
        }

        var relationships = edges
            .Where(e => !string.IsNullOrEmpty(e.SourceId) && !string.IsNullOrEmpty(e.TargetId))
            .SelectMany(e => _viewModel.Engine.GetEdgeRelationships(e.SourceId!, e.TargetId!, e.IsInvertedFlow, showFlow))
            .ToList();
        if (relationships.Count == 0)
        {
            return;
        }

        var factory = new QuickInfoFactory(_viewModel.CodeGraph);
        _viewModel.Publisher.Publish(new QuickInfoUpdateRequest(factory.CreateForRelationships(relationships)));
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

    /// <summary>
    ///     Collects every <c>FeatureMapWeb_*</c> resource as one dictionary for the page, keyed by the
    ///     name without the prefix. A new UI text therefore only needs a resource entry, no code here.
    ///     Each value is resolved through the ResourceManager, so a future satellite assembly falls back
    ///     to the neutral text per key.
    /// </summary>
    private static Dictionary<string, string> LoadUiStrings()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var neutral = Strings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
        if (neutral is null)
        {
            return result;
        }

        foreach (DictionaryEntry entry in neutral)
        {
            if (entry.Key is string key && key.StartsWith(WebStringPrefix, StringComparison.Ordinal))
            {
                result[key[WebStringPrefix.Length..]] = Strings.ResourceManager.GetString(key, Strings.Culture) ?? string.Empty;
            }
        }

        return result;
    }

    private sealed class HostMessage
    {
        public string? Type { get; set; }
        public string? Id { get; set; }
        public List<string>? Ids { get; set; }
        public List<EdgeDto>? Edges { get; set; }
        public bool ShowFlow { get; set; }
        public QueryDto? Query { get; set; }
        public int RequestId { get; set; }
        public int ColIndex { get; set; }
        public List<string>? SourceIds { get; set; }
        public List<string>? SeenEarlierIds { get; set; }
    }

    private sealed class QueryDto
    {
        public string? StartTypeId { get; set; }
        public FeatureMapDirection Direction { get; set; }
        public int MaxHops { get; set; } = 3;
        public bool UnlimitedHops { get; set; }
        public bool ShowFlow { get; set; } = true;
        public bool FoldUtilities { get; set; } = true;
        public List<string>? MutedIds { get; set; }
    }

    private sealed class EdgeDto
    {
        public string? SourceId { get; set; }
        public string? TargetId { get; set; }
        public bool IsInvertedFlow { get; set; }
    }
}
