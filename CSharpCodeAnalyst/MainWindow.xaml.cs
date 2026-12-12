using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Controls.Ribbon;
using System.Windows.Input;
using System.Windows.Threading;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.CodeGraph.Contracts;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Features.ArchitecturalRules;
using CSharpCodeAnalyst.Features.FeatureMap;
using CSharpCodeAnalyst.Features.Graph;
using CSharpCodeAnalyst.Shared.Contracts;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Tabs;
using CSharpCodeAnalyst.Shared.UI;

namespace CSharpCodeAnalyst;

public partial class MainWindow
{
    public const double TreeMinWidthCollapsed = 24;
    public const double TreeMinWidthExpanded = 400;
    public const double InfoMinWidthCollapsed = 24;
    public const double InfoMinWidthExpanded = 220;
    private const double InfoDefaultWidthExpanded = 280;
    private double _lastRightPanelWidth = InfoDefaultWidthExpanded;
    private bool _hasUsedCodeExplorerRibbonTab;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        LeftExpander.Expanded += LeftExpander_Expanded;
        RightExpander.Expanded += RightExpander_Expanded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Set a fixed width for the side columns on first load to prevent jumping
        EnsureLeftColumnWidth();
        if (RightExpander.IsExpanded)
        {
            EnsureRightColumnWidth();
        }

