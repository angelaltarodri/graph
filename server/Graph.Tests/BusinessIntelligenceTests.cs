using Graph.Core.Analysis;
using Graph.Domain;
using Xunit;

namespace Graph.Tests;

public class BusinessIntelligenceTests
{
    static ControlFlow Read(string text, string method = "Run")
    {
        var files = new Dictionary<string, string> { ["Example.cs"] = text };
        var graph = new GraphAnalyzer().Analyze(files);
        return ControlFlowReader.Read(graph, files, graph.Nodes.Single(n => n.Name == method).Id);
    }

    static FlowStep Follow(ControlFlow flow, FlowStep step, string path = "Next") =>
        flow.Steps.Single(s => s.Id == step.Branches.Single(b => b.Label == path).To);

    [Theory]
    [InlineData("Booking", "Reference", "Allocate")]
    [InlineData("Parcel", "Tag", "Dispatch")]
    public void PreservesInitializerOrderAndSeparatesCallSites(string entity, string field, string finish)
    {
        var source = $$"""
            enum Kind { {{entity}} }
            enum State { Open }
            class Record {
                public Kind Kind;
                public State Status;
                public string Before, {{field}}, After;
                static string Load() => "";
                static string Check(string code) { if (code == "") throw new ArgumentException(); return code; }
                static void {{finish}}(Record item) {}
                void Run(string input) {
                    var item = new Record {
                        Kind = Kind.{{entity}},
                        Status = State.Open,
                        Before = Load(),
                        {{field}} = input is {} key
                            ? Check(key)
                            : throw new ArgumentException(),
                        After = Load()
                    };
                    {{finish}}(item);
                }
            }
            """;
        var flow = Read(source);
        var before = flow.Steps.Single(s => s.Id == flow.First);
        var decision = Follow(flow, before);
        Assert.Equal("decision", decision.Kind);
        Assert.Equal("Input provided?", decision.Hint?.Title);
        Assert.Equal("!=", decision.Rule!.Test.Op);
        var rejected = Follow(flow, decision, "No");
        Assert.Equal("throw", rejected.Kind);
        Assert.Empty(rejected.Branches);
        var accepted = Follow(flow, decision, "Yes");
        Assert.True(Assert.Single(accepted.Calls).ValidationCandidate);
        var tail = Follow(flow, accepted);
        Assert.Equal("Create open " + entity.ToLowerInvariant(), tail.Hint?.Title);
        Assert.Contains(finish, Follow(flow, tail).Source);
        Assert.Single(before.Calls);
        Assert.Single(tail.Calls);
        Assert.Empty(decision.Calls);
        var ordered = new[] { before, decision, accepted, rejected, tail };
        for (int i = 0; i < ordered.Length; i++)
        {
            var s = ordered[i];
            Assert.Equal(s.Source, source[s.StartOffset!.Value..s.EndOffset!.Value].Trim());
            if (i > 0) Assert.True(ordered[i - 1].EndOffset <= s.StartOffset);
        }
    }

    [Theory]
    [InlineData("=> Ok(await sender.Send(new Booking()));")]
    [InlineData("{ return Ok(await sender.Send(new Booking())); }")]
    public void SeparatesAwaitedDispatchFromHttpResult(string body)
    {
        var flow = Read($$"""
            using Microsoft.AspNetCore.Mvc;
            namespace MediatR {
                public interface ISender { Task<int> Send(object input); }
                public interface IRequestHandler<T> { void Handle(T message); }
            }
            record Booking;
            class Handler : MediatR.IRequestHandler<Booking> { public void Handle(Booking b) {} }
            class BookingController : ControllerBase {
                [HttpPost] public async Task<IActionResult> Run(MediatR.ISender sender) {{body}}
            }
            """);
        var call = flow.Steps.Single(s=>s.Id==flow.First);
        Assert.True(Assert.Single(call.Calls,c=>c.Kind=="dispatch").Primary);
        var response=Follow(flow,call);
        Assert.Equal("Return HTTP 200 OK", response.Hint?.Title);
        Assert.Empty(response.Calls);
        Assert.Empty(response.Branches);
    }

