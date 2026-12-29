using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.View;
using CSharpCodeAnalyst.Features.DsmMatrix;
using DsmSuite.DsmViewer.View.Matrix;
using DsmSuite.DsmViewer.View.UserControls;
using OldMain = DsmSuite.DsmViewer.ViewModel.Main.MainViewModel;

namespace CodeParserTests.UnitTests.DsmMatrix;

/// <summary>Temporary: renders the old and the new matrix to images. Goes away together with DsmSuite.</summary>
[TestFixture, Explicit, Apartment(ApartmentState.STA)]
public class TemporaryRenderTests
{
    private static readonly string Out = Environment.GetEnvironmentVariable("DSM_OUT")!;

    private static async Task<CodeGraph> LoadGraph()
    {
        var cache = Path.Combine(Out, "graph.txt");
        if (!File.Exists(cache))
        {
            CSharpCodeAnalyst.CodeParser.Parser.Initializer.InitializeMsBuildLocator();
            var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
            var parser = new CSharpCodeAnalyst.CodeParser.Parser.Parser(new CSharpCodeAnalyst.CodeParser.Parser.Config.ParserConfig(new CSharpCodeAnalyst.CodeParser.Parser.Config.ProjectExclusionRegExCollection(), false));
            CodeGraphSerializer.SerializeToFile((await parser.ParseAsync(Path.Combine(root, "src/CSharpCodeAnalyst/CSharpCodeAnalyst.csproj"))).CodeGraph, cache);
        }

        return CodeGraphSerializer.DeserializeFromFile(cache);
    }

