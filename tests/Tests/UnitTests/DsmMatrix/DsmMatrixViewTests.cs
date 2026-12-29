using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
        var cells = (DsmSurface)_view.FindName("Cells")!;
        var rowHeaders = (DsmSurface)_view.FindName("RowHeaders")!;
        Assert.That(rowHeaders.VerticalOffset, Is.EqualTo(cells.VerticalOffset));
        return cells.VerticalOffset;
    }

    private void Zoom(int steps)
    {
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            _viewModel.ZoomBy(steps);
            WaitForLayout();
        }
    }

    /// <summary>Positive scrolls down.</summary>
    private void Wheel(int notches)
    {
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            _view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120 * Math.Sign(notches)) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        }

        WaitForLayout();
    }

    private static void WaitForLayout()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
