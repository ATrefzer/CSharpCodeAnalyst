using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.CodePreview;
using CSharpCodeAnalyst.Features.Help;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.Wpf;

namespace CSharpCodeAnalyst.Features.Info;

internal sealed class InfoPanelViewModel : INotifyPropertyChanged
{
    private readonly IPublisher? _publisher;
    private bool _hide;
    private List<QuickInfo>? _pendingQuickInfo;

    public InfoPanelViewModel(IPublisher? publisher = null)
    {
        _publisher = publisher;
        OpenSourceLocationCommand = new WpfCommand<SourceLocation>(OpenSourceLocation);
        PreviewSourceLocationCommand = new WpfCommand<SourceLocation>(PreviewSourceLocation);
    }

    public ICommand OpenSourceLocationCommand { get; }
    public ICommand PreviewSourceLocationCommand { get; }


    public List<QuickInfo> QuickInfo
    {
        get;
        private set
        {
            if (Equals(value, field))
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    } = QuickInfoFactory.NoInfoProviderRegistered;


    public event PropertyChangedEventHandler? PropertyChanged;

    private static void OpenSourceLocation(SourceLocation? location)
    {
        if (location is not null)
        {
            SourceLocationNavigator.Open(location);
        }
    }

    private void PreviewSourceLocation(SourceLocation? location)
    {
        if (location is null || _publisher is null)
        {
            return;
        }

        // Collect all locations of the owning QuickInfo entry so the preview window lets the user
        // step through sibling locations, starting at the exact location clicked.
        var owner = QuickInfo.FirstOrDefault(q => q.SourceLocations.Contains(location));
        if (owner != null)
        {
            var (title, locations) = CodePreviewService.ExtractFromQuickInfo([owner]);
            var initialIndex = locations.IndexOf(location);
            _publisher.Publish(new PreviewCodeRequest(title, locations, Math.Max(0, initialIndex)));
            return;
        }

        _publisher.Publish(new PreviewCodeRequest(Strings.CodePreview_Title, [location]));
    }

    public void HandleUpdateQuickInfo(QuickInfoUpdateRequest quickInfoUpdateRequest)
    {
        // May come from any view. Defer UI updates while collapsed, but keep the latest
        // payload so expanding the inspector immediately reflects the current selection.
        if (_hide)
        {
            _pendingQuickInfo = quickInfoUpdateRequest.QuickInfo;
            return;
        }

        _pendingQuickInfo = null;
        QuickInfo = quickInfoUpdateRequest.QuickInfo;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void ClearQuickInfo()
    {
        _pendingQuickInfo = null;
        QuickInfo = QuickInfoFactory.DefaultInfo;
        OnPropertyChanged(nameof(QuickInfo));
    }

    /// <summary>
    ///     Hide the info panel temporarily when not visible.
    ///     This does not waste computation if the info panel is hidden.
    /// </summary>
    public void Hide(bool hide)
    {
        _hide = hide;
        if (!hide && _pendingQuickInfo is not null)
        {
            QuickInfo = _pendingQuickInfo;
            _pendingQuickInfo = null;
        }
    }
}