    [Fact]
    public void NestedValuesJoinOnceAndNullCoalescingCanExit()
    {
        var flow = Read("""
            class Gate {
                string Run(bool a, bool b, string raw) {
                    var code = a ? (b ? "one" : "two") : throw new Exception();
                    code = raw ?? throw new ArgumentNullException();
                    return code;
                }
            }
            """);
        var first = flow.Steps.Single(s => s.Id == flow.First);
        Assert.Equal("throw", Follow(flow, first, "No").Kind);
        var other = Follow(flow, first, "Yes");
        var joined = Follow(flow, Follow(flow, other, "Yes"));
        Assert.Same(joined, Follow(flow, Follow(flow, other, "No")));
        Assert.Equal("==", joined.Rule!.Test.Op);
        Assert.Equal("throw", Follow(flow, joined, "Yes").Kind);
        Assert.Equal("return", Follow(flow, Follow(flow, joined, "No")).Kind);
    }

    [Fact]
    public void DoesNotExpandDeferredLambdaOrUnawaitedValidator()
    {
        var flow = Read("""
            class Area {
                static async Task EnsureAsync(bool flag) { if (flag) throw new Exception(); await Task.Yield(); }
                public virtual void Validate(bool flag) { if (flag) throw new Exception(); }
                void Run(bool flag) {
                    Func<int> delayed = () => flag ? 1 : throw new Exception();
                    var pending = EnsureAsync(flag);
                    Validate(flag);
                }
            }
            """);
        Assert.DoesNotContain(flow.Steps, s => s.Kind is "decision" or "throw");
        var calls = flow.Steps.SelectMany(s => s.Calls).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, c => Assert.False(c.ValidationCandidate));
    }

    [Fact]
    public void RequiredValuesUseAnExplicitEmptyListAndRejectInterveningMutations()
    {
        const string source = """
            class Example {
                void Run(int? desk, long? permit) {
                    var issues = new List<string>();
                    if (!desk.HasValue) issues.Add("desk");
                    if (!permit.HasValue) issues.Add("permit");
                    if (issues.Count > 0) throw new Exception();
                }
            }
            """;
        var final = Read(source).Steps.Single(s => s.Source == "issues.Count > 0");
        Assert.Equal("||", final.Rule!.Test.Op);
        Assert.All(final.Rule.Test.Args, test => Assert.Equal("presence", test.Args[0].Args[0].Type));
        var changed = Read(source.Replace("if (issues", "issues.Clear(); if (issues"));
        Assert.DoesNotContain(changed.Steps, s => s.Rule?.Test.Op == "||");
    }

    [Fact]
    public void RebindingAndRefreshMatchFreshConditionalFlows()
    {
        var files = new Dictionary<string, string>
        {
            ["Policy.cs"] = "static class Policy { public static int Check(int n) { if(n<0) throw new Exception(); return n; } }",
            ["Run.cs"] = "class Job { int Run(int n, bool use) { var result = use ? Policy.Check(n) : 0; return result; } }"
        };
        var analyzer = new GraphAnalyzer();
        var session = new AnalysisSession();
        ControlFlow Project(CodeGraph graph) => ControlFlowReader.Read(graph, files, graph.Nodes.Single(n=>n.Name=="Run").Id);
        Assert.Contains(Project(analyzer.Analyze(files, session: session)).Steps, s=>s.Calls.Any(c=>c.ValidationCandidate));
        files["Run.cs"] = files["Run.cs"].Replace("Policy.Check(n)", "n");
        var updated = Project(analyzer.Analyze(files, session: session));
        Assert.Equal(1, session.ReusedFiles);
        Assert.Empty(updated.Steps.SelectMany(s=>s.Calls));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(Project(analyzer.Analyze(files))), System.Text.Json.JsonSerializer.Serialize(updated));
    }
}
