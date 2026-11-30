using System.IO;
using System.Windows;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.Importers.Resources;
using Microsoft.Win32;

namespace CSharpCodeAnalyst.Importers.Clangd;

public partial class ClangdImportDialog : Window
{
    private readonly IUserNotification _ui;

    public ClangdImportDialog(ClangdImportDialogViewModel viewModel, IUserNotification ui)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewModel = viewModel;
        _ui = ui;
    }

    public ClangdImportDialogViewModel ViewModel { get; }

    private void BrowseYamlFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = Strings.ImportClangd_FileFilter,
            Title = Strings.ImportClangd_SelectYamlFileTitle,
            Multiselect = true
        };

        var existingFiles = ViewModel.GetYamlFiles();
        if (existingFiles.Count > 0)
        {
            var directory = Path.GetDirectoryName(existingFiles[0]);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                dialog.InitialDirectory = directory;
            }
        }

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            ViewModel.YamlFilesText = string.Join("; ", dialog.FileNames);
        }
    }

    private void BrowseSourceRoot_Click(object sender, RoutedEventArgs e)
    {
        var initialDirectory = Directory.Exists(ViewModel.SourceRoot) ? ViewModel.SourceRoot : null;

        var path = _ui.ShowFolderBrowserDialog(Strings.ImportClangd_SelectSourceRootTitle, initialDirectory, this);
        if (path is not null)
        {
            ViewModel.SourceRoot = path;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
