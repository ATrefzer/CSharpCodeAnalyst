using System.Diagnostics;
using System.Reflection;
using System.Text;
using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.View;
using CSharpCodeAnalyst.Features.DsmMatrix;
using DsmSuite.DsmViewer.ViewModel.Matrix;
using OldMain = DsmSuite.DsmViewer.ViewModel.Main.MainViewModel;

namespace CodeParserTests.UnitTests.DsmMatrix;

/// <summary>Temporary: compares the vendored DsmSuite with our own matrix. Goes away together with DsmSuite.</summary>
[TestFixture]
public class TemporaryOldNewComparisonTests
{
    private static string DumpOld(OldMain main)
    {
        var m = main.ActiveMatrix;
        var sb = new StringBuilder();
        void Tree(ElementTreeItemViewModel e)
        {
            sb.AppendLine($"H {e.Name}|{e.Element.Fullname}|{e.Order}|{e.Depth}|{e.LeafElementCount}|{e.IsExpanded}|{e.IsExpandable}|{(int)e.Color - 1}");
            foreach (var c in e.Children) Tree(c);
        }

        var leaves = new List<ElementTreeItemViewModel>();
        void Leaves(ElementTreeItemViewModel e)
        {
            if (!e.IsExpanded) leaves.Add(e);
            foreach (var c in e.Children) Leaves(c);
        }

        foreach (var e in m.ElementViewModelTree) { Tree(e); Leaves(e); }

        for (var r = 0; r < m.MatrixSize; r++)
        {
            sb.Append($"R {leaves[r].Name} {(leaves[r].IsConsumer ? "C" : "")}{(leaves[r].IsProvider ? "P" : "")}:");
            for (var c = 0; c < m.MatrixSize; c++) sb.Append($" {m.CellColors[r][c]}/{m.CellWeights[r][c]}");
            sb.AppendLine();
        }

        sb.AppendLine($"S {m.SelectedRow?.Element?.Fullname}|{m.SelectedColumn?.Element?.Fullname}");
        return sb.ToString();
    }

    private static string DumpNew(DsmMatrixViewModel vm)
    {
        var l = vm.Layout;
        var sb = new StringBuilder();
        foreach (var h in l.Headers)
            sb.AppendLine($"H {DsmMatrixViewModel.GetDisplayName(h.Element)}|{h.Element.FullName}|{h.Element.Order}|{h.Element.Level}|{h.RowCount}|{h.IsExpanded}|{h.IsExpandable}|{h.Element.Level % 4}");

        var colors = new MatrixColor[l.Size, l.Size];
        foreach (var h in l.Headers)
        {
            if (h.IsExpanded && h.Element.IsRoot) continue;
            for (var r = h.FirstRow; r < h.FirstRow + h.RowCount; r++)
            for (var c = h.FirstRow; c < h.FirstRow + h.RowCount; c++)
                colors[r, c] = MatrixColorConverter.GetColor(h.Element.Level);
        }

        for (var r = 0; r < l.Size; r++)
        {
            var weights = new int[l.Size];
            foreach (var cell in l.GetCells(r))
            {
                weights[cell.Column] = cell.Weight;
                if (cell.IsCyclic) colors[r, cell.Column] = MatrixColor.Cycle;
            }

            var rel = vm.GetRelationToSelectedRow(l.Rows[r].Element);
            sb.Append($"R {DsmMatrixViewModel.GetDisplayName(l.Rows[r].Element)} {(rel.HasFlag(DsmRelation.Consumer) ? "C" : "")}{(rel.HasFlag(DsmRelation.Provider) ? "P" : "")}:");
            for (var c = 0; c < l.Size; c++) sb.Append($" {colors[r, c]}/{weights[c]}");
            sb.AppendLine();
        }

        sb.AppendLine($"S {vm.SelectedRow?.FullName}|{vm.SelectedColumn?.FullName}");
        return sb.ToString();
    }

    private static int CompareSession(OldMain old, DsmMatrixViewModel vm, int seed, int steps)
    {
        var random = new Random(seed);
        var compared = 0;
        void Check(string what)
        {
            Assert.That(DumpNew(vm), Is.EqualTo(DumpOld(old)), $"seed {seed}: {what}");
            compared++;
        }

        Check("start");
        for (var step = 0; step < steps; step++)
        {
            var size = vm.Layout.Size;
            var action = random.Next(10);
            if (action < 6)
            {
                var candidates = vm.Layout.Headers.Where(h => h.IsExpandable && !h.Element.IsRoot).ToList();
                if (candidates.Count == 0) continue;
                var target = candidates[random.Next(candidates.Count)].Element;
                var recursive = random.Next(4) == 0;
                var m = old.ActiveMatrix;
                m.HoverTreeItem(FindOld(m.ElementViewModelTree, target.Order));
                m.ToggleElementExpandedCommand.Execute(recursive);
                vm.ToggleExpanded(target, recursive);
                Check($"step {step} toggle {target} {recursive}");
            }
            else if (action < 8)
            {
                int row = random.Next(size), column = random.Next(size);
                old.ActiveMatrix.SelectCell(row, column);
                vm.Select(vm.Layout.Rows[row].Element, vm.Layout.Rows[column].Element);
                Check($"step {step} select {row},{column}");
            }
            else if (action == 8)
            {
                int row = random.Next(size), column = random.Next(size);
                old.ActiveMatrix.SelectCell(row, column);
                vm.Select(vm.Layout.Rows[row].Element, vm.Layout.Rows[column].Element);
                old.ActiveMatrix.ShowCellDetailMatrixCommand.Execute(null);
                vm.ShowRelationMatrixCommand.Execute(null);
                Check($"step {step} detail {row},{column}");
            }
            else
            {
                old.HomeCommand.Execute(null);
                vm.ShowFullMatrixCommand.Execute(null);
                Check($"step {step} home");
            }
        }

        return compared;
    }

