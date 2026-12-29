using System.ComponentModel;
using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.View;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class DsmMatrixViewModelTests
{
    [SetUp]
    public void SetUp()
    {
        var builder = new DsmModelBuilder();
        _app = builder.AddElement("App", "Assembly");
        _ns = builder.AddElement("Ns", "Namespace", _app);
        _a = builder.AddElement("A", "Class", _ns);
        _b = builder.AddElement("B", "Class", _ns);
        _lib = builder.AddElement("Lib", "Assembly");
        _x = builder.AddElement("X", "Class", _lib);
        _other = builder.AddElement("Other", "Assembly");
        builder.AddDependency(_a, _x);
        builder.AddDependency(_a, _b);
        builder.AddDependency(_b, _a);
        _viewModel = new DsmMatrixViewModel(builder.Build());
    }

    private DsmElement _app = null!;
    private DsmElement _ns = null!;
    private DsmElement _a = null!;
    private DsmElement _b = null!;
    private DsmElement _lib = null!;
    private DsmElement _x = null!;
    private DsmElement _other = null!;
    private DsmMatrixViewModel _viewModel = null!;

    private IEnumerable<DsmElement> Rows
    {
        get => _viewModel.Layout.Rows.Select(row => row.Element);
    }

    [Test]
    public void Start_ShowsTheFirstLevel()
    {
        Assert.That(Rows, Is.EqualTo(new[] { _app, _lib, _other }));
    }

    [Test]
    public void ToggleExpanded_OpensOneLevelOrAll()
    {
        _viewModel.ToggleExpanded(_app, false);
        Assert.That(Rows, Is.EqualTo(new[] { _ns, _lib, _other }));

        _viewModel.ToggleExpanded(_app, false);
        _viewModel.ToggleExpanded(_app, true);
        Assert.That(Rows, Is.EqualTo(new[] { _a, _b, _lib, _other }));

        _viewModel.ToggleExpanded(_app, true);
        _viewModel.ToggleExpanded(_app, false);
        Assert.That(Rows, Is.EqualTo(new[] { _ns, _lib, _other }), "the recursive collapse closed Ns as well");
    }

    [Test]
    public void ToggleExpanded_KeepsTheSelectionAsLongAsItIsVisible()
    {
        _viewModel.ToggleExpanded(_app, false);
        _viewModel.Select(_ns, _lib);

        _viewModel.ToggleExpanded(_ns, false);
        Assert.That((_viewModel.SelectedRow, _viewModel.SelectedColumn), Is.EqualTo((_ns, _lib)), "now a strip, but still there");

        _viewModel.ToggleExpanded(_app, false);
        Assert.That((_viewModel.SelectedRow, _viewModel.SelectedColumn), Is.EqualTo(((DsmElement?)null, _lib)));
    }

    [Test]
    public void RelationToSelectedRow_DistinguishesBothDirections()
    {
        _viewModel.ToggleExpanded(_app, true);
        _viewModel.Select(_a, null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.GetRelationToSelectedRow(_b), Is.EqualTo(DsmRelation.Consumer | DsmRelation.Provider));
            Assert.That(_viewModel.GetRelationToSelectedRow(_lib), Is.EqualTo(DsmRelation.Provider));
            Assert.That(_viewModel.GetRelationToSelectedRow(_other), Is.EqualTo(DsmRelation.None));
        });

        _viewModel.Select(_lib, null);
        Assert.That(_viewModel.GetRelationToSelectedRow(_a), Is.EqualTo(DsmRelation.Consumer));

        _viewModel.Select(null, _lib);
        Assert.That(_viewModel.GetRelationToSelectedRow(_a), Is.EqualTo(DsmRelation.None), "a column does not light up the rows");
    }

    [Test]
    public void SelectionText_NamesOnlyWhatIsSelected()
    {
        Assert.That(_viewModel.SelectionText, Is.Empty);

        _viewModel.Select(_lib, null);
        Assert.That(_viewModel.SelectionText, Is.EqualTo("Lib"));

        _viewModel.Select(null, _app);
        Assert.That(_viewModel.SelectionText, Is.EqualTo("App"));

        _viewModel.Select(_lib, _app);
        Assert.That(_viewModel.SelectionText, Is.EqualTo("App → Lib"), "consumer first, like in the tooltip");
    }

    [Test]
    public void FocusOnCell_ReducesToTheCellAndBack()
    {
        Assert.That(_viewModel.FocusOnCellCommand.CanExecute(null), Is.False);

        _viewModel.ZoomBy(-1);
        _viewModel.Select(_lib, _app);
        _viewModel.FocusOnCellCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(Rows, Is.EqualTo(new[] { _app, _lib }));
            Assert.That(_viewModel.Zoom, Is.EqualTo(1.0));
            Assert.That(_lib.Order, Is.EqualTo(5), "the numbers stay the same");
        });

        _viewModel.ToggleExpanded(_app, true);
        _viewModel.ZoomBy(-1);
        _viewModel.ShowFullMatrixCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(Rows, Is.EqualTo(new[] { _a, _b, _lib, _other }), "what was expanded stays expanded");
            Assert.That(_viewModel.Zoom, Is.EqualTo(1.0));
        });
    }

    [Test]
    public void Zoom_StaysInItsLimits()
    {
        for (var i = 0; i < 100; i++)
        {
            _viewModel.ZoomBy(-120);
        }

        Assert.That(_viewModel.Zoom, Is.EqualTo(0.04));

        for (var i = 0; i < 100; i++)
        {
            _viewModel.ZoomBy(120);
        }

        Assert.That(_viewModel.Zoom, Is.EqualTo(4.0));
    }

    [Test]
    public void Hover_DoesNotTouchAnythingElse()
    {
        // Drawing the matrix again on every mouse move would be far too slow.
        var changed = new HashSet<string?>();
        ((INotifyPropertyChanged)_viewModel).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _viewModel.Hover(1, 2);

        Assert.That(changed, Is.EquivalentTo(new[] { nameof(DsmMatrixViewModel.HoveredRow), nameof(DsmMatrixViewModel.HoveredColumn) }));
    }
}
