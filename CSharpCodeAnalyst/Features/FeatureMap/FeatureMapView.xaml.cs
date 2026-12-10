using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.Help;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.Tabs;
using Microsoft.Web.WebView2.Core;

namespace CSharpCodeAnalyst.Features.FeatureMap;

/// <summary>
///     Hosts a WebView2 rendering the interactive Feature Map (Macro-Map with Hop-Wave Spotlight,
///     2D Swimlane Subway Map, and Expanding Trace Columns). Assets are served strictly offline
///     from <c>Features/FeatureMap/Web</c> via a virtual host.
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

        var payload = new
        {
            model = _viewModel.Model,
            startTypeId = _viewModel.RequestedStartTypeId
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

            case "selectElement":
                PublishQuickInfo(message.Id);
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

    private void PublishQuickInfo(string? elementId)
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

        _viewModel.Publisher.Publish(new AddNodeToGraphRequest(elements, addCollapsed: true));
        _viewModel.ActivateCodeExplorerTab();
    }

    private sealed class HostMessage
    {
        public string? Type { get; set; }
        public string? Id { get; set; }
        public List<string>? Ids { get; set; }
    }
}
