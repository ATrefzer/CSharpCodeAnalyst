using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CSharpCodeAnalyst.Shared.Services;

namespace CSharpCodeAnalyst.Configuration;

/// <summary>
///     Manages user-specific persistent preferences (userSettings.json in %LocalAppData%).
/// </summary>
public class UserPreferences
{
    private string _settingsPath;

    [JsonConstructor]
    private UserPreferences()
    {
        _settingsPath = string.Empty;
    }

    private UserPreferences(string settingsPath)
    {
        _settingsPath = settingsPath;
    }

    public const string DefaultAiEndpoint = "https://api.anthropic.com/v1/messages";
    public const string DefaultAiModel = "claude-opus-4-6";

    public List<string> RecentFiles { get; set; } = [];

    public string AiEndpoint { get; set; } = DefaultAiEndpoint;

    public string AiModel { get; set; } = DefaultAiModel;

    /// <summary>
    ///     How the AI advisor reaches a model. Null means the user never chose - see
    ///     <see cref="ResolveAiProvider" />.
    /// </summary>
    public AiProvider? AiProvider { get; set; }

    /// <summary>
    ///     Model for the GitHub Copilot CLI. Empty lets the CLI use its default model.
    /// </summary>
    public string CopilotModel { get; set; } = string.Empty;

    /// <summary>
    ///     Path to the GitHub Copilot CLI. Empty looks up "copilot" on the PATH.
    /// </summary>
    public string CopilotExecutablePath { get; set; } = string.Empty;

    /// <summary>
    ///     Editor to use for "jump to code". Null means auto-detect (the pre-existing behavior):
    ///     the first installed editor from <see cref="SourceLocationNavigator" />'s built-in
    ///     preference order.
    /// </summary>
    public EditorType? PreferredEditor { get; set; }

    /// <summary>
    ///     Loads user preferences from disk, or creates a new default instance when no file exists.
    ///     Call this once at startup and pass the result through dependency injection.
    /// </summary>
    public static UserPreferences LoadOrCreate()
    {
        var appDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CSharpCodeAnalyst");
        Directory.CreateDirectory(appDir);

        var settingsPath = Path.Combine(appDir, "userSettings.json");

        if (File.Exists(settingsPath))
        {
            try
            {
                var json = File.ReadAllText(settingsPath);
                var loadOptions = new JsonSerializerOptions();
                loadOptions.Converters.Add(new JsonStringEnumConverter());
                var loaded = JsonSerializer.Deserialize<UserPreferences>(json, loadOptions);
                if (loaded != null)
                {
                    loaded._settingsPath = settingsPath;
                    return loaded;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError(ex.ToString());
            }
        }

        return new UserPreferences(settingsPath);
    }

    /// <summary>
    ///     The provider to use. When none was chosen, the Copilot CLI is the default - unless an API key
    ///     is stored: that user configured an endpoint before the Copilot option existed, and it must
    ///     keep working after the update.
    /// </summary>
    public AiProvider ResolveAiProvider(bool hasStoredApiKey)
    {
        return AiProvider ?? (hasStoredApiKey ? Configuration.AiProvider.HttpEndpoint : Configuration.AiProvider.CopilotCli);
    }

    public void Save()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        var json = JsonSerializer.Serialize(this, options);
        File.WriteAllText(_settingsPath, json);
    }

    public void AddRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        RecentFiles.Remove(filePath);
        RecentFiles.Insert(0, filePath);
        if (RecentFiles.Count > 10)
        {
            RecentFiles.RemoveAt(10);
        }

        Save();
    }

    public UserPreferences Clone()
    {
        return new UserPreferences
        {
            RecentFiles = new List<string>(this.RecentFiles),
            AiEndpoint = this.AiEndpoint,
            AiModel = this.AiModel,
            AiProvider = this.AiProvider,
            CopilotModel = this.CopilotModel,
            CopilotExecutablePath = this.CopilotExecutablePath,
            PreferredEditor = this.PreferredEditor,
            _settingsPath = this._settingsPath
        };
    }
}
