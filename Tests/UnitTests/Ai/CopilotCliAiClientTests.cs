using CSharpCodeAnalyst.Features.Ai;

namespace CodeParserTests.UnitTests.Ai;

/// <summary>
///     The parts of the Copilot CLI provider that do not need the CLI: reading the JSON event
///     stream, the command line and the model name check. A real call costs premium requests and
///     needs a logged-in account, so it is not part of the suite.
/// </summary>
[TestFixture]
public class CopilotCliAiClientTests
{
    [Test]
    public void ExtractAnswer_ReturnsTheLastAssistantMessage_WithItsMarkdownUnchanged()
    {
        const string markdown = "# Cycle\\n\\n```csharp\\nclass A {}\\n```";
        var output = string.Join('\n',
            """{"type":"session.start","data":{}}""",
            """{"type":"assistant.message","data":{"content":"Let me look at this."}}""",
            $$$"""{"type":"assistant.message","data":{"content":"{{{markdown}}}"}}""",
            """{"type":"result","usage":{"premiumRequests":1}}""");

        var answer = CopilotCliAiClient.ExtractAnswer(0, output, string.Empty);

        Assert.That(answer, Is.EqualTo("# Cycle\n\n```csharp\nclass A {}\n```"));
    }

    [Test]
    public void ExtractAnswer_IgnoresLinesThatAreNoEvents()
    {
        var output = "Update available: 1.2.3\r\n{not json\r\n[1,2]\r\n" +
                     """{"type":"assistant.message","data":{"content":"answer"}}""" + "\r\n";

        Assert.That(CopilotCliAiClient.ExtractAnswer(0, output, string.Empty), Is.EqualTo("answer"));
    }

    [Test]
    public void ExtractAnswer_ReportsSessionErrors()
    {
        const string output = """{"type":"session.error","data":{"message":"Model not available"}}""";

        var exception = Assert.Throws<AiClientException>(() => CopilotCliAiClient.ExtractAnswer(1, output, "ignored"));

        Assert.That(exception!.Message, Does.Contain("Model not available").And.Contain("1"));
    }

    [Test]
    public void ExtractAnswer_FallsBackToStandardError()
    {
        var exception = Assert.Throws<AiClientException>(() => CopilotCliAiClient.ExtractAnswer(2, string.Empty, "unknown option --foo"));

        Assert.That(exception!.Message, Does.Contain("unknown option --foo"));
    }

    [Test]
    public void ExtractAnswer_WithoutAnswer_FailsEvenOnExitCodeZero()
    {
        Assert.Throws<AiClientException>(() => CopilotCliAiClient.ExtractAnswer(0, """{"type":"result"}""", string.Empty));
    }

    [Test]
    public void ExtractAnswer_OnAnAuthenticationError_ExplainsHowToLogIn()
    {
        var exception = Assert.Throws<AiClientException>(() =>
            CopilotCliAiClient.ExtractAnswer(1, string.Empty, "Error: No authentication information found."));

        Assert.That(exception!.Message, Does.Contain("copilot login"));
    }

    [Test]
    public void BuildArguments_DisablesToolsAndRequestsJson()
    {
        var arguments = CopilotCliAiClient.BuildArguments(string.Empty);

        Assert.That(arguments, Does.Contain("--available-tools=none"));
        Assert.That(arguments, Does.Contain("--no-custom-instructions"));
        Assert.That(string.Join(' ', arguments), Does.Contain("--output-format json"));
        Assert.That(arguments, Does.Not.Contain("--model"), "An empty model leaves the choice to the CLI.");
    }

    [Test]
    public void BuildArguments_PassesTheModel()
    {
        var arguments = CopilotCliAiClient.BuildArguments(" claude-sonnet-5.5 ");

        Assert.That(string.Join(' ', arguments), Does.EndWith("--model claude-sonnet-5.5"));
    }

    [TestCase("", true)]
    [TestCase("claude-sonnet-5.5", true)]
    [TestCase("gpt-6-luna", true)]
    [TestCase("model & calc", false)]
    [TestCase("model\"", false)]
    public void IsValidModelName(string model, bool expected)
    {
        Assert.That(CopilotCliAiClient.IsValidModelName(model), Is.EqualTo(expected));
    }

    [Test]
    public void FindExecutable_ReturnsNullForAMissingPath()
    {
        var missing = Path.Combine(Path.GetTempPath(), "missing_" + Guid.NewGuid().ToString("N"), "copilot.exe");

        Assert.That(CopilotCliAiClient.FindExecutable(missing), Is.Null);
    }

    [Test]
    public void FindExecutable_OnWindows_FindsTheCmdShimOfAnNpmInstallation()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("PATHEXT lookup is Windows-only.");
        }

        var directory = Path.Combine(Path.GetTempPath(), "copilot_find_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // npm installs an extensionless shell script next to the .cmd - it must not be chosen.
            File.WriteAllText(Path.Combine(directory, "copilot"), "#!/bin/sh");
            File.WriteAllText(Path.Combine(directory, "copilot.cmd"), "@echo off");

            var found = CopilotCliAiClient.FindExecutable(Path.Combine(directory, "copilot"));

            Assert.That(found, Is.EqualTo(Path.Combine(directory, "copilot.cmd")).IgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
