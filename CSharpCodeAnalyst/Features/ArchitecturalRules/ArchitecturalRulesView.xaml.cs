using System.Windows;
using System.Windows.Controls;

namespace CSharpCodeAnalyst.Features.ArchitecturalRules;

public partial class ArchitecturalRulesView : UserControl
{
    private ArchitecturalRulesViewModel? _subscribedViewModel;

    public ArchitecturalRulesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel(DataContext as ArchitecturalRulesViewModel);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachViewModel(e.NewValue as ArchitecturalRulesViewModel);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
    }

    private void AttachViewModel(ArchitecturalRulesViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        DetachViewModel();

        if (viewModel is not null)
        {
            _subscribedViewModel = viewModel;
            _subscribedViewModel.ScrollToRuleLineRequested += OnScrollToRuleLineRequested;
        }
    }

    private void DetachViewModel()
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.ScrollToRuleLineRequested -= OnScrollToRuleLineRequested;
            _subscribedViewModel = null;
        }
    }

    private void OnScrollToRuleLineRequested(int oneBasedLineNumber)
    {
        if (oneBasedLineNumber <= 0 || RulesTextBox.LineCount <= 0)
        {
            return;
        }

        var lineIndex = Math.Clamp(oneBasedLineNumber - 1, 0, RulesTextBox.LineCount - 1);
        var charIndex = RulesTextBox.GetCharacterIndexFromLineIndex(lineIndex);
        if (charIndex < 0)
        {
            return;
        }

        var lineLength = RulesTextBox.GetLineLength(lineIndex);
        var trimmedLength = lineLength;
        while (trimmedLength > 0 && RulesTextBox.Text[charIndex + trimmedLength - 1] is '\r' or '\n')
        {
            trimmedLength--;
        }

        RulesTextBox.Focus();
        RulesTextBox.Select(charIndex, Math.Max(0, trimmedLength));
        RulesTextBox.ScrollToLine(lineIndex);
    }
}
