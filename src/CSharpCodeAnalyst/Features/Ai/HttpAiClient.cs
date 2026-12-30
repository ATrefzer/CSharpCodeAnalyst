using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CSharpCodeAnalyst.Features.Ai;

/// <summary>
///     Sends a single user prompt to an LLM endpoint and returns the response text.
///     Supports Anthropic Messages API and OpenAI-compatible chat completions API.
///     The format is auto-detected based on the endpoint URL.
/// </summary>
public class HttpAiClient(string endpoint, string apiKey, string model) : IAiClient
{
    /// <summary>
    ///     Limits the whole output. Current Claude models think before they answer, and the thinking
    ///     counts as well, even though its text is not returned.
    /// </summary>
    private const int AnthropicMaxTokens = 16000;

    /// <summary>
    ///     The answer arrives in one piece, so the default of 100 seconds is too short for a long one.
    /// </summary>
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromMinutes(10) };

    public async Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default)
    {
        if (endpoint.Contains("anthropic.com", StringComparison.OrdinalIgnoreCase))
        {
            return await SendAnthropicAsync(endpoint, apiKey, model, prompt, cancellationToken);
        }

        return await SendOpenAiAsync(endpoint, apiKey, model, prompt, cancellationToken);
    }

    private static async Task<string> SendAnthropicAsync(
        string endpoint,
        string apiKey,
        string model,
        string prompt,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            model,
            max_tokens = AnthropicMaxTokens,
            messages = new[] { new { role = "user", content = prompt } }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Content = new StringContent(
            JsonSerializer.Serialize(body),
            Encoding.UTF8,
            "application/json");

        var response = await HttpClient.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new AiClientException($"API error {(int)response.StatusCode}: {json}");
        }

        return ExtractAnthropicAnswer(json);
    }

    /// <summary>
    ///     Reads the answer from a successful Messages API response. The content is a list of typed
    ///     blocks and the text is not necessarily the first one: a thinking block may precede it.
    /// </summary>
    /// <exception cref="AiClientException">The response contains no answer.</exception>
    internal static string ExtractAnthropicAnswer(string json)
    {
        var node = JsonNode.Parse(json);
        var stopReason = node?["stop_reason"]?.GetValue<string>();

        if (stopReason == "refusal")
        {
            var explanation = node?["stop_details"]?["explanation"]?.GetValue<string>();
            throw new AiClientException($"The model declined the request. {explanation}".TrimEnd());
        }

        var blocks = node?["content"] as JsonArray ?? [];
        var text = string.Concat(blocks
            .Where(block => block?["type"]?.GetValue<string>() == "text")
            .Select(block => block?["text"]?.GetValue<string>()));

        var isTruncated = stopReason == "max_tokens";
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new AiClientException(isTruncated
                ? $"The model reached the limit of {AnthropicMaxTokens} output tokens before it started to answer."
                : $"Unexpected Anthropic response format: no text in the response (stop reason: {stopReason ?? "none"}).");
        }

        return isTruncated
            ? $"{text}\n\n---\n\n*The answer is incomplete: the limit of {AnthropicMaxTokens} output tokens was reached.*"
            : text;
    }

    private static async Task<string> SendOpenAiAsync(
        string endpoint,
        string apiKey,
        string model,
        string prompt,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            model,
            messages = new[] { new { role = "user", content = prompt } }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(body),
            Encoding.UTF8,
            "application/json");

        var response = await HttpClient.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new AiClientException($"API error {(int)response.StatusCode}: {json}");
        }

        var node = JsonNode.Parse(json);
        var text = node?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        return text ?? throw new AiClientException("Unexpected OpenAI response format.");
    }
}
