using CSharpCodeAnalyst.Importers.Clangd.Source;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     The text-level rules for "is this function reference a call?". clangd-indexer marks every function
///     reference as a call, so the clangd import decides from the source. How the result turns into
///     <c>Uses [IsMethodGroup]</c> is pinned in ClangdYamlConverterTests and ClangdFixtureApprovalTests.
/// </summary>
[TestFixture]
public class FunctionReferenceClassifierTests
{
    [TestCase("std::thread t(&Worker::run, this);", "run", true)]
    [TestCase("registerCallback(&::onEvent);", "onEvent", true)]
    [TestCase("registerCallback(onEvent);", "onEvent", true)]
    [TestCase("registerCallback(onEvent<int>);", "onEvent", true)]
    [TestCase("registerCallback(&onEvent<int>);", "onEvent", true)]
    [TestCase("auto f = onEvent;", "onEvent", true)]
    [TestCase("onEvent();", "onEvent", false)]
    [TestCase("onEvent<int>(1);", "onEvent", false)]
    [TestCase("(onEvent)();", "onEvent", false)]
    [TestCase("(onEvent) (1, 2);", "onEvent", false)]
    [TestCase("(&onEvent)();", "onEvent", false)]
    [TestCase("auto m = (std::max)(a, b);", "max", false)]
    [TestCase("bool b = x && onEvent;", "onEvent", false)]
    [TestCase("return onEvent;", "onEvent", false)] // conservative: stays Calls
    public void FunctionReferenceWithoutCall_IsRecognizedFromTheSource(string line, string name, bool expected)
    {
        var source = new SourceText(line);
        var column = line.IndexOf(name, StringComparison.Ordinal);

        Assert.That(FunctionReferenceClassifier.IsFunctionReferenceWithoutCallAt(source, 0, column, name), Is.EqualTo(expected));
    }

    [TestCase("connect(sensor, &Sensor::changed, display(), &Display::show);", "display", false)]
    [TestCase("connect(sensor, &Sensor::changed, display(), &Display::show);", "show", true)]
    [TestCase("auto p = make<int> (1);", "make", false)]
    public void NonCallReference_IsANameNotFollowedByACall(string line, string name, bool expected)
    {
        var source = new SourceText(line);
        var column = line.IndexOf(name, StringComparison.Ordinal);

        Assert.That(FunctionReferenceClassifier.IsNonCallReferenceAt(source, 0, column), Is.EqualTo(expected));
    }

    [Test]
    public void ACommentOrStringNeverLooksLikeCode()
    {
        // Masking keeps every position: "onEvent" in the comment and the string must not count.
        const string code = "f(\"(onEvent)\"); // &onEvent\r\nregisterCallback(onEvent);";
        var source = new SourceText(code);

        Assert.That(source.MaskedText.Length, Is.EqualTo(code.Length));
        Assert.That(source.MaskedText.Split('\n')[0], Does.Not.Contain("onEvent"));
        Assert.That(FunctionReferenceClassifier.IsFunctionReferenceWithoutCallAt(source, 1, 17, "onEvent"), Is.True);
        Assert.That(FunctionReferenceClassifier.IsFunctionReferenceWithoutCallAt(source, 0, 4, "onEvent"), Is.False);
    }
}
