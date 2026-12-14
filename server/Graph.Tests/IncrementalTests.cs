using Graph.Domain;
using Graph.Core.Analysis;
using System.Text.Json;
using Xunit;

namespace Graph.Tests;

public class IncrementalTests
{
    private readonly AnalysisSession session = new();
    private readonly GraphAnalyzer analyzer = new();
    private readonly Dictionary<string, string> files = new()
    {
        ["Rules/Rules.csproj"] = "<Project/>",
        ["Rules/Policy.cs"] = "public class Policy { public static int Price() => 10; public static int Tax() => Price(); }",
        ["Api/Api.csproj"] = """<Project><ItemGroup><ProjectReference Include="../Rules/Rules.csproj"/></ItemGroup></Project>""",
        ["Api/Orders.cs"] = "class Orders { int Total() => Policy.Tax(); }",
        ["Api/Tests.cs"] = "class Checks { [Fact] void Order() { Missing(); Policy.Tax(); } }"
    };

    CodeGraph Check(bool incremental)
    {
        var updated = analyzer.Analyze(files, session: session);
        var complete = analyzer.Analyze(files);
        Assert.Equal(JsonSerializer.Serialize(complete.Nodes), JsonSerializer.Serialize(updated.Nodes));
        Assert.Equal(complete.Links.ToArray(), updated.Links.ToArray());
        Assert.Equal(complete.Warnings.ToArray(), updated.Warnings.ToArray());
        Assert.Equal(complete.Dispatches.ToArray(), updated.Dispatches.ToArray());
        Assert.Equal(complete.Store.ToArray(), updated.Store.ToArray());
        Assert.Equal(incremental, session.ReusedFiles > 0);
        return updated;
    }

    [Fact]
    public void RebindsChangedCallsAndPreservesIncomingTests()
    {
        Check(false);
        files["Rules/Policy.cs"] = files["Rules/Policy.cs"].Replace("=> Price()", "=> 20");
        Check(true);
        Assert.Equal(1, session.AnalyzedFiles);
        files["Api/Orders.cs"] = "class Orders {\n int Total() => Policy.Price(); }";
        Check(true);
        files["Api/Tests.cs"] = "class Checks { [Fact] void Order() { Policy.Price(); } }";
        Assert.Empty(Check(true).Warnings);
    }

    [Fact]
    public void ReusesPersistedEvidenceForAnIsolatedType()
    {
        var graph = Check(false);
        var restored = JsonSerializer.Deserialize<CodeGraph>(JsonSerializer.Serialize(graph))!;
        session.Restore(files, restored, null);
        files["Rules/Policy.cs"] += "\ninternal static class Adjustment { public static int Amount() => Policy.Tax(); }";
        Check(true);
        files["Rules/Policy.cs"] += "\npublic static class Missing { public static void Run() {} }";
        Check(false);
    }

    [Fact]
    public void RebuildsForRenamesRemovalsAndProjectChanges()
    {
        Check(false);
        files["Rules/Policy.cs"] = files["Rules/Policy.cs"].Replace("Tax()", "Fee()");
        Assert.DoesNotContain(Check(false).Nodes, n => n.Name == "Tax");
        files["Api/Orders.cs"] = "class Orders { int Total() => Policy.Fee(); }";
        Check(true);
        files["Api/Api.csproj"] = "<Project/>";
        Check(false);
        files.Remove("Rules/Policy.cs");
        Check(false);
    }

    [Fact]
    public void NewExtensionsCannotLeaveStaleBindings()
    {
        files["Api/Orders.cs"] = "class Orders { int Total() => 1.Round(); }";
        Check(false);
        files["Rules/Policy.cs"] += " public static class Ext { public static int Round(this int i) => i; }";
        Assert.Contains(Check(false).Links, e => e.To.Contains("Round"));
    }

    [Fact]
    public void KeepsLinkedFileAliasesAndDuplicateCalls()
    {
        files["Api/Api.csproj"] = """<Project><ItemGroup><Compile Include="../Rules/Policy.cs"/></ItemGroup></Project>""";
        Check(false);
        files["Api/Orders.cs"] = "class Orders { int Total() => Policy.Price() + Policy.Price(); }";
        Check(true);
    }

    [Fact]
    public void ConnectsRequestTypesAndLabelsCompetingHandlers()
    {
        files["Api/Controller.cs"] = """
            using MediatR;
            namespace MediatR {
              public interface ISender { void Send(object request); }
              public interface IRequestHandler<T> { void Handle(T message); }
            }
            class Submit {}
            class Cancel {}
            [Route("api/[controller]")]
            class OrdersController {
              [HttpPost("submit")]
              void SubmitOrder(ISender bus) { bus.Send(new Submit()); }
            }
            class OrderHandler : IRequestHandler<Submit>, IRequestHandler<Cancel> {
              public void Handle(Submit command) {}
              public void Handle(Cancel command) {}
            }
            """;
        var graph = Check(false);
        var endpoint = graph.Nodes.Single(n => n.Endpoint == "POST /api/Orders/submit");
        var dispatch = Assert.Single(graph.Links, e => e.Kind == "dispatch");
        Assert.Equal(endpoint.Id, dispatch.From);
        Assert.Contains("Handle(Submit)", dispatch.To);
        files["Api/Orders.cs"] = "class Orders { int Total() => Policy.Price(); }";
        Check(true);
        files["Api/Controller.cs"] += "\nclass Alternate : MediatR.IRequestHandler<Submit> { public void Handle(Submit message) {} }";
        Assert.Equal(2, Check(true).Links.Count(e => e.Kind == "candidate"));
    }

    [Fact]
    public void ShowsLocalGuardsWithEvidenceWithoutTreatingHelpersAsExceptions()
    {
        const string source = """
            class Order {
              void Validate(int size) {
                if (size < 0) Rule.Throw("order.size", "Invalid input");
                if (size == 0) { throw new ArgumentException(); }
                void Other() { if (size > 3) throw new Exception(); }
                System.Action other = () => { if (size == 1) throw new Exception(); };
              }
            }
            """;
        var graph = analyzer.Analyze(new() { ["Order.cs"] = source });
        var method = graph.Nodes.Single(n => n.Name == "Validate");
        var guards = GuardReader.Read(method, source);
        Assert.Equal(2, guards.Count);
        Assert.Equal(new Guard(3, "size < 0", "Calls Rule.Throw", "order.size"), guards[0]);
        Assert.Equal(new Guard(4, "size == 0", "Throws ArgumentException", null), guards[1]);
        Assert.Empty(GuardReader.Read(method, source.Replace("size < 0", "size <= 0")));
    }
}
