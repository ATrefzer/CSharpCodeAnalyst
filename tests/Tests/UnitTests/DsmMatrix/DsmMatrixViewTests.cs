using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CSharpCodeAnalyst.DsmMatrix.Layout;
using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.View;

namespace CodeParserTests.UnitTests.DsmMatrix;

/// <summary>Scrolling and zooming in the real control, in a window outside of the screen.</summary>
[TestFixture]
[Apartment(ApartmentState.STA)]
public class DsmMatrixViewTests
{
    [SetUp]
    public void SetUp()
    {
        var builder = new DsmModelBuilder();
        var assembly = builder.AddElement("Assembly", "Assembly");
        for (var i = 0; i < 200; i++)
        {
            builder.AddElement($"Type{i}", "Class", assembly);
        }

        _viewModel = new DsmMatrixViewModel(builder.Build());
        _viewModel.ToggleExpanded(_viewModel.Layout.Rows[0].Element, true);
        _view = new DsmMatrixView { DataContext = _viewModel };
        _window = new Window
        {
            Content = _view, Width = 1400, Height = 900, Left = -5000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false
        };
        _window.Show();
        _verticalBar = (ScrollBar)_view.FindName("VerticalBar")!;
        WaitForLayout();
    }

    [TearDown]
    public void TearDown()
    {
        _window.Close();
    }

    private DsmMatrixView _view = null!;
    private DsmMatrixViewModel _viewModel = null!;
    private ScrollBar _verticalBar = null!;
    private Window _window = null!;

    [Test]
    public void Wheel_AtAnyZoom_TheFirstVisibleRowIsComplete()
    {
        // Zoomed in, scrolled there, and back again is how the first row used to end up cut off.
        foreach (var zoomSteps in new[] { 0, 3, 5, -10, -4, 6 })
        {
            Zoom(zoomSteps);
            Wheel(3);
            AssertFirstRowIsComplete();
            Wheel(-1);
            AssertFirstRowIsComplete();
        }
    }

    [Test]
    public void Wheel_ToTheEnd_TheFirstAndTheLastVisibleRowAreComplete()
    {
        Wheel(100);

        AssertFirstRowIsComplete();
        Assert.That(_verticalBar.Value, Is.EqualTo(_verticalBar.Maximum));
        Assert.That(GetVerticalOffset() + _verticalBar.ViewportSize, Is.GreaterThanOrEqualTo(_viewModel.Layout.Size * DsmGeometry.Pitch));
    }

    [Test]
    public void Wheel_EveryNotchScrollsAtLeastOneRow()
    {
        // So few rows are visible that 15 % of them is less than one.
        Zoom(6);
        Assume.That(_verticalBar.ViewportSize * 0.15, Is.LessThan(DsmGeometry.Pitch));

        Wheel(1);

        Assert.That(GetVerticalOffset(), Is.EqualTo(DsmGeometry.Pitch));
    }

    [Test]
    public void Wheel_SmallEventsOfATouchpad_AddUpToOneNotch()
    {
        Wheel(1);
        var notch = GetVerticalOffset();
        Wheel(-1);

        for (var i = 0; i < 8; i++)
        {
            SendWheel(-15);
        }

        Assert.That(GetVerticalOffset(), Is.EqualTo(notch));
    }

    [Test]
    public void Wheel_SeveralNotchesInOneEvent_AllCount()
    {
        Wheel(3);
        var expected = GetVerticalOffset();
        Wheel(-3);

        SendWheel(-3 * Mouse.MouseWheelDeltaForOneLine);

        Assert.That(GetVerticalOffset(), Is.EqualTo(expected));
    }

    [Test]
    public void Headers_AtAnyZoom_LeaveHalfOfTheViewForTheCells()
    {
        var cells = GetSurface("Cells");
        foreach (var zoomSteps in new[] { 10, -40 })
        {
            Zoom(zoomSteps);

            Assert.Multiple(() =>
            {
                Assert.That(cells.ActualWidth, Is.GreaterThan(_view.ActualWidth * 0.4), $"Zoom {_viewModel.Zoom}");
                Assert.That(cells.ActualHeight, Is.GreaterThan(_view.ActualHeight * 0.4), $"Zoom {_viewModel.Zoom}");
            });
        }
    }