    private static ElementTreeItemViewModel FindOld(IEnumerable<ElementTreeItemViewModel> items, int order)
    {
        foreach (var item in items)
        {
            if (item.Order == order) return item;
            if (item.Children.Count > 0 && FindOld(item.Children, order) is { } found) return found;
        }

        return null!;
    }

    private static TestCodeGraph RandomGraph(int seed)
    {
        var random = new Random(seed);
        var graph = new TestCodeGraph();
        var containers = new List<CodeElement>();
        for (var i = 0; i < 2 + random.Next(3); i++) containers.Add(graph.CreateAssembly($"Asm{i}"));
        for (var i = 0; i < random.Next(10); i++) containers.Add(graph.CreateNamespace($"N{i}", containers[random.Next(containers.Count)]));
        var types = new List<CodeElement>();
        for (var i = 0; i < 5 + random.Next(35); i++)
        {
            var nested = types.Count > 0 && random.Next(8) == 0;
            types.Add(graph.CreateClass($"C{i}", nested ? types[random.Next(types.Count)] : containers[random.Next(containers.Count)]));
        }

        for (var i = 0; i < types.Count * 2; i++)
        {
            var (s, t) = (types[random.Next(types.Count)], types[random.Next(types.Count)]);
            s.Relationships.Add(new Relationship(s.Id, t.Id, RelationshipType.Uses));
        }

        return graph;
    }

    [Test]
    public void RandomGraphs()
    {
        var compared = 0;
        for (var seed = 0; seed < 150; seed++)
        {
            var graph = RandomGraph(seed);
            compared += CompareSession(DsmMatrixFactory.Create(graph), new DsmMatrixViewModel(CodeGraphDsmBuilder.Build(graph)), seed, 25);
        }

        TestContext.Out.WriteLine($"{compared} states compared");
    }

    [Test]
    public void DsiFiles()
    {
        var compared = 0;
        for (var seed = 0; seed < 40; seed++)
        {
            var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"cmp-{Guid.NewGuid():N}.dsi");
            DsiExport.Export(file, RandomGraph(seed));
            var old = DsmMatrixFactory.CreateFromFile(file);

            // The old importer inserts every element in front of its siblings, except on the first level, so it starts with the reversed
            // file order. Ours keeps the file order. Feed it the reversed siblings to compare the rest.
            var doc = System.Xml.Linq.XDocument.Load(file);
            var elements = doc.Root!.Elements().First();
            int Depth(System.Xml.Linq.XElement e) => e.Attribute("name")!.Value.Count(c => c == '.');
            var all = elements.Elements().ToList();
            elements.ReplaceNodes(all.Where(e => Depth(e) == 0).Concat(all.Where(e => Depth(e) > 0).Reverse().OrderBy(Depth)).ToList());
            doc.Save(file);
            compared += CompareSession(old, new DsmMatrixViewModel(DsiReader.Read(file)), seed, 15);
            File.Delete(file);
        }

        TestContext.Out.WriteLine($"{compared} states compared");
    }

    [Test]
    public async Task RealSolutions()
    {
        CSharpCodeAnalyst.CodeParser.Parser.Initializer.InitializeMsBuildLocator();
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        foreach (var path in new[] { "tests/Fixtures/TestSuite/TestSuite.sln", "src/CSharpCodeAnalyst/CSharpCodeAnalyst.csproj" })
        {
            var parser = new CSharpCodeAnalyst.CodeParser.Parser.Parser(new CSharpCodeAnalyst.CodeParser.Parser.Config.ParserConfig(new CSharpCodeAnalyst.CodeParser.Parser.Config.ProjectExclusionRegExCollection(), false));
            var graph = (await parser.ParseAsync(Path.Combine(root, path))).CodeGraph;
            var old = DsmMatrixFactory.Create(graph);
            var vm = new DsmMatrixViewModel(CodeGraphDsmBuilder.Build(graph));
            TestContext.Out.WriteLine($"{path}: {CompareSession(old, vm, 1, 60)} states compared, last size {vm.Layout.Size}");
        }
    }

    [Test]
    public void Load()
    {
        var random = new Random(1);
        var graph = new TestCodeGraph();
        var ns = graph.CreateNamespace("ns", graph.CreateAssembly("A"));
        var types = Enumerable.Range(0, 3000).Select(i => graph.CreateClass($"C{i}", ns)).ToList();
        foreach (var t in types)
            for (var k = 0; k < 8; k++) t.Relationships.Add(new Relationship(t.Id, types[random.Next(3000)].Id, RelationshipType.Uses));

        var sw = Stopwatch.StartNew();
        var vm = new DsmMatrixViewModel(CodeGraphDsmBuilder.Build(graph));
        TestContext.Out.WriteLine($"new build  {sw.ElapsedMilliseconds} ms"); sw.Restart();
        vm.ToggleExpanded(vm.Layout.Rows[0].Element, true);
        TestContext.Out.WriteLine($"new expand {sw.ElapsedMilliseconds} ms, size {vm.Layout.Size}"); sw.Restart();
        var old = DsmMatrixFactory.Create(graph);
        TestContext.Out.WriteLine($"old build  {sw.ElapsedMilliseconds} ms"); sw.Restart();
        old.ActiveMatrix.HoverTreeItem(old.ActiveMatrix.ElementViewModelTree[0].Children[0]);
        old.ActiveMatrix.ToggleElementExpandedCommand.Execute(true);
        TestContext.Out.WriteLine($"old expand {sw.ElapsedMilliseconds} ms, size {old.ActiveMatrix.MatrixSize}");
    }
}
