namespace CSharpCodeAnalyst.CodeGraph.Queries;

/// <summary>
///     Provides the ordered catalog of <see cref="ICodeGraphQuery" /> definitions available to search UIs
///     and tooling. Additional queries (custom presets or DSL-compiled queries) can be appended without
///     changing consumers.
/// </summary>
public static class CodeGraphQueryRegistry
{
    public static IReadOnlyList<ICodeGraphQuery> CreateDefaultQueries()
    {
        return
        [
            new AllElementsQuery(),
            new EntryPointsQuery(),
            new ApiEndpointsQuery(),
            new KeyAbstractionsQuery(),
            new MostCentralTypesQuery(),
            new HighestBlastRadiusQuery(),
            new HighFanInTypesQuery(),
            new HighFanOutTypesQuery(),
            new LargestTypesQuery(),
            new ComplexMethodsQuery()
        ];
    }
}
