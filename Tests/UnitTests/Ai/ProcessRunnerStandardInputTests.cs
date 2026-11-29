using System.Text;
using CSharpCodeAnalyst.Common.Processes;

namespace CodeParserTests.UnitTests.Ai;

/// <summary>
///     The ProcessRunner options the Copilot CLI provider depends on: the prompt goes through stdin,
///     and tokens meant for other tools must not reach the child.
/// </summary>
[TestFixture]
public class ProcessRunnerStandardInputTests
{
    [Test]
    public async Task StandardInput_IsWrittenAndClosed()
    {
        // Both tools echo their input and only exit once stdin is closed.
        var options = OperatingSystem.IsWindows()
            ? new ProcessRunner.Options("sort", [])
            : new ProcessRunner.Options("cat", []);

        // Larger than a pipe buffer, so writing and draining must really happen concurrently.
        // Identical short lines: sort.exe limits the line length and may reorder.
        const int lineCount = 50_000;
        var input = string.Join('\n', Enumerable.Repeat("prompt", lineCount)) + "\n";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await ProcessRunner.RunAsync(options with { StandardInput = input, Encoding = new UTF8Encoding(false) }, timeout.Token);

        var lines = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.That(result.ExitCode, Is.EqualTo(0));
        Assert.That(lines, Has.Length.EqualTo(lineCount).And.All.EqualTo("prompt"));
    }

    [Test]
    public async Task RemovedEnvironmentVariables_DoNotReachTheChild()
    {
        const string name = "CSCA_PROCESS_RUNNER_TEST_TOKEN";
        Environment.SetEnvironmentVariable(name, "secret");
        try
        {
            var options = OperatingSystem.IsWindows()
                ? new ProcessRunner.Options("cmd.exe", ["/c", $"if defined {name} (echo present) else (echo absent)"])
                : new ProcessRunner.Options("sh", ["-c", $"if [ -n \"${{{name}+x}}\" ]; then echo present; else echo absent; fi"]);

            var inherited = await ProcessRunner.RunAsync(options);
            var removed = await ProcessRunner.RunAsync(options with { RemovedEnvironmentVariables = [name] });

            Assert.That(inherited.StandardOutput.Trim(), Is.EqualTo("present"));
            Assert.That(removed.StandardOutput.Trim(), Is.EqualTo("absent"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