    private static void Pump()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static Window Show(FrameworkElement content)
    {
        var window = new Window { Content = content, Width = 1400, Height = 900, Left = -5000, Top = 0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        Pump();
        return window;
    }

    private static void Save(Window window, string name)
    {
        Pump();
        var sw = Stopwatch.StartNew();
        var bitmap = new RenderTargetBitmap(1400, 900, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)window.Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Out, name + ".png"));
        encoder.Save(file);
    }

    private static double Time(Action action)
    {
        Pump();
        var sw = Stopwatch.StartNew();
        action();
        Pump();
        return sw.Elapsed.TotalMilliseconds;
    }

    [Test]
    public void Render()
    {
        var graph = LoadGraph().GetAwaiter().GetResult();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var uri in new[] { "Themes/LightTheme", "Converters", "Icons", "ControlTemplates", "Style" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/DsmSuite.DsmViewer.View;component/Resources/{uri}.xaml") });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CSharpCodeAnalyst;component/Features/DsmMatrix/DsmMatrixTheme.xaml") });

        var old = DsmMatrixFactory.Create(graph);
        var vm = new DsmMatrixViewModel(CodeGraphDsmBuilder.Build(graph));

        var grid = new Grid { RowDefinitions = { new RowDefinition(), new RowDefinition { Height = new GridLength(16) } } };
        grid.Children.Add(new MatrixView());
        var legend = new LegendView();
        Grid.SetRow(legend, 1);
        grid.Children.Add(legend);
        grid.DataContext = old;
        var oldWindow = Show(grid);
        var newWindow = Show(new DsmMatrixView { DataContext = vm });

        void Both(string name) { Save(oldWindow, name + "-old"); Save(newWindow, name + "-new"); }

        void Toggle(string fullName, bool recursive)
        {
            var element = vm.Layout.Headers.First(h => h.Element.FullName == fullName).Element;
            var m = old.ActiveMatrix;
            m.HoverTreeItem(Find(m.ElementViewModelTree, element.Order));
            var o = Time(() => m.ToggleElementExpandedCommand.Execute(recursive));
            var n = Time(() => vm.ToggleExpanded(element, recursive));
            TestContext.Out.WriteLine($"toggle {fullName}: old {o:0} ms, new {n:0} ms, size {vm.Layout.Size}");
        }

        static DsmSuite.DsmViewer.ViewModel.Matrix.ElementTreeItemViewModel Find(IEnumerable<DsmSuite.DsmViewer.ViewModel.Matrix.ElementTreeItemViewModel> items, int order)
        {
            foreach (var i in items) { if (i.Order == order) return i; if (Find(i.Children, order) is { } f) return f; }
            return null!;
        }

        void ZoomTo(int steps)
        {
            for (var i = 0; i < Math.Abs(steps); i++)
            {
                var o = Time(() => old.ActiveMatrix.ZoomLevel = Math.Clamp(old.ActiveMatrix.ZoomLevel * (steps > 0 ? 1.15 : 1 / 1.15), 0.04, 4));
                var n = Time(() => vm.ZoomBy(steps));
                if (i == 0 || i == Math.Abs(steps) - 1) TestContext.Out.WriteLine($"zoom to {vm.Zoom:0.00}: old {o:0} ms, new {n:0} ms");
            }
        }

        Both("1-start");
        Toggle("CSharpCodeAnalyst.CodeGraph", false);
        while (!vm.Layout.Rows.Any(r => r.Element.Name == "Graph")) Toggle(vm.Layout.FindHeader(vm.Layout.Headers.First(h => h.Element.FullName == "CSharpCodeAnalyst.CodeGraph").Element.Children.First(c => c.Children.Count > 0))!.Element.FullName, false);
        var row = vm.Layout.FindIndex(vm.Layout.Rows.First(r => r.Element.Name == "Graph").Element)!.Value;
        old.ActiveMatrix.SelectRow(row);
        vm.Select(vm.Layout.Rows[row].Element, null);
        old.ActiveMatrix.HoverCell(3, 5);
        vm.Hover(3, 5);
        Both("2-selected-row");
        old.ActiveMatrix.ColumnNamesVisible = false;
        vm.ColumnNamesVisible = false;
        old.ActiveMatrix.SelectCell(row, 2);
        vm.Select(vm.Layout.Rows[row].Element, vm.Layout.Rows[2].Element);
        Both("3-compact-cell");
        old.ActiveMatrix.ColumnNamesVisible = true;
        vm.ColumnNamesVisible = true;
        Toggle("CSharpCodeAnalyst", true);
        ZoomTo(-5);
        Both("4-zoomed-out-050");
        ZoomTo(-18);
        Both("5-zoomed-out-004");
        ZoomTo(30);
        Both("6-zoomed-in");

        var bars = Descendants(newWindow).OfType<System.Windows.Controls.Primitives.ScrollBar>().Where(b => b.Name.Length > 0).ToList();
        var oldScroll = Descendants(oldWindow).OfType<ScrollViewer>().First(s => s.Name == "ScrolledCellsView");
        ZoomTo(-7);
        TestContext.Out.WriteLine($"scroll: old {Time(() => { oldScroll.ScrollToVerticalOffset(700); oldScroll.ScrollToHorizontalOffset(500); }):0} ms, new {Time(() => { foreach (var b in bars) b.Value = b.Orientation == Orientation.Vertical ? 700 : 500; }):0} ms");
        Both("7-scrolled");
        TestContext.Out.WriteLine($"hover: old {Time(() => old.ActiveMatrix.HoverCell(40, 40)):0.0} ms, new {Time(() => vm.Hover(40, 40)):0.0} ms");

        oldWindow.Close();
        newWindow.Close();
    }

    [Test]
    public void WriteProject()
    {
        var data = new CSharpCodeAnalyst.Persistence.Dto.ProjectData();
        data.SetCodeGraph(LoadGraph().GetAwaiter().GetResult());
        var result = new CSharpCodeAnalyst.Persistence.Json.JsonProjectStorage().SaveToFile(data, Path.Combine(Out, "project.json"));
        Assert.That(result.IsSuccess, Is.True);
    }

    [Test]
    public void ToolTips()
    {
        var builder = new DsmModelBuilder();
        var a = builder.AddElement("A", "Class");
        var b = builder.AddElement("B", "Class");
        builder.AddDependency(a, b);
        var view = new DsmMatrixView { DataContext = new DsmMatrixViewModel(builder.Build()) };
        var window = Show(view);
        foreach (System.Collections.DictionaryEntry entry in view.Resources)
        {
            if (entry.Value is not DataTemplate template) continue;
            var type = (Type)((DataTemplateKey)entry.Key).DataType;
            var content = type.Name.Contains("Cell") ? Activator.CreateInstance(type, a, b, 1) : Activator.CreateInstance(type, a);
            var tip = new ToolTip { Content = content, PlacementTarget = (UIElement)view.Content, IsOpen = true };
            Pump();
            TestContext.Out.WriteLine($"{type.Name}: {tip.ActualWidth}x{tip.ActualHeight}, {string.Join(" / ", Descendants(tip).OfType<TextBlock>().Select(t => t.Text))}");
            tip.IsOpen = false;
        }

        window.Close();
    }

    [Test]
    public void RenderLoad()
    {
        var random = new Random(1);
        var builder = new DsmModelBuilder();
        var parent = builder.AddElement("Asm", "Assembly");
        var types = Enumerable.Range(0, 3000).Select(i => builder.AddElement($"SomeTypeName{i}", "Class", parent)).ToList();
        foreach (var t in types) for (var k = 0; k < 8; k++) builder.AddDependency(t, types[random.Next(3000)]);
        var vm = new DsmMatrixViewModel(builder.Build());
        var window = Show(new DsmMatrixView { DataContext = vm });
        TestContext.Out.WriteLine($"expand {Time(() => vm.ToggleExpanded(vm.Layout.Rows[0].Element, true)):0} ms, size {vm.Layout.Size}");
        while (vm.Zoom > 0.04) TestContext.Out.WriteLine($"zoom {vm.Zoom:0.00}: {Time(() => vm.ZoomBy(-1)):0} ms");
        var bar = Descendants(window).OfType<System.Windows.Controls.Primitives.ScrollBar>().First(b => b.Name == "VerticalBar");
        for (var i = 0; i < 4; i++) TestContext.Out.WriteLine($"scroll {Time(() => bar.Value += 2000):0} ms");
        for (var i = 0; i < 4; i++) TestContext.Out.WriteLine($"hover {Time(() => vm.Hover(i * 100, i * 50)):0.0} ms");
        Save(window, "8-load-new");
        window.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
