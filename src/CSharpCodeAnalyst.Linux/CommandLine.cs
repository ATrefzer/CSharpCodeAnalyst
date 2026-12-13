namespace CSharpCodeAnalyst.Linux;

/// <summary>
///     Entry point of the Linux command line, separated from Program so that the tests
///     can run it with their own writers.
/// </summary>
internal static class CommandLine
{
    /// <summary>The command ran and wrote its output.</summary>
    public const int Success = 0;

    /// <summary>
    ///     The command line was wrong or the command failed, see the error output. Same value as
    ///     "validation failed" in the application's own command line.
    /// </summary>
    public const int Failure = 2;

    public const string Usage = """
                                CSharpCodeAnalyst.Linux - code graphs where the application cannot run

                                Imports a code base and writes the code graph in the plain text graph format.
                                Open the file on Windows with Import > Plain text in CSharpCodeAnalyst.

                                Usage:
                                  CSharpCodeAnalyst.Linux -doxygen -source:<dir> -out:<file> [options]
                                  CSharpCodeAnalyst.Linux -clangd -yaml:<file> -out:<file> [options]

                                Doxygen options (C++, Python, Java):
                                  -source:<dir>            Source directory doxygen runs over (recursively). Required.
                                  -out:<file>              Graph file to write. Required.
                                  -language:<language>     cpp (default), python or java.
                                  -hierarchy:<mode>        declared (default): namespaces / packages from the code.
                                                           directories: namespaces from the directory structure.
                                  -name:<name>             Project name, the root of the graph. Default: the source
                                                           directory's name.
                                  -work-dir:<dir>          Keep the Doxyfile and doxygen's XML in this directory.
                                                           Default: a temporary directory that is deleted afterwards.

                                  doxygen must be on the PATH (Ubuntu: sudo apt install doxygen).

                                Clangd options (C++ from clangd-indexer --format=yaml):
                                  -yaml:<file>             YAML index file produced by clangd-indexer. Required;
                                                           pass multiple -yaml:<file> arguments to merge projects.
                                  -out:<file>              Graph file to write. Required.
                                  -source:<prefix>         Source root prefix to filter out system and third-party
                                                           headers. Optional for declared, required for directories.
                                  -hierarchy:<mode>        declared (default): C++ namespaces from the code.
                                                           directories: namespaces from the folders below -source.
                                  -name:<name>             Project name, the root of the graph. Default: last segment
                                                           of -source, or the first YAML file name.

                                General options:
                                  -help                    Show this text.

                                Exit codes: 0 = graph written, 2 = failed (see error output).
                                """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        Arguments arguments;
        try
        {
            arguments = Arguments.Parse(args);
        }
        catch (ArgumentException e)
        {
            return Fail(error, e.Message);
        }

        if (args.Length == 0 || arguments.Has("help") || arguments.Has("?"))
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? Failure : Success;
        }

        var hasDoxygen = arguments.Has("doxygen");
        var hasClangd = arguments.Has("clangd");

        if (!hasDoxygen && !hasClangd)
        {
            return Fail(error, "No command given. Use -doxygen or -clangd.");
        }

        if (hasDoxygen && hasClangd)
        {
            return Fail(error, "Choose either -doxygen or -clangd, not both.");
        }

        if (hasClangd)
        {
            if (!ClangdExportOptions.TryParse(arguments, out var clangdOptions, out var clangdProblem))
            {
                return Fail(error, clangdProblem);
            }

            return await ExecuteSafelyAsync(() => new ClangdExportCommand(clangdOptions, output).ExecuteAsync(cancellationToken), error);
        }

        if (!DoxygenExportOptions.TryParse(arguments, out var doxygenOptions, out var doxygenProblem))
        {
            return Fail(error, doxygenProblem);
        }

        return await ExecuteSafelyAsync(() => new DoxygenExportCommand(doxygenOptions, output).ExecuteAsync(cancellationToken), error);
    }

    private static async Task<int> ExecuteSafelyAsync(Func<Task> action, TextWriter error)
    {
        try
        {
            await action();
            return Success;
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("Cancelled.");
            return Failure;
        }
        catch (Exception e)
        {
            // Every failure the run can hit (missing tool, unreadable input, an output path we
            // cannot write) ends up here. The message is meant for a person reading a terminal;
            // the stack trace would only bury it.
            error.WriteLine($"Error: {e.Message}");
            return Failure;
        }
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine($"Error: {message}");
        error.WriteLine("Run with -help for the usage.");
        return Failure;
    }
}
