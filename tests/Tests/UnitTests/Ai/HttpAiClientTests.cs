using CSharpCodeAnalyst.Features.Ai;

namespace CodeParserTests.UnitTests.Ai;

/// <summary>
///     Reading the answer from an Anthropic Messages API response. No request is sent.
/// </summary>
[TestFixture]
public class HttpAiClientTests
{
    [Test]
    public void ExtractAnthropicAnswer_ReturnsThePlainText()
    {
        const string json = """{"content":[{"type":"text","text":"# Cycle"}],"stop_reason":"end_turn"}""";

        Assert.That(HttpAiClient.ExtractAnthropicAnswer(json), Is.EqualTo("# Cycle"));
    }

    [Test]
    public void ExtractAnthropicAnswer_SkipsThinkingBlocks()
    {
        const string json = """
                            {"content":[
                              {"type":"thinking","thinking":"","signature":"abc"},
                              {"type":"text","text":"# Cycle\n"},
                              {"type":"text","text":"Cut A -> B."}],
                             "stop_reason":"end_turn"}
                            """;

        Assert.That(HttpAiClient.ExtractAnthropicAnswer(json), Is.EqualTo("# Cycle\nCut A -> B."));
    }

    [Test]
    public void ExtractAnthropicAnswer_MarksATruncatedAnswer()
    {
        const string json = """{"content":[{"type":"text","text":"Cut A"}],"stop_reason":"max_tokens"}""";

        Assert.That(HttpAiClient.ExtractAnthropicAnswer(json), Does.StartWith("Cut A").And.Contain("incomplete"));
    }

    [Test]
    public void ExtractAnthropicAnswer_WhenOnlyThinkingFitsTheLimit_SaysSo()
    {
        const string json = """{"content":[{"type":"thinking","thinking":"","signature":"abc"}],"stop_reason":"max_tokens"}""";

        var exception = Assert.Throws<AiClientException>(() => HttpAiClient.ExtractAnthropicAnswer(json));

        Assert.That(exception!.Message, Does.Contain("limit"));
    }

    [TestCase("""{"content":[],"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber","explanation":"Not allowed."}}""", "Not allowed.")]
    [TestCase("""{"content":[],"stop_reason":"refusal","stop_details":null}""", "declined")]
    public void ExtractAnthropicAnswer_ReportsARefusal(string json, string expected)
    {
        var exception = Assert.Throws<AiClientException>(() => HttpAiClient.ExtractAnthropicAnswer(json));

        Assert.That(exception!.Message, Does.Contain(expected));
    }

    [TestCase("""{"content":[],"stop_reason":"end_turn"}""")]
    [TestCase("{}")]
    public void ExtractAnthropicAnswer_WithoutText_Fails(string json)
    {
        Assert.Throws<AiClientException>(() => HttpAiClient.ExtractAnthropicAnswer(json));
    }
}
