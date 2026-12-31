namespace CSharpCodeAnalyst.CodeParser.Parser;

/// <summary>
///     The global MSBuild properties a project is evaluated with. Shared by the Roslyn workspace and the
///     XAML file lookup, so that both see the same project.
/// </summary>
internal static class MsBuildProperties
{
    /// <param name="buildConfiguration">For example "Release". Null keeps MSBuild's own default.</param>
    public static Dictionary<string, string> Create(string? buildConfiguration)
    {
        var properties = new Dictionary<string, string>();

        if (!OperatingSystem.IsWindows())
        {
            // Without it net*-windows projects fail with NETSDK1100.
            properties["EnableWindowsTargeting"] = "true";
        }

        if (buildConfiguration is not null)
        {
            properties["Configuration"] = buildConfiguration;
        }

        return properties;
    }
}
