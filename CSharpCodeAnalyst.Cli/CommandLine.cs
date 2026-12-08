namespace CSharpCodeAnalyst.Cli;

/// <summary>
///     Entry point of the architectural rules CLI, separated from <c>Program.cs</c> so unit tests
///     can invoke it with custom writers and stubbed solution parsers.
/// </summary>
internal static class CommandLine
{
    /// <summary>No architectural rule violations found.</summary>
    public const int Success = 0;

    /// <summary>Analysis succeeded, one or more architectural rule violations found.</summary>
    public const int ViolationsFound = 1;

    /// <summary>Wrong arguments or validation failed (load/parse error).</summary>
    public const int Failure = 2;

    public const string Usage = """
                                CSharpCodeAnalyst.Cli - architectural rules validator for C# solutions

                                Usage:
                                  CSharpCodeAnalyst.Cli -validate -sln:<solution_file> -rules:<rules_file> [options]

                                Options:
                                  -validate                   Validate a C# solution against architectural rules. Required.
                                  -sln:<file>                 Path to the C# solution file (.sln). Required.
                                  -rules:<file>               Path to the architectural rules text file. Required.
                                  -out:<file>                 Write readable validation results to this file.
                                  -sarif:<file>               Write validation results as SARIF 2.1.0 to this file.
                                  -source-root:<dir>          Repository checkout root for relative paths in -sarif.
                                                              Defaults to the solution directory.
                                  -log-file:<file>            Write log and validation output to this file.
                                  -log-console                Accepted for compatibility (stdout is on by default).
                                  -quiet                      Suppress normal stdout output (errors still go to stderr).
                                  -exclude-projects:<regex>   Semicolon-separated regexes of projects to exclude.
                                                              Overrides appsettings.json if present.
                                  -include-external[:bool]    Include external framework/NuGet types in the graph.
                                                              Overrides appsettings.json if present.
                                  -help                       Show this text.

                                Exit codes:
                                  0 = no violations found
                                  1 = violations found
                                  2 = validation failed (invalid arguments, missing file, or load/parse error)
                                """;

    public static Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        SolutionParseDelegate? parseSolution = null,
        string? settingsDirectory = null)
    {
        return RunCoreAsync(args, output, error, parseSolution, settingsDirectory);
    }

    private static async Task<int> RunCoreAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        SolutionParseDelegate? parseSolution,
        string? settingsDirectory)
    {
        Arguments arguments;
        try
        {
            arguments = Arguments.Parse(args);
        }
        catch (ArgumentException ex)
        {
            return Fail(error, ex.Message);
        }

        if (args.Length == 0 || arguments.Has("help") || arguments.Has("?"))
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? Failure : Success;
        }

        if (!arguments.Has("validate"))
        {
            return Fail(error, "No command given. Use -validate.");
        }

        if (!ValidateOptions.TryParse(arguments, out var options, out var problem))
        {
            return Fail(error, problem);
        }

        try
        {
            var command = new ValidateCommand(options, output, error, parseSolution, settingsDirectory);
            return await command.ExecuteAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error.WriteLine($"Error: {ex.Message}");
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
