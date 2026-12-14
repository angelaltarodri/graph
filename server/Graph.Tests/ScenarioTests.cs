using Graph.Core.Analysis;
using Graph.Domain;
using Xunit;

namespace Graph.Tests;

public class ScenarioTests
{
    static FlowStep[] Decisions(CodeGraph graph, Dictionary<string, string> files, string name) =>
        ControlFlowReader.Read(graph, files, graph.Nodes.Single(n => n.Name == name).Id)
            .Steps.Where(s => s.Rule != null).ToArray();

    static IEnumerable<ScenarioTerm> Terms(ScenarioTerm term)
        => term.Args.SelectMany(Terms).Prepend(term);

    [Theory]
    [InlineData("Air", "Quote", "src/Orders.cs", "flight")]
    [InlineData("Train", "Validate", "Features/Travel/Tickets.cs", "express")]
    public void FollowsBoundStaticHelpersAndRechecksChangedConstants(string type, string action, string file, string code)
    {
        var files = new Dictionary<string, string>
        {
            [file] = $$"""
                class {{type}} {
                    public string Category { get; set; }
                    public int {{action}}(decimal? limit) {
                        var item = new {{type}}();
                        if (Categories.Special(item.Category)) return 2;
                        if (limit is decimal value && value < 5.75m) return 3;
                        return 1;
                    }
                }
                """,
            ["Conditions.cs"] = $$"""
                static class Categories {
                    const string Key = "{{code}}";
                    public static bool Special(string category) => Same(category, Key);
                    static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
                }
                """
        };
        var analyzer = new GraphAnalyzer();
        var session = new AnalysisSession();
        var graph = analyzer.Analyze(files, session: session);
        var rules = Decisions(graph, files, action);
        Assert.Equal(2, rules.Length);
        var first = rules[0].Rule!;
        Assert.Equal("equalsIgnoreCase", first.Test.Op);
        Assert.Equal("state", first.Test.Args[0].Op);
        Assert.Equal("item.Category", first.Test.Args[0].Value);
        Assert.Equal(code, first.Test.Args[1].Value);
        Assert.Equal(2, first.Sources.Count);
        Assert.All(first.Sources, site => Assert.Contains(graph.Nodes, n => n.Id == site.Owner && n.Line == site.Line));
        var second = rules[1].Rule!.Test;
        Assert.Equal("&&", second.Op);
        Assert.Equal(2, Terms(second).Count(t => t.Op == "input" && t.Value == "limit"));
        Assert.Contains(Terms(second), t => t.Op == "number" && t.Value == "5.75");

        files["Conditions.cs"] = files["Conditions.cs"].Replace(code, "standard");
        var edited = Decisions(analyzer.Analyze(files, session: session), files, action);
        var clean = Decisions(analyzer.Analyze(files), files, action);
        Assert.Equal("standard", edited[0].Rule!.Test.Args[1].Value);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(clean), System.Text.Json.JsonSerializer.Serialize(edited));
    }

    [Fact]
    public void DistinguishesParametersFromStoredValuesAndUnsupportedGuards()
    {
        var files = new Dictionary<string, string>
        {
            ["Nested/Flow.cs"] = """
                class Plan {
                    public decimal? Credit { get; set; }
                    bool IsNullOrEmpty(string s) { return false; }
                    bool Check(string name, bool? enabled, Plan plan) {
                        bool allowed = enabled ?? true;
                        if (!allowed) return false;
                        if (string.IsNullOrEmpty(name)) return false;
                        if (IsNullOrEmpty(name)) return false;
                        if (plan.Credit is not null) return true;
                        if (plan.Credit * 2 > 4) return true;
                        return false;
                    }
                }
                """
        };
        var rules = Decisions(new GraphAnalyzer().Analyze(files), files, "Check").Select(s => s.Rule!.Test).ToArray();
        Assert.Equal("??", rules[0].Args[0].Op);
        Assert.Equal("empty", rules[1].Op);
        Assert.Equal("state", rules[2].Op);
        Assert.Equal("not", rules[3].Op);
        Assert.Contains(Terms(rules[3]), t => t.Op == "input" && t.Value == "plan.Credit");
        Assert.Contains(Terms(rules[4]), t => t.Op == "unknown");
    }

    [Fact]
    public void DeepGuardsStayVisibleWithoutExceedingResponseDepth()
    {
        var condition = string.Join(" && ", Enumerable.Repeat("enabled", 50));
        var files = new Dictionary<string, string>
        {
            ["Sample.cs"] = $$"""
                class Sample {
                    void Run(bool enabled) { if ({{condition}}) return; }
                }
                """
        };
        var graph = new GraphAnalyzer().Analyze(files);
        var guard = Assert.Single(Decisions(graph, files, "Run"));
        Assert.Equal("unknown", guard.Rule!.Test.Op);
        Assert.Equal(2, guard.Branches.Count);
        Assert.NotEmpty(System.Text.Json.JsonSerializer.Serialize(guard));
    }

    [Fact]
    public void PreservesOnlyExplicitForwardingAndKeepsCallbacksConditional()
    {
        var files = new Dictionary<string, string>
        {
            ["Example.cs"] = """
                class Jobs {
                    void Send(string email) {}
                    void Schedule(Action a) {}
                    void Submit(string address) {
                        Send(address);
                        Send(email: address);
                        Schedule(() => { if (string.IsNullOrWhiteSpace(address)) return; });
                    }
                }
                """
        };
        var graph = new GraphAnalyzer().Analyze(files);
        var flow = ControlFlowReader.Read(graph, files, graph.Nodes.Single(n => n.Name == "Submit").Id);
        Assert.Equal("address", Assert.Single(flow.Parameters!));
        Assert.Equal("address", Assert.Single(flow.Steps[0].Forwarded!));
        Assert.Null(flow.Steps[1].Forwarded);
        Assert.Null(flow.Steps[2].Rule);
        var inner = Assert.Single(flow.Steps[2].Callback!.Steps, s => s.Rule != null);
        Assert.Equal("input", inner.Rule!.Test.Args[0].Op);
    }
}
