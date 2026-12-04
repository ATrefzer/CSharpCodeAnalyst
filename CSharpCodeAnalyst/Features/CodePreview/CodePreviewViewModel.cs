using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Services;

namespace CSharpCodeAnalyst.Features.CodePreview;

public sealed class CodePreviewViewModel : INotifyPropertyChanged
{
    private readonly Action<SourceLocation> _openLocation;
    private readonly ISourceCodeSnippetReader _snippetReader;

    private int _currentIndex;
    private string _errorMessage = string.Empty;
    private string _fileHeader = string.Empty;
    private string _fullFilePath = string.Empty;
    private bool _isPinned;
    private IReadOnlyList<SourceCodeLine> _lines = [];
    private List<SourceLocation> _locations = [];
    private string _noticeMessage = string.Empty;
    private int _targetLineIndex = -1;
    private string _title = Strings.CodePreview_Title;

    public CodePreviewViewModel()
        : this(new SourceCodeSnippetReader(), SourceLocationNavigator.Open)
    {
    }

    internal CodePreviewViewModel(ISourceCodeSnippetReader snippetReader, Action<SourceLocation> openLocation)
    {
        _snippetReader = snippetReader;
        _openLocation = openLocation;

        PreviousLocationCommand = new WpfCommand(MovePrevious, () => _currentIndex > 0);
        NextLocationCommand = new WpfCommand(MoveNext, () => _currentIndex >= 0 && _currentIndex < _locations.Count - 1);
        OpenInEditorCommand = new WpfCommand(OpenInEditor, () => CurrentLocation != null);
        CloseCommand = new WpfCommand(() => CloseRequested?.Invoke());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when the preview content changes and the view should scroll to the target line.</summary>
    public event Action<int>? ScrollToLineRequested;

    /// <summary>Raised when the user clicks the close button or presses Escape.</summary>
    public event Action? CloseRequested;

    public string Title
    {
        get => _title;
        private set
        {
            if (_title == value)
            {
                return;
            }

            _title = value;
            OnPropertyChanged(nameof(Title));
        }
    }

    public string FileHeader
    {
        get => _fileHeader;
        private set
        {
            if (_fileHeader == value)
            {
                return;
            }

            _fileHeader = value;
            OnPropertyChanged(nameof(FileHeader));
        }
    }

    public string FullFilePath
    {
        get => _fullFilePath;
        private set
        {
            if (_fullFilePath == value)
            {
                return;
            }

            _fullFilePath = value;
            OnPropertyChanged(nameof(FullFilePath));
        }
    }

    public IReadOnlyList<SourceCodeLine> Lines
    {
        get => _lines;
        private set
        {
            _lines = value;
            OnPropertyChanged(nameof(Lines));
            OnPropertyChanged(nameof(HasCode));
        }
    }

    public int TargetLineIndex => _targetLineIndex;

    public bool HasCode => _lines.Count > 0;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (_errorMessage == value)
            {
                return;
            }

            _errorMessage = value;
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    public string NoticeMessage
    {
        get => _noticeMessage;
        private set
        {
            if (_noticeMessage == value)
            {
                return;
            }

            _noticeMessage = value;
            OnPropertyChanged(nameof(NoticeMessage));
            OnPropertyChanged(nameof(HasNotice));
        }
    }

    public bool HasNotice => !string.IsNullOrEmpty(_noticeMessage);

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value)
            {
                return;
            }

            _isPinned = value;
            OnPropertyChanged(nameof(IsPinned));
        }
    }

    public bool HasMultipleLocations => _locations.Count > 1;

    public string LocationCounterText =>
        _locations.Count > 0 ? $"{_currentIndex + 1} / {_locations.Count}" : string.Empty;

    public SourceLocation? CurrentLocation =>
        _currentIndex >= 0 && _currentIndex < _locations.Count ? _locations[_currentIndex] : null;

    public ICommand PreviousLocationCommand { get; }
    public ICommand NextLocationCommand { get; }
    public ICommand OpenInEditorCommand { get; }
    public ICommand CloseCommand { get; }

    public void ShowLocations(string title, IReadOnlyList<SourceLocation> locations, int initialIndex = 0)
    {
        Title = string.IsNullOrWhiteSpace(title) ? Strings.CodePreview_Title : title;

        var deduplicated = new List<SourceLocation>(locations.Count);
        var seen = new HashSet<SourceLocation>();
        var mappedInitialIndex = 0;

        for (var i = 0; i < locations.Count; i++)
        {
            var loc = locations[i];
            if (seen.Add(loc))
            {
                if (i == initialIndex)
                {
                    mappedInitialIndex = deduplicated.Count;
                }

                deduplicated.Add(loc);
            }
            else if (i == initialIndex)
            {
                mappedInitialIndex = deduplicated.IndexOf(loc);
            }
        }

        _locations = deduplicated;
        if (_locations.Count == 0)
        {
            ShowNoLocationState();
            return;
        }

        _currentIndex = Math.Clamp(mappedInitialIndex, 0, _locations.Count - 1);
        LoadCurrentLocation();
    }

    public void ShowNoLocation(string title)
    {
        Title = string.IsNullOrWhiteSpace(title) ? Strings.CodePreview_Title : title;
        _locations = [];
        ShowNoLocationState();
    }

    private void ShowNoLocationState()
    {
        _currentIndex = -1;
        _targetLineIndex = -1;
        FileHeader = string.Empty;
        FullFilePath = string.Empty;
        Lines = [];
        NoticeMessage = string.Empty;
        ErrorMessage = Strings.CodePreview_NoLocations;
        NotifyLocationNavigationChanged();
    }

    private void MovePrevious()
    {
        if (_currentIndex <= 0)
        {
            return;
        }

        _currentIndex--;
        LoadCurrentLocation();
    }

    private void MoveNext()
    {
        if (_currentIndex < 0 || _currentIndex >= _locations.Count - 1)
        {
            return;
        }

        _currentIndex++;
        LoadCurrentLocation();
    }

    private void OpenInEditor()
    {
        if (CurrentLocation is { } location)
        {
            _openLocation(location);
        }
    }

    private void LoadCurrentLocation()
    {
        var location = CurrentLocation;
        if (location == null)
        {
            ShowNoLocationState();
            return;
        }

        FullFilePath = location.File ?? string.Empty;
        var fileName = string.IsNullOrWhiteSpace(location.File) ? string.Empty : Path.GetFileName(location.File);
        FileHeader = string.IsNullOrEmpty(fileName) ? string.Empty : $"{fileName}:{location.Line}";

        var result = _snippetReader.Read(location);
        _targetLineIndex = result.TargetLineIndex;
        ErrorMessage = result.ErrorMessage ?? string.Empty;
        NoticeMessage = result.NoticeMessage ?? string.Empty;
        Lines = result.Lines;

        NotifyLocationNavigationChanged();

        if (_targetLineIndex >= 0)
        {
            ScrollToLineRequested?.Invoke(_targetLineIndex);
        }
    }

    private void NotifyLocationNavigationChanged()
    {
        OnPropertyChanged(nameof(HasMultipleLocations));
        OnPropertyChanged(nameof(LocationCounterText));
        OnPropertyChanged(nameof(CurrentLocation));
        WpfCommand.RaiseCanExecuteChanged();
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
