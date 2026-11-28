using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using CSharpCodeAnalyst.CodeParser.Parser.Config;
using CSharpCodeAnalyst.Features.Ai;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Services;

namespace CSharpCodeAnalyst.Configuration;

public partial class SettingsDialog
{

    public SettingsDialog(AppSettings applSettings, UserPreferences userSettings)
    {
        InitializeComponent();
        UserPreferences = userSettings.Clone();
        AppSettings = applSettings.Clone();
        LoadSettingsToUi();
    }

    public UserPreferences UserPreferences { get; }

    public AppSettings AppSettings { get; private set; }

    private void LoadSettingsToUi()
    {
        AutoFillGapsInHierarchyCheckBox.IsChecked = AppSettings.AutomaticallyFillGapsInHierarchy;
        WarningLimitTextBox.Text = AppSettings.WarningCodeElementLimit.ToString();

        // Internal format to new line separated.
        ProjectExcludeFilterTextBox.Text = AppSettings.DefaultProjectExcludeFilter.Replace(";", Environment.NewLine);
        IncludeExternalCodeCheckBox.IsChecked = AppSettings.IncludeExternalCode;
        WarnIfFiltersActiveCheckBox.IsChecked = AppSettings.WarnIfFiltersActive;
        ShowOverviewOnImportCheckBox.IsChecked = AppSettings.ShowOverviewOnImport;

        SelectComboBoxItemByTag(PreferredEditorComboBox, UserPreferences.PreferredEditor?.ToString() ?? "Auto");

        var provider = UserPreferences.ResolveAiProvider(AiCredentialStorage.HasApiKey());
        SelectComboBoxItemByTag(AiProviderComboBox, provider.ToString());
        UpdateAiProviderPanels();

        CopilotModelTextBox.Text = UserPreferences.CopilotModel;
        CopilotPathTextBox.Text = UserPreferences.CopilotExecutablePath;

        AiEndpointTextBox.Text = UserPreferences.AiEndpoint;
        AiModelTextBox.Text = UserPreferences.AiModel;
        if (AiCredentialStorage.HasApiKey())
        {
            AiApiKeyBox.Password = "placeholder";
        }
        else
        {
            AiApiKeyBox.Clear();
        }
    }

    private void SaveSettingsFromUi()
    {
        AppSettings.AutomaticallyFillGapsInHierarchy = AutoFillGapsInHierarchyCheckBox.IsChecked ?? true;
        AppSettings.IncludeExternalCode = IncludeExternalCodeCheckBox.IsChecked ?? true;
        AppSettings.WarnIfFiltersActive = WarnIfFiltersActiveCheckBox.IsChecked ?? true;
        AppSettings.ShowOverviewOnImport = ShowOverviewOnImportCheckBox.IsChecked ?? true;

        if (int.TryParse(WarningLimitTextBox.Text, out var warningLimit) && warningLimit > 0)
        {
            AppSettings.WarningCodeElementLimit = warningLimit;
        }

        AppSettings.DefaultProjectExcludeFilter = ProjectExcludeFilterTextBox.Text;

        var selectedEditorTag = (PreferredEditorComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        UserPreferences.PreferredEditor =
            Enum.TryParse<EditorType>(selectedEditorTag, out var editor) ? editor : null;

        var selectedProviderTag = (AiProviderComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        UserPreferences.AiProvider = Enum.TryParse<AiProvider>(selectedProviderTag, out var provider) ? provider : AiProvider.CopilotCli;
        UserPreferences.CopilotModel = CopilotModelTextBox.Text.Trim();
        UserPreferences.CopilotExecutablePath = CopilotPathTextBox.Text.Trim().Trim('"');

        UserPreferences.AiEndpoint = AiEndpointTextBox.Text.Trim();
        UserPreferences.AiModel = AiModelTextBox.Text.Trim();

        // Only update the stored key if the user actually typed something new
        var typedKey = AiApiKeyBox.Password;
        if (typedKey != "placeholder" && typedKey.Length > 0)
        {
            AiCredentialStorage.SaveApiKey(typedKey);
        }
    }

    private void LoadDefaultSettings()
    {
        AppSettings = new AppSettings();
        UserPreferences.AiEndpoint = UserPreferences.DefaultAiEndpoint;
        UserPreferences.AiModel = UserPreferences.DefaultAiModel;
        UserPreferences.AiProvider = AiProvider.CopilotCli;
        UserPreferences.CopilotModel = string.Empty;
        UserPreferences.CopilotExecutablePath = string.Empty;
        UserPreferences.PreferredEditor = null;
        LoadSettingsToUi();
    }

    private void AiProviderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateAiProviderPanels();
    }

    /// <summary>
    ///     Shows only the fields of the selected provider: the Copilot CLI needs neither endpoint nor key.
    /// </summary>
    private void UpdateAiProviderPanels()
    {
        var isCopilot = (AiProviderComboBox.SelectedItem as ComboBoxItem)?.Tag as string != nameof(AiProvider.HttpEndpoint);
        CopilotSettingsPanel.Visibility = isCopilot ? Visibility.Visible : Visibility.Collapsed;
        HttpSettingsPanel.Visibility = isCopilot ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SelectComboBoxItemByTag(ComboBox comboBox, string tag)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == tag) ?? comboBox.Items.OfType<ComboBoxItem>().First();
    }


    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var filter = new ProjectExclusionRegExCollection();
            filter.Initialize(ProjectExcludeFilterTextBox.Text);
        }
        catch (RegexParseException)
        {
            MessageBox.Show(Strings.InvalidFilter_Message, Strings.InvalidFilter_Title, MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        if (!CopilotCliAiClient.IsValidModelName(CopilotModelTextBox.Text))
        {
            MessageBox.Show(string.Format(Strings.AiAdvisor_CopilotInvalidModel, CopilotModelTextBox.Text.Trim()),
                Strings.Settings_AiAdvisor, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        SaveSettingsFromUi();
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void DefaultsButton_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(Strings.Settings_Save_Qustion, Strings.Settings_Save_Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            LoadDefaultSettings();
        }
    }
}