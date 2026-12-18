using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Shared.Notifications;

public partial class ErrorWarningDialog
{
    internal ErrorWarningDialog(List<string> errors, List<string> warnings)
    {
        InitializeComponent();

        if (errors.Count == 0)
        {
            Tabs.Items.Remove(ErrorTab);
        }
        else
        {
            ErrorTab.Header = $"{Strings.ErrorsAndWarnings_Errors} ({errors.Count:N0})";
            ErrorList.ItemsSource = WrapMessages(errors);
        }

        if (warnings.Count == 0)
        {
            Tabs.Items.Remove(WarningTab);
        }
        else
        {
            WarningTab.Header = $"{Strings.ErrorsAndWarnings_Warnings} ({warnings.Count:N0})";
            WarningList.ItemsSource = WrapMessages(warnings);
        }

        if (Tabs.Items.Count > 0)
        {
            ((TabItem)Tabs.Items[0]).IsSelected = true;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void DiagnosticList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            sender is ListBox { SelectedItem: DiagnosticItem item })
        {
            try
            {
                Clipboard.SetText(item.Message);
            }
            catch (ExternalException)
            {
                // Ignore transient clipboard lock held by another process.
            }

            e.Handled = true;
        }
    }

    private static DiagnosticItem[] WrapMessages(List<string> messages)
    {
        // Give every row reference identity so duplicate diagnostic strings do not collide in
        // Selector / ItemContainerGenerator during selection or container recycling.
        var items = new DiagnosticItem[messages.Count];
        for (var i = 0; i < messages.Count; i++)
        {
            items[i] = new DiagnosticItem(messages[i]);
        }

        return items;
    }

    public static void Show(List<string>? errors, List<string>? warnings, Window? owner = null)
    {
        if (errors == null)
        {
            errors = [];
        }

        if (warnings == null)
        {
            warnings = [];
        }

        if (errors.Count == 0 && warnings.Count == 0)
        {
            // Nothing to show
            return;
        }

        var dialog = new ErrorWarningDialog(errors, warnings);
        if (owner != null)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    internal sealed class DiagnosticItem(string message)
    {
        public string Message => message;
    }
}