using System.Windows.Media;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Features.Graph;

public sealed class CodeElementSubMenuCommand : ICodeElementSubMenuCommand
{
    private readonly Func<CodeElement, IReadOnlyList<ICodeElementContextCommand>> _childrenFactory;
    private readonly Func<CodeElement, bool>? _canHandle;

    public CodeElementSubMenuCommand(
        string label,
        Func<CodeElement, IReadOnlyList<ICodeElementContextCommand>> childrenFactory,
        ImageSource? icon = null,
        Func<CodeElement, bool>? canHandle = null)
    {
        Label = label;
        _childrenFactory = childrenFactory;
        Icon = icon;
        _canHandle = canHandle;
    }

    public bool IsVisible { get; set; } = true;
    public string Label { get; }
    public ImageSource? Icon { get; }
    public bool IsDoubleClickable { get; set; }

    public bool CanHandle(CodeElement item)
    {
        return _canHandle?.Invoke(item) ?? true;
    }

    public void Invoke(CodeElement item)
    {
    }

    public IReadOnlyList<ICodeElementContextCommand> GetChildren(CodeElement item)
    {
        return _childrenFactory(item);
    }
}
