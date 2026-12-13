namespace CSharpCodeAnalyst.Configuration;

/// <summary>
///     How the AI advisor reaches a model.
/// </summary>
public enum AiProvider
{
    /// <summary>
    ///     The GitHub Copilot CLI installed on this machine, with the account logged in to it.
    ///     Needs no API key - many companies have Copilot but no API access.
    /// </summary>
    CopilotCli,

    /// <summary>
    ///     An Anthropic or OpenAI-compatible HTTP endpoint with an API key.
    /// </summary>
    HttpEndpoint
}
