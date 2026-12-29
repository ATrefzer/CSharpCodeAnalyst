using System.Diagnostics;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class DsmPartitionerTests
{
    [Test]
    public void Chain_PutsConsumersOnTopAndProvidersAtTheBottom()
    {
        // 2 uses 1, 1 uses 0.
        Assert.That(DsmPartitioner.Sort([[], [0], [1]]), Is.EqualTo(new[] { 2, 1, 0 }));
    }

    [Test]
    public void Cycle_StaysTogetherAboveItsProvider()
    {
        // 1 and 2 use each other, both use 0.
        Assert.That(DsmPartitioner.Sort([[], [2, 0], [1, 0]]), Is.EqualTo(new[] { 1, 2, 0 }));
    }

    [Test]
    public void IndependentSiblings_KeepTheirOrder()
    {
        Assert.That(DsmPartitioner.Sort([[], [], []]), Is.EqualTo(new[] { 0, 1, 2 }));
    }

    [Test]
    public void LargeChainWithCycles_ProducesAPermutation()
    {
        // A chain with a back edge every 50 elements.
        var providers = Enumerable.Range(0, 500)
            .Select(i => new List<int>(i == 499 ? [] : i % 50 == 49 ? [i + 1, i - 49] : [i + 1]))
            .ToList();

        Assert.That(DsmPartitioner.Sort(providers), Is.EquivalentTo(Enumerable.Range(0, 500)));
    }

    /// <summary>
    ///     Imports without a hierarchy put thousands of types below one parent. The sort of the former viewer
    ///     needed minutes for 200 of them.
    /// </summary>
    [Test]
    public void ManySiblings_AreSortedQuickly()
    {
        var random = new Random(42);
        var providers = Enumerable.Range(0, 3000)
            .Select(_ => Enumerable.Range(0, 10).Select(_ => random.Next(3000)).Distinct().ToList())
            .ToList();

        var stopwatch = Stopwatch.StartNew();
        var order = DsmPartitioner.Sort(providers);

        Assert.Multiple(() =>
        {
            Assert.That(order, Has.Count.EqualTo(3000));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        });
    }
}
