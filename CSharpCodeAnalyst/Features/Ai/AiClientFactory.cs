using System.Diagnostics.CodeAnalysis;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Features.Ai;

/// <summary>
///     Builds the <see cref="IAiClient" /> the user preferences ask for, or explains what is missing.
/// </summary>
public static class AiClientFactory
{
    /// <param name="problem">When false is returned: a message telling the user what to set up.</param>
    public static bool TryCreate(UserPreferences preferences, [NotNullWhen(true)] out IAiClient? client, out string problem)
    {
        client = null;
        problem = string.Empty;

        var hasApiKey = AiCredentialStorage.HasApiKey();
        switch (preferences.ResolveAiProvider(hasApiKey))
        {
            case AiProvider.HttpEndpoint:
                if (string.IsNullOrWhiteSpace(preferences.AiEndpoint) || !hasApiKey)
                {
                    problem = Strings.AiAdvisor_NoEndpoint;
                    return false;
                }

                client = new HttpAiClient(preferences.AiEndpoint, AiCredentialStorage.LoadApiKey(), preferences.AiModel);
                return true;

            default:
                if (!CopilotCliAiClient.IsValidModelName(preferences.CopilotModel))
                {
                    problem = string.Format(Strings.AiAdvisor_CopilotInvalidModel, preferences.CopilotModel);
                    return false;
                }

                var executable = CopilotCliAiClient.FindExecutable(preferences.CopilotExecutablePath);
                if (executable is null)
                {
                    var name = string.IsNullOrWhiteSpace(preferences.CopilotExecutablePath)
                        ? CopilotCliAiClient.DefaultExecutableName
                        : preferences.CopilotExecutablePath;
                    problem = string.Format(Strings.AiAdvisor_CopilotNotFound, name);
                    return false;
                }

                client = new CopilotCliAiClient(executable, preferences.CopilotModel);
                return true;
        }
    }
}