        if (DataContext is MainViewModel mainVm)
        {
            InitializeDynamicTabs(mainVm);
            mainVm.PropertyChanged += MainViewModel_PropertyChanged;
        }
    }

    private void MainRibbon_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(MainRibbon.SelectedItem, CodeExplorerRibbonTab))
        {
            _hasUsedCodeExplorerRibbonTab = true;
        }
    }

    private void MainViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel mainVm)
        {
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.IsCodeExplorerTabSelected) &&
            mainVm.IsCodeExplorerTabSelected &&
            _hasUsedCodeExplorerRibbonTab)
        {
            ActivateContextualRibbonTab(CodeExplorerRibbonTab, () => mainVm.IsCodeExplorerTabSelected);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsArchitecturalRulesTabSelected) &&
                 mainVm.IsArchitecturalRulesTabSelected)
        {
            // Architectural Rules has no inline toolbar, so its contextual tab activates immediately.
            ActivateContextualRibbonTab(ArchitecturalRulesRibbonTab, () => mainVm.IsArchitecturalRulesTabSelected);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDsmTabSelected) &&
                 mainVm.IsDsmTabSelected)
        {
            // DSM has no inline toolbar, so its contextual tab activates immediately.
            ActivateContextualRibbonTab(DsmRibbonTab, () => mainVm.IsDsmTabSelected);
        }
    }

    private void ActivateContextualRibbonTab(RibbonTab tab, Func<bool> isStillSelected)
    {
        // Activate the contextual tab once the Visibility binding has unhidden it.
        Dispatcher.BeginInvoke(() =>
        {
            if (isStillSelected() && tab.Visibility == Visibility.Visible)
            {
                MainRibbon.SelectedItem = tab;
            }
        }, DispatcherPriority.Input);
    }

    private void WorkingArea_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Ignore SelectionChanged events bubbling up from DataGrids or ComboBoxes inside tabs.
        if (!ReferenceEquals(e.OriginalSource, WorkingArea))
        {
            return;
        }

        if (DataContext is MainViewModel mainVm)
        {
            mainVm.ActiveDynamicTab = GetDynamicTabViewModel(WorkingArea.SelectedItem);
        }
    }

    private static ITabViewModel? GetDynamicTabViewModel(object? selectedItem)
    {
        return selectedItem is TabItem tabItem
            ? tabItem.Tag as ITabViewModel ?? tabItem.Content as ITabViewModel
            : null;
    }

    /// <summary>
    ///     Projects MainViewModel.DynamicTabs onto WorkingArea: the fixed tabs stay hand-written in
    ///     XAML, every dynamic tab gets its own TabItem added/removed here as the collection changes.
    /// </summary>
    private void InitializeDynamicTabs(MainViewModel mainVm)
    {
        var headerTemplate = (DataTemplate)Resources["DynamicTabHeaderTemplate"];
        var tabularContentTemplate = (DataTemplate)Resources["DynamicTabContentTemplate"];
        var hierarchicalContentTemplate = (DataTemplate)Resources["DynamicHierarchicalTabContentTemplate"];
        var dsmContentTemplate = (DataTemplate)Resources["DynamicDsmTabContentTemplate"];
        var architecturalRulesContentTemplate = (DataTemplate)Resources["DynamicArchitecturalRulesTabContentTemplate"];

        mainVm.DynamicTabs.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                foreach (ITabViewModel tab in e.NewItems!)
                {
                    if (tab is FeatureMapTabViewModel featureMapTab)
                    {
                        // Host the UserControl directly as TabItem.Content (not via DataTemplate)
                        // so WPF preserves the WebView2 instance and JS state across tab switches.
                        WorkingArea.Items.Add(new TabItem
                        {
                            Header = tab,
                            Content = new FeatureMapView(featureMapTab),
                            Tag = tab,
                            HeaderTemplate = headerTemplate
                        });
                        continue;
                    }

                    var contentTemplate = tab switch
                    {
                        HierarchicalTabViewModel => hierarchicalContentTemplate,
                        DsmTabViewModel => dsmContentTemplate,
                        ArchitecturalRulesViewModel => architecturalRulesContentTemplate,
                        _ => tabularContentTemplate
                    };
                    WorkingArea.Items.Add(new TabItem
                    {
                        Header = tab,
                        Content = tab,
                        HeaderTemplate = headerTemplate,
                        ContentTemplate = contentTemplate
                    });
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (ITabViewModel tab in e.OldItems!)
                {
                    var tabItem = FindDynamicTabItem(tab);
                    if (tabItem is not null)
                    {
                        DisposeDynamicTabContent(tabItem);
                        WorkingArea.Items.Remove(tabItem);
                    }
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                // Clear() does not populate OldItems, so remove every dynamic TabItem still present.
                foreach (var tabItem in WorkingArea.Items.OfType<TabItem>()
                             .Where(ti => ti.Content is ITabViewModel || ti.Tag is ITabViewModel).ToList())
                {
                    DisposeDynamicTabContent(tabItem);
                    WorkingArea.Items.Remove(tabItem);
                }
            }
        };

        mainVm.DynamicTabActivated += tab =>
        {
            var tabItem = FindDynamicTabItem(tab);
            WorkingArea.SelectedItem = tabItem;
            if (ReferenceEquals(tab, mainVm.ArchitecturalRules) && mainVm.IsArchitecturalRulesTabSelected)
            {
                ActivateContextualRibbonTab(ArchitecturalRulesRibbonTab, () => mainVm.IsArchitecturalRulesTabSelected);
            }
            else if (tab is DsmTabViewModel && mainVm.IsDsmTabSelected)
            {
                ActivateContextualRibbonTab(DsmRibbonTab, () => mainVm.IsDsmTabSelected);
            }
        };
    }

    private TabItem? FindDynamicTabItem(ITabViewModel tab)
    {
        return WorkingArea.Items.OfType<TabItem>()
            .FirstOrDefault(ti => ReferenceEquals(ti.Content, tab) || ReferenceEquals(ti.Tag, tab));
    }

    private static void DisposeDynamicTabContent(TabItem tabItem)
    {
        if (tabItem.Content is FeatureMapView featureMapView)
        {
            featureMapView.DisposeWebView();
        }
    }

    private void EnsureLeftColumnWidth()
    {
        // Use Dispatcher to ensure this runs after all layout updates
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // Always ensure we have a fixed width to prevent jumping
            if (SplitterColumn.Width.IsAuto || SplitterColumn.Width.Value < TreeMinWidthExpanded)
            {
                SplitterColumn.Width = new GridLength(TreeMinWidthExpanded);
            }
        }), DispatcherPriority.Loaded);
    }



    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void LeftExpander_Collapsed(object sender, RoutedEventArgs e)
    {
        // When collapsed, set to auto but ensure it gets fixed when expanded again
        SplitterColumn.Width = GridLength.Auto;
    }

    private void LeftExpander_Expanded(object sender, RoutedEventArgs e)
    {
        // When expanded, ensure we have a proper fixed width to prevent jumping
        EnsureLeftColumnWidth();
    }

    private void EnsureRightColumnWidth()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (RightExpander.IsExpanded &&
                (RightSplitterColumn.Width.IsAuto || RightSplitterColumn.Width.Value < InfoMinWidthExpanded))
            {
                RightSplitterColumn.Width = new GridLength(Math.Max(_lastRightPanelWidth, InfoMinWidthExpanded));
            }
        }), DispatcherPriority.Loaded);
    }

    private void RightExpander_Collapsed(object sender, RoutedEventArgs e)
    {
        if (RightSplitterColumn.ActualWidth >= InfoMinWidthExpanded)
        {
            _lastRightPanelWidth = RightSplitterColumn.ActualWidth;
        }

        RightSplitterColumn.Width = GridLength.Auto;
    }

    private void RightExpander_Expanded(object sender, RoutedEventArgs e)
    {
        EnsureRightColumnWidth();
    }

    private void GridSplitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var expander = LeftExpander;

        // Calculate the new width
        var newWidth = SplitterColumn.ActualWidth + e.HorizontalChange;

        // Set a minimum width (adjust as needed)
        var minWidth = expander.IsExpanded ? TreeMinWidthExpanded : TreeMinWidthCollapsed;

        if (newWidth < minWidth)
        {
            e.Handled = true;
            SplitterColumn.Width = new GridLength(minWidth);
        }
        else
        {
            SplitterColumn.Width = new GridLength(newWidth);
        }
    }

    private void RightGridSplitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var expander = RightExpander;
        var minWidth = expander.IsExpanded ? InfoMinWidthExpanded : InfoMinWidthCollapsed;
        var maxWidth = Math.Max(minWidth, SplitterGrid.ActualWidth - SplitterColumn.ActualWidth - 260);
        var newWidth = RightSplitterColumn.ActualWidth - e.HorizontalChange;

        if (newWidth < minWidth)
        {
            e.Handled = true;
            newWidth = minWidth;
        }
        else if (newWidth > maxWidth)
        {
            e.Handled = true;
            newWidth = maxWidth;
        }

        _lastRightPanelWidth = newWidth;
        RightSplitterColumn.Width = new GridLength(newWidth);
    }

    public void HandleLocateInTreeRequest(LocateInTreeRequest request)
    {
        CodeStructureTab.SelectedIndex = TabIndices.Left.TreeView;
        TreeControl.HandleLocateInTreeRequest(request);
    }

    private void RootWindow_Closing(object sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel mainVm)
        {
            e.Cancel = !mainVm.OnClosing();
        }
    }

    public void Initialize(GraphViewState graphViewState, IPublisher publisher, ISubscriber subscriber, AppSettings settings, IUserNotification userNotification, ICodeGraphExplorer? explorer = null)
    {
        // The web view observes the shared model directly and listens on the bus for
        // render-only commands (Layout / Refit / Export). The graph search box (bound to
        // MainViewModel.GraphSearchViewModel) lives in the web tab's tool bar.
        WebGraphView.Initialize(graphViewState, publisher, subscriber, settings, userNotification, explorer);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Tear down the WebView2 controls (and their browser processes) cleanly on shutdown.
        foreach (var tabItem in WorkingArea.Items.OfType<TabItem>())
        {
            DisposeDynamicTabContent(tabItem);
        }

        WebGraphView?.WebView?.Dispose();
        base.OnClosing(e);
    }

    private void WebSearchBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Focus the box (and select its text) when the search row slides open.
        if (sender is TextBox { IsVisible: true } box)
        {
            box.Dispatcher.BeginInvoke(() =>
            {
                box.Focus();
                box.SelectAll();
            });
        }
    }

    private void WebSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Esc closes the search row (the view model clears the search on hide).
        if (e.Key == Key.Escape && sender is FrameworkElement { DataContext: GraphSearchViewModel vm })
        {
            vm.IsSearchVisible = false;
            e.Handled = true;
        }
    }
}