using System.Windows;
using CodeParserTests.Helper;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.Features.ArchitecturalRules;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.ArchitecturalRules;

[TestFixture]
public class ArchitecturalRulesViewModelTests
{
    private TestCodeGraph _codeGraph = null!;
    private MessageBus _bus = null!;
    private StubUserNotification _ui = null!;
    private ArchitecturalRulesViewModel _vm = null!;

    [SetUp]
    public void SetUp()
    {
        _codeGraph = new TestCodeGraph();
        _bus = new MessageBus();
        _ui = new StubUserNotification();
        _vm = new ArchitecturalRulesViewModel(_bus, _ui, new MetricStore());
    }

    [Test]
    public void InitialState_ShowsSampleRulesButDoesNotPersistThemUntilValidated()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_vm.RulesText, Does.Contain("DENY"));
            Assert.That(_vm.ShowInitialPrompt, Is.True);
            Assert.That(_vm.HasValidated, Is.False);
            Assert.That(_vm.IsDirty, Is.False);
            Assert.That(_vm.GetPersistentData(), Is.Null);
        });
    }

    [Test]
    public void Validate_DetectsViolationsAndWarningsInline_AndPersistsCompatibleJson()
    {
        var business = _codeGraph.CreateNamespace("MyApp.Business");
        var data = _codeGraph.CreateNamespace("MyApp.Data");
        var logic = _codeGraph.CreateClass("OrderLogic", business);
        var repo = _codeGraph.CreateClass("OrderRepository", data);
        logic.Relationships.Add(new Relationship(logic.Id, repo.Id, RelationshipType.Uses));

        _vm.LoadCodeGraph(_codeGraph);
        var dirtyRaised = false;
        _vm.DataChanged += (_, _) => dirtyRaised = true;

        _vm.RulesText = """
                        DENY MyApp.Business.** -> MyApp.Data.**
                        DENY NonExistent.** -> MyApp.Data.**
                        """;
        _vm.Validate();

        Assert.Multiple(() =>
        {
            Assert.That(_vm.HasValidated, Is.True);
            Assert.That(_vm.HasParseError, Is.False);
            Assert.That(_vm.HasViolations, Is.True);
            Assert.That(_vm.FilteredViolations, Has.Count.EqualTo(1));
            Assert.That(_vm.FilteredViolations[0].LineNumber, Is.EqualTo(1));
            Assert.That(_vm.HasWarnings, Is.True);
            Assert.That(_vm.Warnings, Has.Count.EqualTo(1));
            Assert.That(dirtyRaised, Is.True);
            Assert.That(_ui.Errors, Is.Empty);
        });

        var persisted = _vm.GetPersistentData();
        Assert.That(persisted, Is.Not.Null);
        Assert.That(_vm.IsDirty, Is.False);

        // Restore into a fresh VM: loads text without marking dirty.
        var restored = new ArchitecturalRulesViewModel(_bus, _ui, new MetricStore());
        restored.SetPersistentData(persisted);
        Assert.Multiple(() =>
        {
            Assert.That(restored.RulesText, Is.EqualTo(_vm.RulesText));
            Assert.That(restored.IsDirty, Is.False);
            Assert.That(restored.HasValidated, Is.False);
        });
    }

    [Test]
    public void Validate_ParseError_SurfacesInlineWithJumpToLine()
    {
        _codeGraph.CreateClass("MyApp.Foo");
        _vm.LoadCodeGraph(_codeGraph);
        _vm.RulesText = """
                        // comment
                        INVALID SYNTAX HERE
                        """;

        int? jumpedLine = null;
        _vm.ScrollToRuleLineRequested += line => jumpedLine = line;

        _vm.Validate();

        Assert.Multiple(() =>
        {
            Assert.That(_vm.HasParseError, Is.True);
            Assert.That(_vm.ParseErrorLine, Is.EqualTo(2));
            Assert.That(_vm.HasParseErrorLine, Is.True);
            Assert.That(_ui.Errors, Is.Empty, "Parse errors should display inline rather than in a modal dialog");
        });

        _vm.JumpToParseErrorCommand.Execute(null);
        Assert.That(jumpedLine, Is.EqualTo(2));
    }

    [Test]
    public void FilterText_NarrowsRulesAndDetails_AndClearRestoresAll()
    {
        var business = _codeGraph.CreateNamespace("MyApp.Business");
        var data = _codeGraph.CreateNamespace("MyApp.Data");
        var orderLogic = _codeGraph.CreateClass("OrderLogic", business);
        var billingLogic = _codeGraph.CreateClass("BillingLogic", business);
        var repo = _codeGraph.CreateClass("OrderRepository", data);
        orderLogic.Relationships.Add(new Relationship(orderLogic.Id, repo.Id, RelationshipType.Uses));
        billingLogic.Relationships.Add(new Relationship(billingLogic.Id, repo.Id, RelationshipType.Uses));

        _vm.LoadCodeGraph(_codeGraph);
        _vm.RulesText = "DENY MyApp.Business.** -> MyApp.Data.**";
        _vm.Validate();

        Assert.That(_vm.FilteredViolations.Single().Details, Has.Count.EqualTo(2));

        _vm.FilterText = "BillingLogic";
        Assert.Multiple(() =>
        {
            Assert.That(_vm.FilteredViolations, Has.Count.EqualTo(1));
            Assert.That(_vm.FilteredViolations[0].Details, Has.Count.EqualTo(1));
            Assert.That(_vm.FilteredViolations[0].Details[0].Description, Does.Contain("BillingLogic"));
        });

        _vm.FilterText = "NoSuchType";
        Assert.Multiple(() =>
        {
            Assert.That(_vm.FilteredViolations, Is.Empty);
            Assert.That(_vm.ShowNoFilterMatches, Is.True);
        });

        _vm.ClearFilterCommand.Execute(null);
        Assert.That(_vm.FilteredViolations.Single().Details, Has.Count.EqualTo(2));
    }

    [Test]
    public void GenerateRulesCommand_AsksConfirmationWhenNonEmpty_AndSkipsWhenEmpty()
    {
        var asmA = _codeGraph.CreateAssembly("AsmA");
        var asmB = _codeGraph.CreateAssembly("AsmB");
        var classA = _codeGraph.CreateClass("ClassA", asmA);
        var classB = _codeGraph.CreateClass("ClassB", asmB);
        classA.Relationships.Add(new Relationship(classA.Id, classB.Id, RelationshipType.Uses));

        _vm.LoadCodeGraph(_codeGraph);
        _vm.RulesText = "DENY Custom.** -> Other.**";
        _ui.YesNoAnswer = false;

        _vm.GenerateRulesCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_ui.YesNoQuestionsAsked, Is.EqualTo(1));
            Assert.That(_vm.RulesText, Is.EqualTo("DENY Custom.** -> Other.**"));
        });

        _vm.RulesText = string.Empty;
        _vm.GenerateRulesCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_ui.YesNoQuestionsAsked, Is.EqualTo(1), "Empty editor must not prompt before generating");
            Assert.That(_vm.RulesText, Does.Contain("AsmA"));
            Assert.That(_vm.IsClean, Is.True);
        });
    }

    [Test]
    public void JumpToRuleLineCommand_ScrollsToViolatedRuleLine()
    {
        var business = _codeGraph.CreateNamespace("MyApp.Business");
        var data = _codeGraph.CreateNamespace("MyApp.Data");
        var logic = _codeGraph.CreateClass("OrderLogic", business);
        var repo = _codeGraph.CreateClass("OrderRepository", data);
        logic.Relationships.Add(new Relationship(logic.Id, repo.Id, RelationshipType.Uses));

        _vm.LoadCodeGraph(_codeGraph);
        _vm.RulesText = """
                        // header
                        // line 2
                        DENY MyApp.Business.** -> MyApp.Data.**
                        """;
        _vm.Validate();

        int? jumpedLine = null;
        _vm.ScrollToRuleLineRequested += line => jumpedLine = line;

        _vm.JumpToRuleLineCommand.Execute(_vm.FilteredViolations.Single());
        Assert.That(jumpedLine, Is.EqualTo(3));
    }

    [Test]
    public void JumpToWarningLineCommand_ScrollsToExactTypoedRestrictRuleLine()
    {
        var app = _codeGraph.CreateNamespace("MyApp.App");
        var common = _codeGraph.CreateNamespace("MyApp.Common");
        var services = _codeGraph.CreateNamespace("MyApp.Services");
        var main = _codeGraph.CreateClass("Main", app);
        _codeGraph.CreateClass("Helper", common);
        var svc = _codeGraph.CreateClass("Service", services);
        main.Relationships.Add(new Relationship(main.Id, svc.Id, RelationshipType.Uses));

        _vm.LoadCodeGraph(_codeGraph);
        _vm.RulesText = """
                        RESTRICT MyApp.App.** -> MyApp.Common.**
                        // spacer
                        RESTRICT MyApp.App.** -> MyApp.ServicesTypo.**
                        """;
        _vm.Validate();

        int? jumpedLine = null;
        _vm.ScrollToRuleLineRequested += line => jumpedLine = line;

        Assert.Multiple(() =>
        {
            Assert.That(_vm.Warnings, Has.Count.EqualTo(1));
            Assert.That(_vm.Warnings[0].LineNumber, Is.EqualTo(3));
            Assert.That(_vm.Warnings[0].LineNumberLabel, Is.EqualTo("L3"));
            Assert.That(_vm.FilteredViolations.Single().LineNumberTooltip, Does.Contain("1, 3"));
        });

        _vm.JumpToWarningLineCommand.Execute(_vm.Warnings[0]);
        Assert.That(jumpedLine, Is.EqualTo(3));
    }

    private sealed class StubUserNotification : IUserNotification
    {
        public List<string> Errors { get; } = [];
        public List<string> Successes { get; } = [];
        public bool YesNoAnswer { get; set; } = true;
        public int YesNoQuestionsAsked { get; private set; }

        public void ShowError(string message) => Errors.Add(message);
        public void ShowSuccess(string message) => Successes.Add(message);
        public void ShowInfo(string message) { }
        public void ShowWarning(string message) { }
        public string? ShowOpenFileDialog(string filter, string title, FileDialogOptions? options = null) => null;
        public string? ShowSaveFileDialog(string filter, string title, FileDialogOptions? options = null) => null;
        public string? ShowFolderBrowserDialog(string title, string? initialDirectory = null, Window? owner = null) => null;
        public void ShowErrorWarningDialog(List<string> errors, List<string> warnings) { }

        public bool AskYesNoQuestion(string saveMessage, string saveTitle)
        {
            YesNoQuestionsAsked++;
            return YesNoAnswer;
        }
    }
}
