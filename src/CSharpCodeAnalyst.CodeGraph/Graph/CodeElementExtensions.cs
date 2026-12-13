namespace CSharpCodeAnalyst.CodeGraph.Graph;

public static class CodeElementExtensions
{
    /// <summary>
    ///     Whether the element is a type declaration (class, interface, struct, record, enum or
    ///     delegate) as opposed to a member (method, field, ...) or a container (namespace,
    ///     assembly). Shared definition so every analysis and UI feature agrees on what "a type" is.
    /// </summary>
    public static bool IsType(this CodeElement element)
    {
        return element.ElementType.IsType();
    }

    /// <inheritdoc cref="IsType(CodeElement)" />
    public static bool IsType(this CodeElementType elementType)
    {
        return elementType is CodeElementType.Class or
            CodeElementType.Interface or
            CodeElementType.Struct or
            CodeElementType.Record or
            CodeElementType.Enum or
            CodeElementType.Delegate;
    }

    /// <summary>
    ///     The type that contains the element; a type maps to itself. Null when the element sits above
    ///     the type level (namespace, assembly) or is null itself.
    /// </summary>
    public static CodeElement? ContainingTypeOrSelf(this CodeElement? element)
    {
        var current = element;
        while (current is not null && !current.IsType())
        {
            current = current.Parent;
        }

        return current;
    }

    public static CodeElement? AssemblyOf(this CodeElement element)
    {
        var current = element;
        while (current != null)
        {
            if (current.ElementType == CodeElementType.Assembly)
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }
}