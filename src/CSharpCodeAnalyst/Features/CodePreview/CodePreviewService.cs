using System.Windows;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared;
using CSharpCodeAnalyst.Shared.Messages;

namespace CSharpCodeAnalyst.Features.CodePreview;

/// <summary>
///     Coordinates the floating, pinnable <see cref="CodePreviewWindow" />.
///     Explicit <see cref="PreviewCodeRequest" /> messages open and focus the window; when pinned and
///     visible, incoming <see cref="QuickInfoUpdateRequest" /> messages update the preview live as the
///     user clicks through nodes and edges on the canvas.
/// </summary>
internal sealed class CodePreviewService
{
    private readonly Window _owner;
    private readonly CodePreviewViewModel _viewModel;
    private CodePreviewWindow? _window;

    public CodePreviewService(Window owner)
    {
        _owner = owner;
        _viewModel = new CodePreviewViewModel();
        _owner.Closed += (_, _) =>
        {
            if (_window != null)
            {
                _window.AllowClose = true;
                _window.Close();
                _window = null;
            }
        };
    }

    public void HandlePreviewCodeRequest(PreviewCodeRequest request)
    {
        EnsureWindow();
        _viewModel.ShowLocations(request.Title, request.Locations, request.InitialIndex);
        _window!.ShowAndFocus();
    }

    public void HandleQuickInfoUpdate(QuickInfoUpdateRequest request)
    {
        if (_window is not { IsVisible: true } || !_viewModel.IsPinned)
        {
            return;
        }

        var (title, locations) = ExtractFromQuickInfo(request.QuickInfo);
        if (locations.Count > 0)
        {
            _viewModel.ShowLocations(title, locations);
        }
        else if (!string.IsNullOrEmpty(title))
        {
            _viewModel.ShowNoLocation(title);
        }
    }

    private void EnsureWindow()
    {
        if (_window != null)
        {
            return;
        }

        _window = new CodePreviewWindow(_viewModel)
        {
            Owner = _owner
        };
    }

    internal static (string Title, List<SourceLocation> Locations) ExtractFromQuickInfo(IReadOnlyList<QuickInfo> quickInfos)
    {
        if (quickInfos.Count == 0)
        {
            return (string.Empty, []);
        }

        var locations = new List<SourceLocation>();
        for (var i = 0; i < quickInfos.Count; i++)
        {
            locations.AddRange(quickInfos[i].SourceLocations);
        }

        string title;
        if (quickInfos.Count == 1)
        {
            var info = quickInfos[0];
            var nameLine = info.Lines.FirstOrDefault(l => l.Label.StartsWith("Name", StringComparison.OrdinalIgnoreCase));
            title = !string.IsNullOrWhiteSpace(nameLine?.Value)
                ? $"{info.Title}: {nameLine.Value}"
                : info.Title;
        }
        else
        {
            title = $"{Strings.CodePreview_Title} ({quickInfos.Count})";
        }

        return (title, locations);
    }
}
