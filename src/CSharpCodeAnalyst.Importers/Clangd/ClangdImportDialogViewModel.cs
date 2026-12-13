using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using CSharpCodeAnalyst.Importers.Resources;

namespace CSharpCodeAnalyst.Importers.Clangd;

public sealed record ClangdHierarchyOption(ClangdHierarchyMode Value, string Label);

public class ClangdImportDialogViewModel : INotifyPropertyChanged
{
    private string _projectName = string.Empty;
    private bool _projectNameEditedByUser;
    private ClangdHierarchyOption _selectedHierarchyMode;
    private string _sourceRoot = string.Empty;
    private string _yamlFilesText = string.Empty;

    public ClangdImportDialogViewModel()
    {
        _selectedHierarchyMode = HierarchyModes[0];
    }

    public IReadOnlyList<ClangdHierarchyOption> HierarchyModes { get; } =
    [
        new ClangdHierarchyOption(ClangdHierarchyMode.Declared, Strings.ImportClangd_Hierarchy_Declared),
        new ClangdHierarchyOption(ClangdHierarchyMode.Directories, Strings.ImportClangd_Hierarchy_Directories)
    ];

    public ClangdHierarchyOption SelectedHierarchyMode
    {
        get => _selectedHierarchyMode;
        set
        {
            if (_selectedHierarchyMode == value)
            {
                return;
            }

            _selectedHierarchyMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SourceRootError));
            OnPropertyChanged(nameof(CanAccept));
        }
    }

    public string Description
    {
        get => Strings.ImportClangd_Description;
    }

    /// <summary>
    ///     One or more YAML file paths separated by semicolons.
    /// </summary>
    public string YamlFilesText
    {
        get => _yamlFilesText;
        set
        {
            if (_yamlFilesText == value)
            {
                return;
            }

            _yamlFilesText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(YamlFilesError));
            OnPropertyChanged(nameof(CanAccept));

            if (!_projectNameEditedByUser)
            {
                SuggestProjectNameFromFiles();
            }
        }
    }

    /// <summary>
    ///     Optional path prefix (Windows or Linux, or <c>file://</c> URI) used to exclude system and
    ///     third-party headers. Not checked with <see cref="Directory.Exists" /> because a YAML file
    ///     generated on Linux carries POSIX paths that do not exist locally on Windows.
    /// </summary>
    public string SourceRoot
    {
        get => _sourceRoot;
        set
        {
            if (_sourceRoot == value)
            {
                return;
            }

            _sourceRoot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SourceRootError));
            OnPropertyChanged(nameof(CanAccept));

            if (!_projectNameEditedByUser)
            {
                var suggestion = DeriveNameFromRoot(value);
                if (!string.IsNullOrEmpty(suggestion))
                {
                    _projectName = suggestion;
                    OnPropertyChanged(nameof(ProjectName));
                    OnPropertyChanged(nameof(CanAccept));
                }
            }
        }
    }

    public string ProjectName
    {
        get => _projectName;
        set
        {
            if (_projectName == value)
            {
                return;
            }

            _projectName = value;
            _projectNameEditedByUser = value.Length > 0;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAccept));
        }
    }

    public string YamlFilesError
    {
        get
        {
            var files = GetYamlFiles();
            if (_yamlFilesText.Length == 0 || files.Count == 0)
            {
                return string.Empty;
            }

            var missing = files.FirstOrDefault(f => !File.Exists(f));
            return missing is not null
                ? string.Format(Strings.ImportClangd_FileDoesNotExist, missing)
                : string.Empty;
        }
    }

    public string SourceRootError
    {
        get => _selectedHierarchyMode.Value == ClangdHierarchyMode.Directories && string.IsNullOrWhiteSpace(_sourceRoot)
            ? Strings.ImportClangd_SourceRootRequiredForDirectories
            : string.Empty;
    }

    public bool CanAccept
    {
        get
        {
            var files = GetYamlFiles();
            if (files.Count == 0 || files.Any(f => !File.Exists(f)))
            {
                return false;
            }

            if (_selectedHierarchyMode.Value == ClangdHierarchyMode.Directories && string.IsNullOrWhiteSpace(_sourceRoot))
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(_projectName);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<string> GetYamlFiles()
    {
        return _yamlFilesText
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void SuggestProjectNameFromFiles()
    {
        var files = GetYamlFiles();
        if (files.Count == 0)
        {
            return;
        }

        var suggestion = Path.GetFileNameWithoutExtension(files[0]);
        if (!string.IsNullOrEmpty(suggestion))
        {
            _projectName = suggestion;
            OnPropertyChanged(nameof(ProjectName));
            OnPropertyChanged(nameof(CanAccept));
        }
    }

    private static string DeriveNameFromRoot(string root)
    {
        var normalized = ClangdYamlConverter.NormalizeRootPrefix(root);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        var lastSlash = normalized.LastIndexOf('/');
        return lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
