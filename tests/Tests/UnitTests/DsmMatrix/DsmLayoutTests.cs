using CSharpCodeAnalyst.DsmMatrix.Layout;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class DsmLayoutTests
{
    [SetUp]
    public void SetUp()
    {
        // App (A, B) uses Lib (X, Y), A and B use each other.
        var builder = new DsmModelBuilder();
        _app = builder.AddElement("App", "Assembly");
        _a = builder.AddElement("A", "Class", _app);
        _b = builder.AddElement("B", "Class", _app);
        _lib = builder.AddElement("Lib", "Assembly");
        _x = builder.AddElement("X", "Class", _lib);
        _y = builder.AddElement("Y", "Class", _lib);
        builder.AddDependency(_a, _b);
        builder.AddDependency(_b, _a);
        builder.AddDependency(_a, _x);
        builder.AddDependency(_b, _x);
        builder.AddDependency(_b, _y);
        _model = builder.Build();
    }

    private DsmElement _app = null!;
    private DsmElement _a = null!;
    private DsmElement _b = null!;
    private DsmElement _lib = null!;
    private DsmElement _x = null!;
    private DsmElement _y = null!;
    private DsmModel _model = null!;

    private DsmLayout Create(params DsmElement[] expanded)
    {
        return DsmLayout.Create(_model, new HashSet<DsmElement>([_model.Root, .. expanded]));
    }

    [Test]
    public void EmptyModel_HasNoRows()
    {
        var model = new DsmModelBuilder().Build();
        Assert.That(DsmLayout.Create(model, new HashSet<DsmElement> { model.Root }).Size, Is.Zero);
    }

    [Test]
    public void CollapsedElements_ShowTheSumOfTheirContent()
    {
        var layout = Create();

        Assert.Multiple(() =>
        {
            Assert.That(layout.Rows.Select(r => r.Element), Is.EqualTo(new[] { _app, _lib }));
            Assert.That(layout.GetCells(0), Is.Empty);
            // The row is the provider, the column the consumer.
            Assert.That(layout.GetCells(1), Is.EqualTo(new[] { new DsmCell(0, 3, false) }));
        });
    }

    [Test]
    public void ExpandedElement_IsReplacedByItsChildren()
    {
        var layout = Create(_app);
        var header = layout.FindHeader(_app)!;

        Assert.Multiple(() =>
        {
            Assert.That(layout.Rows.Select(r => r.Element), Is.EqualTo(new[] { _a, _b, _lib }));
            Assert.That((header.FirstRow, header.RowCount, header.IsExpanded), Is.EqualTo((0, 2, true)));
            Assert.That(layout.FindIndex(_app), Is.Null, "expanded, so it has no row");
            Assert.That(layout.FindIndex(_lib), Is.EqualTo(2));
            Assert.That(layout.FindIndex(_x), Is.Null, "hidden in Lib");
        });
    }

    [Test]
    public void MutualDependency_IsCyclicInBothCells()
    {
        var layout = Create(_app, _lib);

        Assert.Multiple(() =>
        {
            Assert.That(layout.GetCells(0), Is.EqualTo(new[] { new DsmCell(1, 1, true) }));
            Assert.That(layout.GetCells(1), Is.EqualTo(new[] { new DsmCell(0, 1, true) }));
            Assert.That(layout.GetCells(2), Is.EqualTo(new[] { new DsmCell(0, 1, false), new DsmCell(1, 1, false) }));
        });
    }

    [Test]
    public void Headers_ListContainersBeforeTheirContent()
    {
        var headers = Create(_app, _lib).Headers.Select(h => h.Element);
        Assert.That(headers, Is.EqualTo(new[] { _model.Root, _app, _a, _b, _lib, _x, _y }));
    }

    [Test]
    public void Filter_HidesEverythingElse()
    {
        var expanded = new HashSet<DsmElement> { _model.Root, _app, _lib };
        var included = new HashSet<DsmElement> { _model.Root, _app, _a, _lib, _x };

        var layout = DsmLayout.Create(_model, expanded, included);

        Assert.Multiple(() =>
        {
            Assert.That(layout.Rows.Select(r => r.Element), Is.EqualTo(new[] { _a, _x }));
            Assert.That(layout.GetCells(1), Is.EqualTo(new[] { new DsmCell(0, 1, false) }));
        });
    }

    [Test]
    public void ExpandedElementWithoutVisibleChildren_IsAnOrdinaryRow()
    {
        var expanded = new HashSet<DsmElement> { _model.Root, _app };
        var layout = DsmLayout.Create(_model, expanded, new HashSet<DsmElement> { _model.Root, _app });

        var row = layout.Rows.Single();
        Assert.That((row.Element, row.IsExpanded, row.IsExpandable), Is.EqualTo((_app, false, false)));
    }

    [TestCase(-0.5, null)]
    [TestCase(0, 0)]
    [TestCase(25.9, 0)]
    [TestCase(26, 1)]
    [TestCase(77.9, 2)]
    [TestCase(78, null)]
    public void IndexAt_IsNullOutsideOfTheMatrix(double position, int? expected)
    {
        Assert.That(DsmGeometry.IndexAt(position, 3), Is.EqualTo(expected));
    }

    [TestCase(0, 52, 0, 2)]
    [TestCase(1, 52, 0, 3)]
    [TestCase(26, 26, 1, 2)]
    [TestCase(0, 10_000, 0, 10)]
    [TestCase(10_000, 100, 10, 10)]
    public void VisibleRange_IncludesPartlyVisibleCells(double offset, double length, int start, int end)
    {
        Assert.That(DsmGeometry.VisibleRange(offset, length, 10), Is.EqualTo((start, end)));
    }
}
