using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CSharpCodeAnalyst.Common.Processes;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Features.Ai;

/// <summary>
///     Answers a prompt with the locally installed GitHub Copilot CLI instead of an HTTP endpoint.
///     Uses the account logged in to the CLI ("copilot login" once), so no API key is needed -
///     many companies have Copilot licenses but no API access.
///     <para>
///         The prompt goes through stdin (as an argument it would hit the command-line limit), the
///         answer is read from the JSON events (the text output is rendered for a terminal and loses
///         headings and code fences), and all tools are switched off: Copilot is an agent, and here
///         it must only answer from the text it is given.
///     </para>
/// </summary>
public sealed partial class CopilotCliAiClient(string executable, string model) : IAiClient
{
    public const string DefaultExecutableName = "copilot";

    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    /// <summary>
    ///     The Copilot CLI prefers these over its stored login. A GITHUB_TOKEN that happens to be set
    ///     for something else (CI scripts, other tools) usually has no Copilot permission and would
    ///     make every call fail. COPILOT_GITHUB_TOKEN still reaches the CLI for deliberate token use.
    ///     COPILOT_ALLOW_ALL would re-enable the tools we switch off.
    /// </summary>
    private static readonly string[] RemovedEnvironmentVariables = ["GITHUB_TOKEN", "GH_TOKEN", "COPILOT_ALLOW_ALL"];

    // The Copilot CLI is an agent whose own system prompt asks for short chat answers. It cannot be
    // replaced, so the prompt states explicitly that the answer is a document. It is repeated at the
    // end because the serialized graph in between can be long.
    private const string PromptPrefix = """
        The answer to this message is shown to the user as a Markdown document in a separate window; it is not a chat reply.
        Answer in full from the text below alone, as long as the content requires. Guidance to keep chat replies short does not apply to this document.
        Do not use tools, do not announce what you are going to do, and return only the requested output.


        """;

    private const string PromptSuffix = """


        Reminder: return the complete analysis as Markdown, without any introduction or closing remark. There is no word limit.
        """;

    public async Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default)
    {
        // An empty working directory: no AGENTS.md or repository instructions are picked up, and
        // "@name" in the prompt (attributes, npm scopes) cannot be mistaken for a file reference.
        var workingDirectory = Path.Combine(Path.GetTempPath(), "CSharpCodeAnalyst", "copilot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workingDirectory);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(Timeout);

        ProcessRunner.Result result;
        try
        {
            var options = new ProcessRunner.Options(executable, BuildArguments(model), workingDirectory)
            {
                StandardInput = PromptPrefix + prompt + PromptSuffix,
                Encoding = new UTF8Encoding(false),
                RemovedEnvironmentVariables = RemovedEnvironmentVariables
            };
            result = await ProcessRunner.RunAsync(options, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiClientException(string.Format(Strings.AiAdvisor_CopilotTimeout, Timeout.TotalMinutes));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            throw new AiClientException(string.Format(Strings.AiAdvisor_CopilotStartFailed, executable, e.Message));
        }
        finally
        {
            TryDeleteDirectory(workingDirectory);
        }

        return ExtractAnswer(result.ExitCode, result.StandardOutput, result.StandardError);
    }

    public static IReadOnlyList<string> BuildArguments(string model)
    {
        List<string> arguments =
        [
            "--output-format", "json",
            "--stream", "off",
            // An empty allowlist is ignored by the CLI. A name that does not exist disables all tools.
            "--available-tools=none",
            "--disable-builtin-mcps",
            "--no-custom-instructions",
            "--no-ask-user"
        ];

        if (!string.IsNullOrWhiteSpace(model))
        {
            arguments.Add("--model");
            arguments.Add(model.Trim());
        }

        return arguments;
    }

    /// <summary>
    ///     Model names are passed on the command line, and an npm-installed CLI is a .cmd file that
    ///     cmd.exe parses again. Allowing only the characters model names consist of keeps a typo
    ///     from turning into a second command.
    /// </summary>
    public static bool IsValidModelName(string model)
    {
        return ModelNamePattern().IsMatch(model.Trim());
    }

    /// <summary>
    ///     Picks the answer out of the JSON event stream (one event per line). The last assistant
    ///     message is the answer; error events become the exception message.
    /// </summary>
    /// <exception cref="AiClientException">The CLI failed or gave no answer.</exception>
    public static string ExtractAnswer(int exitCode, string standardOutput, string standardError)
    {
        var messages = new List<string>();
        var errors = new List<string>();

        // Split at '\n' only: JSON strings may contain unescaped U+2028 and similar separators.
        foreach (var line in standardOutput.Split('\n'))
        {
            var text = line.Trim();
            if (!text.StartsWith('{'))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var type = GetString(root, "type");
                var data = root.TryGetProperty("data", out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

                switch (type)
                {
                    case "assistant.message":
                        var content = GetString(data, "content");
                        if (!string.IsNullOrWhiteSpace(content))
                        {
                            messages.Add(content);
                        }

                        break;

                    case "session.error":
                        errors.Add(GetString(data, "message") ?? Strings.AiAdvisor_CopilotUnknownError);
                        break;
                }
            }
            catch (JsonException)
            {
                // Not an event - the CLI may print plain text lines (warnings, update notices).
            }
        }

        if (exitCode == 0 && messages.Count > 0)
        {
            return messages[^1];
        }

        var details = errors.Count > 0 ? string.Join("; ", errors) : Tail(standardError.Trim());
        if (details.Length == 0)
        {
            details = Strings.AiAdvisor_CopilotNoAnswer;
        }

        if (details.Contains("authenticat", StringComparison.OrdinalIgnoreCase))
        {
            // The CLI's own advice is to set GITHUB_TOKEN, which we deliberately do not pass on.
            details += " " + Strings.AiAdvisor_CopilotLoginHint;
        }

        throw new AiClientException(string.Format(Strings.AiAdvisor_CopilotFailed, exitCode, details));
    }

    /// <summary>
    ///     Full path of the Copilot CLI, or null if it cannot be found. Without a configured path,
    ///     "copilot" is looked up on the PATH. On Windows the PATHEXT extensions are tried the way the
    ///     shell does, because an npm installation provides copilot.cmd, not copilot.exe.
    /// </summary>
    public static string? FindExecutable(string? configuredPath)
    {
        var name = string.IsNullOrWhiteSpace(configuredPath) ? DefaultExecutableName : configuredPath.Trim().Trim('"');

        try
        {
            if (Path.IsPathRooted(name) || name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar))
            {
                return GetCandidates(Path.GetFullPath(name)).FirstOrDefault(File.Exists);
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var match = GetCandidates(Path.Combine(Path.GetFullPath(entry.Trim('"')), name)).FirstOrDefault(File.Exists);
                if (match is not null)
                {
                    return match;
                }
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // A malformed PATH entry must not take the whole lookup down.
            }
        }

        return null;
    }

    private static IEnumerable<string> GetCandidates(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            yield return path;
            yield break;
        }

        // An extensionless file on Windows is npm's shell script for Git Bash - it cannot be started.
        if (Path.HasExtension(path))
        {
            yield return path;
        }

        var extensions = Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(extensions))
        {
            extensions = ".COM;.EXE;.BAT;.CMD";
        }

        foreach (var extension in extensions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            yield return path + extension;
        }
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(propertyName, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string Tail(string text)
    {
        const int maxLength = 500;
        return text.Length <= maxLength ? text : "..." + text[^maxLength..];
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A grandchild that outlived the kill may still hold it. It is empty and in %TEMP%.
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:\-]*$")]
    private static partial Regex ModelNamePattern();
}
