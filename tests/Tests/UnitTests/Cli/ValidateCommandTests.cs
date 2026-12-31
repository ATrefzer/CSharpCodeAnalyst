using System.Text.Json;
using CodeParserTests.Helper;
using CSharpCodeAnalyst.Cli;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CodeParserTests.UnitTests.Cli;

[TestFixture]
public class ValidateCommandTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CSharpCodeAnalyst_CliTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public async Task HelpFlag_PrintsUsageAndReturnsSuccess()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(["-help"], output, error);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Success));
            Assert.That(output.ToString(), Does.Contain("CSharpCodeAnalyst.Cli"));
            Assert.That(error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task NoArgs_PrintsUsageAndReturnsFailure()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync([], output, error);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Failure));
            Assert.That(output.ToString(), Does.Contain("Usage:"));
        });
    }

    [Test]
    public async Task UnknownArgument_FailsLoudlyWithExitCode2()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(
            ["-sln:a.sln", "-rules:r.txt", "-bogus:123"],
            output,
            error);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Failure));
            Assert.That(error.ToString(), Does.Contain("Unknown argument '-bogus'"));
        });
    }

    [Test]
    public async Task MissingSolutionFile_ReturnsFailureWithoutInvokingParser()
    {
        var rulesPath = WriteFile("rules.txt", "DENY A.** -> B.**");
        var parserCalled = false;
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(
            [$"-sln:{Path.Combine(_tempDir, "missing.sln")}", $"-rules:{rulesPath}"],
            output,
            error,
            (_, _) =>
            {
                parserCalled = true;
                throw new AssertionException("Parser must not be invoked when the solution file is missing.");
            },
            _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Failure));
            Assert.That(parserCalled, Is.False);
            Assert.That(error.ToString(), Does.Contain("Solution file not found"));
        });
    }

    [Test]
    public async Task InvalidRulesSyntax_FailsFastBeforeInvokingParser()
    {
        var slnPath = WriteFile("app.sln", "");
        var rulesPath = WriteFile("rules.txt", "NOT_A_VALID_RULE");
        var parserCalled = false;
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(
            [$"-sln:{slnPath}", $"-rules:{rulesPath}"],
            output,
            error,
            (_, _) =>
            {
                parserCalled = true;
                throw new AssertionException("Parser must not be invoked when rules syntax is invalid.");
            },
            _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Failure));
            Assert.That(parserCalled, Is.False);
            Assert.That(error.ToString(), Does.Contain("line 1"));
        });
    }

    [Test]
    public async Task CleanValidation_WithoutValidateFlag_WritesReportToStdoutAndProgressToStderr()
    {
        var slnPath = WriteFile("app.sln", "");
        var rulesPath = WriteFile("rules.txt", "DENY MyApp.Business.** -> MyApp.Data.**");
        var sarifPath = Path.Combine(_tempDir, "out", "report.sarif");

        var graph = new TestCodeGraph();
        var business = graph.CreateNamespace("MyApp.Business");
        var data = graph.CreateNamespace("MyApp.Data");
        graph.CreateClass("OrderLogic", business);
        graph.CreateClass("OrderRepo", data);

        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(
            [
                $"-sln:{slnPath}",
                $"-rules:{rulesPath}",
                $"-sarif:{sarifPath}",
                $"-source-root:{_tempDir}"
            ],
            output,
            error,
            (_, _) => Task.FromResult(new SolutionParseOutput(graph, new MetricStore(), false, string.Empty, string.Empty)),
            _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Success));
            Assert.That(output.ToString(), Does.Contain("No rule violations found."));
            Assert.That(output.ToString(), Does.Not.Contain("Verify architectural rules."), "Progress belongs on stderr, not stdout");
            Assert.That(error.ToString(), Does.Contain("Verify architectural rules."));
            Assert.That(File.Exists(sarifPath), Is.True);
        });

        using var sarif = JsonDocument.Parse(await File.ReadAllTextAsync(sarifPath));
        Assert.That(sarif.RootElement.GetProperty("runs")[0].GetProperty("results").GetArrayLength(), Is.EqualTo(0));
    }

    [Test]
    public async Task ViolationsFound_AcceptsOptionalValidateFlag_AndQuietSuppressesStderrProgressOnly()
    {
        var slnPath = WriteFile("app.sln", "");
        var rulesPath = WriteFile("rules.txt", "DENY MyApp.Business.** -> MyApp.Data.**");
        var sarifPath = Path.Combine(_tempDir, "report.sarif");

        var graph = new TestCodeGraph();
        var business = graph.CreateNamespace("MyApp.Business");
        var data = graph.CreateNamespace("MyApp.Data");
        var logic = graph.CreateClass("OrderLogic", business);
        var repo = graph.CreateClass("OrderRepo", data);
        logic.Relationships.Add(new Relationship(logic.Id, repo.Id, RelationshipType.Uses)
        {
            SourceLocations = [new SourceLocation(Path.Combine(_tempDir, "OrderLogic.cs"), 12, 5)]
        });

        var output = new StringWriter();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(
            [
                "-validate",
                $"-sln:{slnPath}",
                $"-rules:{rulesPath}",
                $"-sarif:{sarifPath}",
                $"-source-root:{_tempDir}",
                "-quiet"
            ],
            output,
            error,
            (_, _) => Task.FromResult(new SolutionParseOutput(graph, new MetricStore(), false, string.Empty, string.Empty)),
            _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.ViolationsFound));
            Assert.That(output.ToString(), Does.Contain("OrderLogic"), "Report must still go to stdout under -quiet");
            Assert.That(output.ToString(), Does.Contain("OrderRepo"));
            Assert.That(error.ToString(), Is.Empty, "-quiet should suppress progress/info on stderr");
        });

        using var sarif = JsonDocument.Parse(await File.ReadAllTextAsync(sarifPath));
        var results = sarif.RootElement.GetProperty("runs")[0].GetProperty("results");
        Assert.That(results.GetArrayLength(), Is.EqualTo(1));
        Assert.That(results[0].GetProperty("ruleId").GetString(), Is.EqualTo("DENY"));
    }

    [Test]
    public async Task Settings_ReadsAppSettingsJson_AndAllowsCliOverrides()
    {
        var slnPath = WriteFile("app.sln", "");
        var rulesPath = WriteFile("rules.txt", "");
        WriteFile("appsettings.json", """
                                      {
                                        "ApplicationSettings": {
                                          "DefaultProjectExcludeFilter": ".*Tests;.*Benchmarks",
                                          "IncludeExternalCode": true,
                                          "BuildConfiguration": "Release"
                                        }
                                      }
                                      """);

        CliSettings? capturedFromFile = null;
        await CommandLine.RunAsync(
            [$"-sln:{slnPath}", $"-rules:{rulesPath}"],
            new StringWriter(),
            new StringWriter(),
            (_, settings) =>
            {
                capturedFromFile = settings;
                return Task.FromResult(new SolutionParseOutput(new TestCodeGraph(), new MetricStore(), false, string.Empty, string.Empty));
            },
            _tempDir);

        CliSettings? capturedOverridden = null;
        await CommandLine.RunAsync(
            [$"-sln:{slnPath}", $"-rules:{rulesPath}", "-exclude-projects:.*Specs", "-include-external:false", "-configuration:Staging"],
            new StringWriter(),
            new StringWriter(),
            (_, settings) =>
            {
                capturedOverridden = settings;
                return Task.FromResult(new SolutionParseOutput(new TestCodeGraph(), new MetricStore(), false, string.Empty, string.Empty));
            },
            _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(capturedFromFile, Is.EqualTo(new CliSettings(".*Tests;.*Benchmarks", true, "Release")));
            Assert.That(capturedOverridden, Is.EqualTo(new CliSettings(".*Specs", false, "Staging")));
        });
    }

    [Test]
    public async Task ConfigurationWithoutName_FailsLoudlyWithExitCode2()
    {
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(["-sln:a.sln", "-rules:r.txt", "-configuration"], new StringWriter(), error);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(CommandLine.Failure));
            Assert.That(error.ToString(), Does.Contain("-configuration requires a name"));
        });
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }
}