    [Test]
    public void RowHeader_WidenedWhileZoomedOut_StillLeavesRoomForTheCells()
    {
        Zoom(-40);
        var column = (ColumnDefinition)_view.FindName("RowHeaderColumn")!;
        column.Width = new GridLength(200);
        ((GridSplitter)_view.FindName("Splitter")!).RaiseEvent(new DragCompletedEventArgs(180, 0, false));

        _viewModel.ShowFullMatrixCommand.Execute(null);
        WaitForLayout();

        Assert.That(GetSurface("Cells").ActualWidth, Is.GreaterThan(_view.ActualWidth * 0.4));
    }

    [Test]
    public void Headers_EndWhereTheCellsEnd()
    {
        var cells = GetSurface("Cells");

        Assert.Multiple(() =>
        {
            Assert.That(_verticalBar.IsVisible, Is.True);
            Assert.That(GetSurface("ColumnHeaders").ActualWidth, Is.EqualTo(cells.ActualWidth));
            Assert.That(GetSurface("RowHeaders").ActualHeight, Is.EqualTo(cells.ActualHeight));
        });
    }

    [Test]
    public void ArrowOfAnExpandedElement_StaysReachableWhileScrolling()
    {
        var assembly = _viewModel.Layout.Rows[0].Element.Parent!;
        Wheel(20);
        var top = GetVerticalOffset();
        Assume.That(top, Is.GreaterThan(0));

        ((DsmRowHeaderSurface)GetSurface("RowHeaders")).Click(new Point(DsmGeometry.CellStart(1) + 5, top + 5), true, false);
        WaitForLayout();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Layout.FindIndex(assembly), Is.EqualTo(0), "collapsed");
            Assert.That(_viewModel.SelectedRow, Is.EqualTo(assembly));
        });

        // Expanding again must not jump back to where the matrix was scrolled before.
        _viewModel.ToggleExpanded(assembly, false);
        WaitForLayout();
        Assert.That(GetVerticalOffset(), Is.EqualTo(0));
    }

    [Test]
    public void DataContext_ReplacedByAnEmptyMatrix_ShowsNothing()
    {
        Wheel(3);

        _view.DataContext = new DsmMatrixViewModel(new DsmModelBuilder().Build());
        WaitForLayout();

        Assert.Multiple(() =>
        {
            Assert.That(GetVerticalOffset(), Is.EqualTo(0));
            Assert.That(_verticalBar.IsVisible, Is.False);
        });
    }

    [Test]
    public void ToolTip_MovesWithTheItem_AndNamesTheRoot()
    {
        var headers = GetSurface("RowHeaders");
        var toolTip = (ToolTip)headers.ToolTip;

        headers.MoveMouse(new Point(DsmGeometry.CellStart(0) + 5, 10));
        toolTip.IsOpen = true;
        WaitForLayout();
        var first = toolTip.PointToScreen(new Point());
        var texts = GetVisibleTexts(toolTip);

        headers.MoveMouse(new Point(200, DsmGeometry.CellStart(3) + 5));
        WaitForLayout();
        var second = toolTip.PointToScreen(new Point());
        var typeTexts = GetVisibleTexts(toolTip);
        toolTip.IsOpen = false;

        Assert.Multiple(() =>
        {
            Assert.That(texts, Does.Contain("Root").And.Not.Contain("Type"), "the root has no type");
            Assert.That(typeTexts, Does.Contain("Assembly.Type3").And.Contain("Class"));
            Assert.That(second, Is.Not.EqualTo(first));
        });
    }

    [TestCase("Cells")]
    [TestCase("RowHeaders")]
    [TestCase("ColumnHeaders")]
    public void ToolTip_OpenedBeforeTheFirstMouseMove_HasContent(string name)
    {
        var surface = GetSurface(name);

        Assert.Multiple(() =>
        {
            Assert.That(surface.PrepareToolTip(new Point(10, 10)), Is.True);
            Assert.That(((ToolTip)surface.ToolTip).Content, Is.Not.Null);
        });
    }

    [Test]
    public void Search_Enter_DoesNotWaitForTheDelayAndScrollsToTheMatch()
    {
        var box = (TextBox)_view.FindName("SearchBox")!;

        box.Text = "Type150";
        Press(box, Key.Enter);

        var index = _viewModel.Layout.FindIndex(_viewModel.SelectedRow)!.Value;
        var cells = GetSurface("Cells");
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedRow!.Name, Is.EqualTo("Type150"));
            Assert.That(index * DsmGeometry.Pitch, Is.InRange(cells.VerticalOffset, cells.VerticalOffset + _verticalBar.ViewportSize - DsmGeometry.Pitch));
            Assert.That(index * DsmGeometry.Pitch, Is.InRange(cells.HorizontalOffset, cells.HorizontalOffset + cells.ActualWidth - DsmGeometry.Pitch));
        });
        AssertFirstRowIsComplete();
    }

    [Test]
    public void Search_EnterOnAVisibleMatch_DoesNotScroll()
    {
        _viewModel.SearchText = "Type3";
        _viewModel.NextMatchCommand.Execute(null);
        WaitForLayout();

        Assert.That(GetVerticalOffset(), Is.EqualTo(0));
    }

    [Test]
    public void RequestSearch_PutsTheCursorIntoTheSearchBox()
    {
        var box = (TextBox)_view.FindName("SearchBox")!;
        box.Text = "Type";

        _viewModel.RequestSearch();
        WaitForLayout();

        Assert.That(FocusManager.GetFocusedElement(_window), Is.EqualTo(box));
        Assert.That(box.SelectedText, Is.EqualTo("Type"), "typing replaces the previous search");
    }

    [Test]
    public async Task Search_EscapeWhileTyping_LeavesNothingBehind()
    {
        var box = (TextBox)_view.FindName("SearchBox")!;

        box.Text = "Type1";
        Press(box, Key.Escape);

        // Longer than the delay of the search box.
        await Task.Delay(500);
        WaitForLayout();
        Assert.Multiple(() =>
        {
            Assert.That(box.Text, Is.Empty);
            Assert.That(_viewModel.Search.Matches, Is.Empty);
        });
    }

    [Test]
    public void DraggingTheThumb_TheFirstVisibleRowIsComplete()
    {
        _verticalBar.Value = 100;

        AssertFirstRowIsComplete();
        Assert.That(GetVerticalOffset(), Is.EqualTo(4 * DsmGeometry.Pitch));
    }

    private void AssertFirstRowIsComplete()
    {
        var rows = GetVerticalOffset() / DsmGeometry.Pitch;
        Assert.That(rows, Is.EqualTo(Math.Round(rows)).Within(1e-6), $"Zoom {_viewModel.Zoom}");
    }

    private double GetVerticalOffset()
    {
        var cells = GetSurface("Cells");
        Assert.That(GetSurface("RowHeaders").VerticalOffset, Is.EqualTo(cells.VerticalOffset));
        return cells.VerticalOffset;
    }

    private DsmSurface GetSurface(string name)
    {
        return (DsmSurface)_view.FindName(name)!;
    }

    private static List<string> GetVisibleTexts(DependencyObject root)
    {
        var result = new List<string>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock { IsVisible: true } text)
            {
                result.Add(text.Text);
            }

            result.AddRange(GetVisibleTexts(child));
        }

        return result;
    }

    private static void Press(UIElement element, Key key)
    {
        var source = PresentationSource.FromVisual(element)!;
        element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        WaitForLayout();
    }

    private void Zoom(int steps)
    {
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            _viewModel.ZoomBy(Math.Sign(steps));
            WaitForLayout();
        }
    }

    /// <summary>Positive scrolls down.</summary>
    private void Wheel(int notches)
    {
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            SendWheel(-Mouse.MouseWheelDeltaForOneLine * Math.Sign(notches));
        }
    }

    private void SendWheel(int delta)
    {
        _view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        WaitForLayout();
    }

    private static void WaitForLayout()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
