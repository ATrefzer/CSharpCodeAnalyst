using System.Diagnostics;
using System.IO;
using System.Text;

namespace CSharpCodeAnalyst.Common.Processes;

/// <summary>
///     Runs an external tool and waits for it. Used by the importers that shell out - doxygen and
///     the Dart extractor - and by the AI advisor for the GitHub Copilot CLI, so the three things that are easy to get wrong are solved once:
///     both output streams are drained while waiting (a child that fills a redirected pipe blocks
///     forever otherwise - reading stdout to the end before touching stderr is exactly that bug),
///     arguments are quoted by the framework, and a cancelled run actually kills the child.
///     <para>
///         The git history still has its own runner (CSharpCodeAnalyst.History/System); folding it
///         in here is a separate step.
///     </para>
/// </summary>
public static class ProcessRunner
{
    /// <summary>
    ///     Every await is configured not to resume on the caller's context, so that
    ///     <see cref="IsAvailable" /> can block on this without deadlocking the UI thread.
    /// </summary>
    public static async Task<Result> RunAsync(Options options, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(options.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = options.StandardInput is not null
        };

        if (options.Encoding is not null)
        {
            startInfo.StandardOutputEncoding = options.Encoding;
            startInfo.StandardErrorEncoding = options.Encoding;
            if (options.StandardInput is not null)
            {
                startInfo.StandardInputEncoding = options.Encoding;
            }
        }

        foreach (var name in options.RemovedEnvironmentVariables)
        {
            startInfo.Environment.Remove(name);
        }

        if (options.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = options.WorkingDirectory;
        }

        // ArgumentList quotes each argument for us - paths with spaces are common here.
        foreach (var argument in options.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException($"Failed to start '{options.FileName}'.");

        // Deliberately not cancellable: after a kill the pipes close and both reads complete on
        // their own. Cancelling them instead would leave two faulted tasks nobody observes.
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        // Written while both outputs are drained: a child that answers before it has read all of
        // its input would otherwise block on a full stdout pipe while we block on a full stdin pipe.
        var standardInput = options.StandardInput is null
            ? Task.CompletedTask
            : WriteStandardInputAsync(process.StandardInput, options.StandardInput);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Merely giving up the wait would leave the child running: disposing the Process only
            // releases our handle, and the tool would keep writing into pipes nobody reads.
            TryKill(process);

            // The kill breaks the pipe, so the write ends promptly - and it must end before the
            // process (and with it the stream it writes to) is disposed.
            await standardInput.ConfigureAwait(false);
            throw;
        }

        await standardInput.ConfigureAwait(false);

        return new Result(process.ExitCode, await standardOutput.ConfigureAwait(false), await standardError.ConfigureAwait(false));
    }

    /// <summary>
    ///     Whether the tool can be started at all and answers with a success exit code - the usual
    ///     way to probe a prerequisite before offering an import. A tool that does not answer within
    ///     <paramref name="timeout" /> counts as unavailable rather than blocking the caller forever.
    /// </summary>
    public static bool IsAvailable(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        try
        {
            using var timeoutSource = new CancellationTokenSource(timeout);
            var result = RunAsync(new Options(fileName, arguments), timeoutSource.Token).GetAwaiter().GetResult();
            return result.ExitCode == 0;
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or SystemException)
        {
            // Not on the PATH, not executable, or hung - all of them mean "cannot be used".
            return false;
        }
    }

    private static async Task WriteStandardInputAsync(StreamWriter writer, string text)
    {
        try
        {
            await writer.WriteAsync(text).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The child exited (or was killed) without reading everything. Its exit code and
            // output say why; a broken pipe on our side adds nothing to that.
        }
        finally
        {
            try
            {
                // Closing signals end of input; a tool that reads stdin to the end waits for it.
                writer.Close();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // Same as above - the pipe is already gone.
            }
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception e) when (e is InvalidOperationException or SystemException)
        {
            // It exited by itself in the meantime, or we are not allowed to - nothing to do.
        }
    }

    /// <param name="FileName">The executable; looked up on the PATH when it is not a path.</param>
    /// <param name="Arguments">One entry per argument, unquoted - the framework quotes them.</param>
    /// <param name="WorkingDirectory">Null for the current directory.</param>
    public sealed record Options(string FileName, IReadOnlyList<string> Arguments, string? WorkingDirectory = null)
    {
        /// <summary>
        ///     Text written to the child's stdin, which is then closed. Null leaves stdin alone. This is
        ///     the way to hand over input that is too large for a command line (about 32,000 characters
        ///     on Windows).
        /// </summary>
        public string? StandardInput { get; init; }

        /// <summary>
        ///     Encoding for stdin, stdout and stderr. Null keeps the platform default, which on Windows
        ///     is the console code page - pass a BOM-less <see cref="UTF8Encoding" /> for tools that
        ///     speak UTF-8.
        /// </summary>
        public Encoding? Encoding { get; init; }

        /// <summary>
        ///     Environment variables of this process that the child must not inherit.
        /// </summary>
        public IReadOnlyList<string> RemovedEnvironmentVariables { get; init; } = [];
    }

    public sealed record Result(int ExitCode, string StandardOutput, string StandardError)
    {
        /// <summary>
        ///     The last few lines of whichever stream carries the diagnosis, for an error message.
        /// </summary>
        public string ErrorTail
        {
            get
            {
                var text = StandardError.Trim().Length > 0 ? StandardError : StandardOutput;
                text = text.Trim();
                const int maxLength = 500;
                return text.Length <= maxLength ? text : "..." + text[^maxLength..];
            }
        }
    }
}
