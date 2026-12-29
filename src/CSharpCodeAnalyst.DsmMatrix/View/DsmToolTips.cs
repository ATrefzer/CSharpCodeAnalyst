using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.Resources;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>Content of the tooltip of a cell. The weight is not always visible in the cell itself.</summary>
internal sealed class DsmCellToolTip(DsmElement consumer, DsmElement provider, int weight)
{
    public string Title { get; } = string.Format(Strings.ToolTip_RelationTitle,
        DsmMatrixViewModel.GetDisplayName(consumer), DsmMatrixViewModel.GetDisplayName(provider));

    public string Consumer { get; } = DsmElementToolTip.GetFullName(consumer);
    public string Provider { get; } = DsmElementToolTip.GetFullName(provider);
    public int Weight { get; } = weight;
}

/// <summary>Content of the tooltip of a row or column header.</summary>
internal sealed class DsmElementToolTip(DsmElement element)
{
    public string Title { get; } = string.Format(Strings.ToolTip_ElementTitle, DsmMatrixViewModel.GetDisplayName(element));
    public string Name { get; } = GetFullName(element);
    public string Type { get; } = element.TypeName;

    public static string GetFullName(DsmElement element)
    {
        return element.IsRoot ? Strings.Root : element.FullName;
    }
}
