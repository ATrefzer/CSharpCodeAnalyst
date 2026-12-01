namespace CSharpCodeAnalyst.Importers.Clangd;

/// <summary>
///     How the converter decides which namespace an element sits in. C++ code often uses one flat
///     namespace (or none at all) and expresses its structure through directories instead.
/// </summary>
public enum ClangdHierarchyMode
{
    /// <summary>The C++ namespaces declared in the code (<c>Scope</c> in clangd's YAML).</summary>
    Declared,

    /// <summary>
    ///     The directory path of each element's source file, relative to the configured source root
    ///     prefix. The file name is not part of the hierarchy, so a header and its implementation land
    ///     in the same namespace; nested types and members stay below their enclosing type.
    /// </summary>
    Directories
}
