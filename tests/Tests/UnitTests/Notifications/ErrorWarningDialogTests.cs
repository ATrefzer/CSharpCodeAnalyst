using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CSharpCodeAnalyst.Shared.Notifications;

namespace CodeParserTests.UnitTests.Notifications;

[TestFixture]
[Apartment(ApartmentState.STA)]
public class ErrorWarningDialogTests
{
    [Test]
    public void HugeDiagnosticLists_KeepAllItemsAndVirtualizeVisualContainers()
    {
        const int itemCount = 50_000;
        var errors = Enumerable.Range(0, itemCount)
            .Select(i => $"Project 'BigApp' may have an incomplete graph: File{i}.cs(10,5): error CS0168: Variable declared but never used.")
            .ToList();
        var warnings = Enumerable.Range(0, itemCount)
            .Select(i => $"Workspace warning #{i}: Repeated diagnostic message with wrapping text.")
            .ToList();

        var sw = Stopwatch.StartNew();
        var dialog = CreateOffscreenDialog(errors, warnings);
        try
        {
            dialog.Show();
            dialog.UpdateLayout();

            var errorPanel = FindVisualChild<VirtualizingStackPanel>(dialog.ErrorList);
            Assert.That(errorPanel, Is.Not.Null, "ErrorList must use a VirtualizingStackPanel.");

            var realizedErrors = VisualTreeHelper.GetChildrenCount(errorPanel!);

            // Switch to the warning tab and verify it also virtualizes without realizing all 50,000 rows.
            dialog.WarningTab.IsSelected = true;
            dialog.UpdateLayout();

            var warningPanel = FindVisualChild<VirtualizingStackPanel>(dialog.WarningList);
            Assert.That(warningPanel, Is.Not.Null, "WarningList must use a VirtualizingStackPanel.");

            var realizedWarnings = VisualTreeHelper.GetChildrenCount(warningPanel!);
            sw.Stop();

            Assert.Multiple(() =>
            {
                Assert.That(dialog.ErrorList.Items.Count, Is.EqualTo(itemCount));
                Assert.That(dialog.WarningList.Items.Count, Is.EqualTo(itemCount));
                Assert.That(realizedErrors, Is.GreaterThan(0).And.LessThan(150));
                Assert.That(realizedWarnings, Is.GreaterThan(0).And.LessThan(150));
                Assert.That(dialog.ErrorList.ItemContainerGenerator.ContainerFromIndex(itemCount - 1), Is.Null);
                Assert.That(dialog.WarningList.ItemContainerGenerator.ContainerFromIndex(itemCount - 1), Is.Null);
                Assert.That(dialog.ErrorTab.Header?.ToString(), Does.Contain(itemCount.ToString("N0")));
                Assert.That(dialog.WarningTab.Header?.ToString(), Does.Contain(itemCount.ToString("N0")));
                Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
            });
        }
        finally
        {
            dialog.Close();
        }
    }

    [Test]
    public void DuplicateMessages_ReceiveDistinctItemsSoSelectionDoesNotCollide()
    {
        var duplicates = Enumerable.Repeat("Duplicate compiler diagnostic", 500).ToList();
        var dialog = CreateOffscreenDialog(duplicates, []);
        try
        {
            dialog.Show();
            dialog.UpdateLayout();

            Assert.Multiple(() =>
            {
                Assert.That(dialog.Tabs.Items.Count, Is.EqualTo(1));
                Assert.That(dialog.Tabs.Items[0], Is.SameAs(dialog.ErrorTab));
                Assert.That(dialog.ErrorList.Items.Count, Is.EqualTo(500));
                Assert.That(dialog.ErrorList.Items[0], Is.Not.SameAs(dialog.ErrorList.Items[499]));
            });

            dialog.ErrorList.SelectedIndex = 499;
            Assert.That(dialog.ErrorList.SelectedIndex, Is.EqualTo(499));
        }
        finally
        {
            dialog.Close();
        }
    }

    [Test]
    public void WarningsOnly_HidesErrorTabAndSelectsWarningTab()
    {
        var dialog = CreateOffscreenDialog([], ["Only warning"]);
        try
        {
            dialog.Show();
            dialog.UpdateLayout();

            Assert.Multiple(() =>
            {
                Assert.That(dialog.Tabs.Items.Count, Is.EqualTo(1));
                Assert.That(dialog.Tabs.Items[0], Is.SameAs(dialog.WarningTab));
                Assert.That(dialog.WarningTab.IsSelected, Is.True);
                Assert.That(dialog.WarningList.Items.Count, Is.EqualTo(1));
            });
        }
        finally
        {
            dialog.Close();
        }
    }

    private static ErrorWarningDialog CreateOffscreenDialog(List<string> errors, List<string> warnings)
    {
        return new ErrorWarningDialog(errors, warnings)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10_000,
            Top = -10_000,
            ShowInTaskbar = false,
            ShowActivated = false
        };
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }
}
