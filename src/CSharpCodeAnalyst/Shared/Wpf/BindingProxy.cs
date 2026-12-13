using System.Windows;

namespace CSharpCodeAnalyst.Shared.Wpf;

/// <summary>
///     Freezable proxy that forwards a <see cref="FrameworkElement.DataContext" /> to objects
///     outside the visual tree, such as <see cref="System.Windows.Controls.DataGridColumn" />.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data),
        typeof(object),
        typeof(BindingProxy),
        new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore()
    {
        return new BindingProxy();
    }
}
