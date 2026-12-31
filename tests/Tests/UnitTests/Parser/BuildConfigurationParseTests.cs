using CSharpCodeAnalyst.CodeParser.Parser;
using CSharpCodeAnalyst.CodeParser.Parser.Config;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     The build configuration has to reach both MSBuild evaluations: the Roslyn workspace (which code is
///     compiled) and the XAML lookup (which markup belongs to the project).
/// </summary>
[TestFixture]
public class BuildConfigurationParseTests
{
    [OneTimeSetUp]
    public void FixtureSetup()
    {
        Initializer.InitializeMsBuildLocator();
    }

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "BuildConfigurationTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);

        File.WriteAllText(Path.Combine(_directory, "App.csproj"), """
                                                                  <Project Sdk="Microsoft.NET.Sdk">
                                                                    <PropertyGroup>
                                                                      <TargetFramework>net10.0</TargetFramework>
                                                                    </PropertyGroup>
                                                                    <ItemGroup Condition="'$(Configuration)' != 'Release'">
                                                                      <None Remove="View.xaml" />
                                                                    </ItemGroup>
                                                                  </Project>
                                                                  """);
        File.WriteAllText(Path.Combine(_directory, "Code.cs"), """
                                                               namespace App;

                                                               #if RELEASE
                                                               public class OnlyInRelease { }
                                                               #else
                                                               public class OnlyInDebug { }
                                                               #endif

                                                               public class View { }
                                                               public class Control { }
                                                               """);
        File.WriteAllText(Path.Combine(_directory, "View.xaml"), """
                                                                 <Grid x:Class="App.View"
                                                                       xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                                                       xmlns:local="clr-namespace:App">
                                                                   <local:Control />
                                                                 </Grid>
                                                                 """);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private string _directory = null!;

    [TestCase(null, "OnlyInDebug", false)]
    [TestCase("", "OnlyInDebug", false)]
    [TestCase("Debug", "OnlyInDebug", false)]
    [TestCase("Release", "OnlyInRelease", true)]
    public async Task Parse_UsesTheBuildConfiguration(string? configuration, string expectedType, bool expectXamlReference)
    {
        var parser = new CSharpCodeAnalyst.CodeParser.Parser.Parser(
            new ParserConfig(new ProjectExclusionRegExCollection(), false, buildConfiguration: configuration));

        var graph = (await parser.ParseAsync(Path.Combine(_directory, "App.csproj"))).CodeGraph;

        var conditionalTypes = graph.Nodes.Values.Select(n => n.Name).Where(n => n.StartsWith("OnlyIn")).ToArray();
        var control = graph.Nodes.Values.Single(n => n.Name == "Control");
        var isReferencedFromXaml = graph.Nodes.Values.SelectMany(n => n.Relationships).Any(r => r.TargetId == control.Id);

        Assert.Multiple(() =>
        {
            Assert.That(conditionalTypes, Is.EqualTo(new[] { expectedType }));
            Assert.That(isReferencedFromXaml, Is.EqualTo(expectXamlReference));
        });
    }
}
