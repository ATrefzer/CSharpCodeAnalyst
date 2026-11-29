namespace CSharpCodeAnalyst.Features.Ai;

/// <summary>
///     Answers a single prompt. One implementation per way of reaching a model - an HTTP endpoint
///     with an API key, or the locally installed GitHub Copilot CLI - chosen in the settings.
/// </summary>
public interface IAiClient
{
    /// <summary>
    ///     Returns the model's answer as Markdown.
    /// </summary>
    /// <exception cref="AiClientException">The model could not be reached or gave no answer.</exception>
    Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default);
}
