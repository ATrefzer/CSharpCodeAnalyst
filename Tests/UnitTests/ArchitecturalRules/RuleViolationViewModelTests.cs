using CodeParserTests.Helper;
using CSharpCodeAnalyst.Analyzers.ArchitecturalRules;
using CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Presentation;
using CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Rules;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.ArchitecturalRules;

[TestFixture]
public class RuleViolationViewModelTests
{
    private TestCodeGraph _codeGraph = null!;
    private MessageBus _bus = null!;

    [SetUp]
    public void SetUp()
    {
        _codeGraph = new TestCodeGraph();
        _bus = new MessageBus();
    }

    [Test]
    public void RelationshipViolation_PreviewCodeCommand_PublishesPreviewCodeRequest()
    {
        var source = _codeGraph.CreateClass("OrderLogic");
        var target = _codeGraph.CreateClass("OrderRepository");
        var location = new SourceLocation("OrderLogic.cs", 42, 5);
        var relationship = new Relationship(source.Id, target.Id, RelationshipType.Uses)
        {
            SourceLocations = [location]
        };
        source.Relationships.Add(relationship);

        PreviewCodeRequest? published = null;
        _bus.Subscribe<PreviewCodeRequest>(r => published = r);

        var vm = new RuleViolationViewModel(new Violation(new DenyRule(), [relationship]), _codeGraph, _bus);
        var detail = vm.Details.Single();

        Assert.That(vm.PreviewCodeCommand.CanExecute(detail), Is.True);
        vm.PreviewCodeCommand.Execute(detail);

        Assert.That(published, Is.Not.Null);
        Assert.That(published!.Title, Is.EqualTo("OrderLogic → OrderRepository"));
        Assert.That(published.Locations, Is.EqualTo(new[] { location }));
        Assert.That(published.InitialIndex, Is.EqualTo(0));
    }

    [Test]
    public void RelationshipViolation_MultipleLocations_PreviewStartsAtClickedLocationWithSiblings()
    {
        var source = _codeGraph.CreateClass("OrderLogic");
        var target = _codeGraph.CreateClass("OrderRepository");
        var loc1 = new SourceLocation("OrderLogic.cs", 10, 1);
        var loc2 = new SourceLocation("OrderLogic.cs", 25, 1);
        var relationship = new Relationship(source.Id, target.Id, RelationshipType.Uses)
        {
            SourceLocations = [loc1, loc2]
        };
        source.Relationships.Add(relationship);

        PreviewCodeRequest? published = null;
        _bus.Subscribe<PreviewCodeRequest>(r => published = r);

        var vm = new RuleViolationViewModel(new Violation(new DenyRule(), [relationship]), _codeGraph, _bus);
        Assert.That(vm.Details, Has.Count.EqualTo(2));

        vm.PreviewCodeCommand.Execute(vm.Details[1]);

        Assert.That(published, Is.Not.Null);
        Assert.That(published!.Locations, Is.EqualTo(new[] { loc1, loc2 }));
        Assert.That(published.InitialIndex, Is.EqualTo(1));
    }

    [Test]
    public void RelationshipViolation_WithoutSourceLocations_DisablesPreview()
    {
        var source = _codeGraph.CreateClass("OrderLogic");
        var target = _codeGraph.CreateClass("OrderRepository");
        var relationship = new Relationship(source.Id, target.Id, RelationshipType.Uses);
        source.Relationships.Add(relationship);

        var vm = new RuleViolationViewModel(new Violation(new DenyRule(), [relationship]), _codeGraph, _bus);
        var detail = vm.Details.Single();

        Assert.That(vm.PreviewCodeCommand.CanExecute(detail), Is.False);
    }

    [Test]
    public void ElementMetricViolation_PreviewCodeCommand_PublishesElementLocations()
    {
        var method = _codeGraph.CreateMethod("ProcessOrder");
        var location = new SourceLocation("OrderLogic.cs", 12, 1);
        method.SourceLocations.Add(location);

        PreviewCodeRequest? preview = null;
        _bus.Subscribe<PreviewCodeRequest>(r => preview = r);

        var rule = new MaxLinesRule { Threshold = 50 };
        var violation = new Violation(rule, [new ElementMetricViolation(method, 75)], "too long");
        var vm = new RuleViolationViewModel(violation, _codeGraph, _bus);
        var detail = vm.Details.Single();

        Assert.That(vm.PreviewCodeCommand.CanExecute(detail), Is.True);
        vm.PreviewCodeCommand.Execute(detail);
        Assert.That(preview, Is.Not.Null);
        Assert.That(preview!.Locations, Is.EqualTo(new[] { location }));
    }
}
