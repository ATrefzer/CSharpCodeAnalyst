using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.Analyzers.Resources;

namespace CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Presentation;

public partial class ArchitecturalRulesDialog : INotifyPropertyChanged
{

    public ArchitecturalRulesDialog()
    {
        InitializeComponent();
        DataContext = this;
    }

    /// <summary>Set by the owner (Analyzer) right after construction.</summary>
    public IUserNotification? UserNotification { get; set; }

    public string RulesText
    {
        get;
        set
        {
            if (field == value) { return; }

            field = value;
            OnPropertyChanged();
        }
    } = string.Empty;

    /// <summary>
    ///     Summary of the last validation, shown inline in the dialog.
    /// </summary>
    public string StatusText
    {
        get;
        set
        {
            if (field == value) { return; }

            field = value;
            OnPropertyChanged();
        }
    } = string.Empty;

    /// <summary>
    ///     Whether the last validation found violations. Controls the Accept-Baseline button.
    /// </summary>
    public bool HasViolations
    {
        get;
        set
        {
            if (field == value) { return; }

            field = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Callback invoked when the Validate button is clicked
    /// </summary>
    public Action<string>? OnValidateRequested { get; set; }

    /// <summary>
    /// Callback invoked when the Accept-Baseline button is clicked
    /// </summary>
    public Action? OnAcceptBaselineRequested { get; set; }

    /// <summary>
    /// Callback invoked when the Remove-Unused-Rules button is clicked
    /// </summary>
    public Action? OnRemoveUnusedRulesRequested { get; set; }

    /// <summary>
    /// Callback invoked when the Generate-Rules button is clicked
    /// </summary>
    public Action? OnGenerateRulesRequested { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string propertyName = "")
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void ValidateButton_Click(object sender, RoutedEventArgs e)
    {
        // Invoke the validation callback without closing the dialog
        OnValidateRequested?.Invoke(RulesText);
    }

    private void AcceptBaselineButton_Click(object sender, RoutedEventArgs e)
    {
        OnAcceptBaselineRequested?.Invoke();
    }

    private void RemoveUnusedRulesButton_Click(object sender, RoutedEventArgs e)
    {
        OnRemoveUnusedRulesRequested?.Invoke();
    }

    private void GenerateRulesButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(RulesText) &&
            MessageBox.Show(this,
                Strings.ArchitecturalRules_GenerateConfirm_Message,
                Strings.ArchitecturalRules_GenerateConfirm_Title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        OnGenerateRulesRequested?.Invoke();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private const string RulesFileFilter = "Text files (*.txt)|*.txt|Rules files (*.rules)|*.rules|All files (*.*)|*.*";

    // Placeholders used in the generated command line when the real path is unknown.
    // The solution path is never known here; the rules path is known once the user saves or loads a file.
    private const string SolutionPathPlaceholder = "<path-to-solution.sln>";
    private const string RulesPathPlaceholder = "<path-to-rules.txt>";

    // Last file the rules were saved to or loaded from - used as the -rules argument of the generated
    // command line. Null until the user saves or loads once.
    private string? _rulesFilePath;

    private void LoadFileButton_Click(object sender, RoutedEventArgs e)
    {
        var path = UserNotification?.ShowOpenFileDialog(RulesFileFilter, Strings.ArchitecturalRules_LoadDialog_Title,
            new FileDialogOptions { Owner = this });
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            RulesText = File.ReadAllText(path);
            _rulesFilePath = path;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, string.Format(Strings.ArchitecturalRules_LoadFileError_Message, ex.Message), Strings.Error_Title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveFileButton_Click(object sender, RoutedEventArgs e)
    {
        var path = UserNotification?.ShowSaveFileDialog(RulesFileFilter, Strings.ArchitecturalRules_SaveDialog_Title,
            new FileDialogOptions { Owner = this });
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            File.WriteAllText(path, RulesText);
            _rulesFilePath = path;
            UserNotification?.ShowSuccess(Strings.ArchitecturalRules_SaveFileSuccess_Message);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, string.Format(Strings.ArchitecturalRules_SaveFileError_Message, ex.Message), Strings.Error_Title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    ///     Builds a ready-to-run validation command line for these rules and puts it on the clipboard.
    ///     The -rules argument points at the file the rules were last saved to / loaded from; if there is
    ///     none yet, a placeholder is inserted. The solution path is always a placeholder - it is not known
    ///     here. See Documentation/command-line-arguments.md.
    /// </summary>
    private void CopyCommandLineButton_Click(object sender, RoutedEventArgs e)
    {
        var rulesArg = string.IsNullOrEmpty(_rulesFilePath) ? RulesPathPlaceholder : _rulesFilePath;

        var commandLine =
            $"CSharpCodeAnalyst.exe -validate -sln:\"{SolutionPathPlaceholder}\" -rules:\"{rulesArg}\" -log-console";

        try
        {
            Clipboard.SetText(commandLine);
            UserNotification?.ShowSuccess(Strings.Rules_CommandLineCopied);
        }
        catch (Exception ex)
        {
            // The clipboard can be locked by another process; surface it rather than failing silently.
            MessageBox.Show(this, ex.Message, Strings.Error_Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(RulesText))
        {
            RulesText = string.Empty;
            return;
        }

        if (MessageBox.Show(this, Strings.ArchitecturalRules_ClearConfirm_Message, Strings.ArchitecturalRules_ClearConfirm_Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            RulesText = string.Empty;
        }
    }
}