using System.Text.Json;
using System.Text.Json.Serialization;
using CSharpCodeAnalyst.Configuration;

namespace CodeParserTests.UnitTests.Ai;

[TestFixture]
public class UserPreferencesAiProviderTests
{
    [Test]
    public void NothingConfigured_DefaultsToTheCopilotCli()
    {
        var preferences = Deserialize("{}");

        Assert.That(preferences.ResolveAiProvider(false), Is.EqualTo(AiProvider.CopilotCli));
    }

    [Test]
    public void SettingsFromBeforeTheCopilotOption_WithAStoredKey_KeepTheEndpoint()
    {
        var preferences = Deserialize("""{"AiEndpoint":"https://api.anthropic.com/v1/messages"}""");

        Assert.That(preferences.AiProvider, Is.Null);
        Assert.That(preferences.ResolveAiProvider(true), Is.EqualTo(AiProvider.HttpEndpoint));
    }

    [Test]
    public void AnExplicitChoiceWins()
    {
        var preferences = Deserialize("""{"AiProvider":"CopilotCli"}""");

        Assert.That(preferences.ResolveAiProvider(true), Is.EqualTo(AiProvider.CopilotCli));
    }

    [Test]
    public void CloneKeepsTheCopilotSettings()
    {
        var preferences = Deserialize("""{"AiProvider":"HttpEndpoint","CopilotModel":"m","CopilotExecutablePath":"C:\\copilot.exe"}""");

        var clone = preferences.Clone();

        Assert.That(clone.AiProvider, Is.EqualTo(AiProvider.HttpEndpoint));
        Assert.That(clone.CopilotModel, Is.EqualTo("m"));
        Assert.That(clone.CopilotExecutablePath, Is.EqualTo(@"C:\copilot.exe"));
    }

    /// <summary>The same options <see cref="UserPreferences.LoadOrCreate" /> uses.</summary>
    private static UserPreferences Deserialize(string json)
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new JsonStringEnumConverter());
        return JsonSerializer.Deserialize<UserPreferences>(json, options)!;
    }
}
