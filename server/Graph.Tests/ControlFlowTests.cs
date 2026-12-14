using Graph.Core.Analysis;
using Graph.Domain;
using System.Text.Json;
using Xunit;

namespace Graph.Tests;

public class ControlFlowTests
{
    readonly GraphAnalyzer analyzer = new();

    static ControlFlow Read(CodeGraph graph, Dictionary<string, string> files, string method)
    {
        var owner = graph.Nodes.Single(n => n.Kind == "method" && n.Name == method);
        var flow = ControlFlowReader.Read(graph, files, owner.Id);
        Assert.Equal(owner.Id, flow.Owner);
        Assert.Equal(flow.Steps.Count, flow.Steps.Select(s => s.Id).Distinct().Count());
        foreach (var step in flow.Steps)
        {
            Assert.InRange(step.Line, owner.Line, owner.End);
            Assert.InRange(step.End, step.Line, owner.End);
            foreach (var edge in step.Branches) Assert.Single(flow.Steps, s => s.Id == edge.To);
        }
        return flow;
    }

    ControlFlow Method(string source)
    {
        var files = new Dictionary<string, string> { ["src/Actions.cs"] = source };
        return Read(analyzer.Analyze(files), files, "Run");
    }

    static FlowStep First(ControlFlow flow) => flow.Steps.Single(s => s.Id == flow.First);
    static FlowStep Follow(ControlFlow flow, FlowStep step, string branch = "Next") =>
        flow.Steps.Single(s => s.Id == step.Branches.Single(b => b.Label == branch).To);

    [Theory]
    [InlineData("Reservation", "Allocate", "Release")]
    [InlineData("Message", "Publish", "Defer")]
    public void PreservesNestedRejectionAlternativeAndJoin(string type, string accept, string alternate)
    {
        var flow = Method($$"""
            class {{type}} {
                void {{accept}}() {}
                void {{alternate}}() {}
                int Run(bool enabled, int quantity) {
                    if (enabled) {
                        if (quantity < 1) throw new ArgumentException();
                        {{accept}}();
                    } else {{alternate}}();
                    return quantity;
                }
            }
            """);
        var start = First(flow);
        Assert.Equal(("decision", "enabled", 5), (start.Kind, start.Label, start.Line));
        var nested = Follow(flow, start, "Yes");
        var error = Follow(flow, nested, "Yes");
        Assert.Equal("throw", error.Kind);
        Assert.Empty(error.Branches);
        var yes = Follow(flow, nested, "No");
        var no = Follow(flow, start, "No");
        Assert.Equal(accept, yes.Label);
        Assert.Equal(alternate, no.Label);
        var join = Follow(flow, yes);
        Assert.Equal(join.Id, Follow(flow, no).Id);
        Assert.Equal("return", join.Kind);
        Assert.Empty(join.Branches);
        Assert.Empty(flow.Warnings);
    }

    [Theory]
    [InlineData("Passport", "Permit", "Issue")]
    [InlineData("Ticket", "Seat", "Reserve")]
    public void DescriptionsUseSourceIdentifiersAndPreserveNestedDecisions(string entity, string field, string action)
    {
        var flow = Method($$"""
            class {{entity}} {
                public bool Active;
                public {{entity}} {{field}};
                void {{action}}() {}
                void Run({{entity}} item) {
                    var record = new {{entity}} { Active = false };
                    if (item.{{field}} is not null) {
                        if (!item.Active) throw new Exception();
                        record.{{field}} = new {{entity}}();
                        {{action}}();
                    }
                }
            }
            """);
        var first = First(flow);
        Assert.Equal($"Prepare {entity.ToLowerInvariant()} · active = false", first.Hint?.Title);
        var decision = Follow(flow, first);
        Assert.Equal($"{field} provided?", decision.Hint?.Title);
        var inner = Follow(flow, decision, "Yes");
        Assert.Equal("throw", Follow(flow, inner, "Yes").Kind);
        var set = Follow(flow, inner, "No");
        Assert.Equal($"Assign {field.ToLowerInvariant()}", set.Hint?.Title);
        Assert.Equal($"Call {action.ToLowerInvariant()}", Follow(flow, set).Hint?.Title);
    }

    [Fact]
    public void ANameAloneOnlyDescribesACall()
    {
        var flow = Method("class A { void SaveChanges() {} void Run() { SaveChanges(); } }");
        Assert.Equal("invoke", First(flow).Hint?.Role);
        Assert.Equal("action", First(flow).Kind);
    }

    [Fact]
    public void KeepsSeparateCallsOnOneLineAndPrunesCodeAfterAnEarlyReturn()
    {
        var flow = Method("""
            class Meter {
                void Mark() {}
                void Run(bool stop) { Mark(); if (stop) return; Mark(); return; Mark(); }
            }
            """);
        var first = First(flow);
        var test = Follow(flow, first);
        Assert.Empty(Follow(flow, test, "Yes").Branches);
        var last = Follow(flow, test, "No");
        Assert.NotEqual(first.Id, last.Id);
        Assert.Equal(Assert.Single(first.Calls), Assert.Single(last.Calls));
        Assert.Equal(2, flow.Steps.Sum(n => n.Calls.Count));
    }

    [Fact]
    public void DistinguishesExplicitThrowsFromMisleadingNamesAndConditionalHelpers()
    {
        var flow = Method("""
            class Mail {
                static void Reject() { var reason = "invalid"; throw new Exception(reason); }
                static void Throw() { }
                static void Maybe(bool flag) { if (flag) throw new Exception(); }
                static async Task FailLater() { throw new Exception(); }
                void Run(bool flag) { Throw(); Maybe(flag); FailLater(); if (flag) Reject(); }
            }
            """);
        var call = First(flow);
        Assert.Equal("Throw", call.Label);
        var branch = Follow(flow, Follow(flow, Follow(flow, call)));
        var error = Follow(flow, branch, "Yes");
        Assert.Equal("exceptionCall", error.Kind);
        Assert.Single(error.Calls);
        Assert.Empty(error.Branches);
        Assert.Equal("exit", Follow(flow, branch, "No").Kind);
    }

    [Fact]
    public void PreservesIterationContinueBreakAndReturnTargets()
    {
        var flow = Method("""
            class Reader {
                int Run(int[] values) {
                    foreach (var value in values) {
                        if (value == 0) continue;
                        if (value < 0) break;
                        return value;
                    }
                    return -1;
                }
            }
            """);
        var loop = First(flow);
        var test = Follow(flow, loop, "Yes");
        Assert.Equal(loop.Id, Follow(flow, Follow(flow, test, "Yes")).Id);
        var inner = Follow(flow, test, "No");
        Assert.Equal(Follow(flow, loop, "No").Id, Follow(flow, Follow(flow, inner, "Yes")).Id);
        Assert.Equal("Return value", Follow(flow, inner, "No").Label);
    }

    [Fact]
    public void ForContinueRunsIncrementBeforeTestingAgain()
    {
        var flow = Method("class A { void Run() { for (int i=0;i<5;i++) { continue; } } }");
        var head = Follow(flow, First(flow));
        var inc = Follow(flow, Follow(flow, head, "Yes"));
        Assert.Equal("i++", inc.Label);
        Assert.Equal(head.Id, Follow(flow, inc).Id);
        Assert.Equal("exit", Follow(flow, head, "No").Kind);
    }

    [Fact]
    public void ShowsSwitchAndExpressionBodyAlternatives()
    {
        var flow = Method("class A { int Run(int i) { switch(i) { case 1: case 2: return 0; default: break; } return i; } }");
        var key = First(flow);
        Assert.Equal("switch", key.Kind);
        Assert.Equal(Follow(flow, key, "case 1").Id, Follow(flow, key, "case 2").Id);
        Assert.Equal("Return i", Follow(flow, Follow(flow, key, "default")).Label);
        flow = Method("class A { int Run(int i) => i < 0 ? throw new Exception() : i; }");
        Assert.Equal("throw", Follow(flow, First(flow), "Yes").Kind);
        Assert.Equal("return", Follow(flow, First(flow), "No").Kind);
    }

    [Fact]
    public void StopsAtUnmodeledTransfersAndExcludesNestedFunctions()
    {
        var flow = Method("""
            class A {
                void Run() {
                    void Nested() { if (true) throw new Exception(); }
                    Action f = () => Nested();
                    try { Nested(); } finally { Nested(); }
                    Nested();
                }
            }
            """);
        Assert.Single(flow.Warnings);
        Assert.Empty(First(flow).Calls);
        var stop = Follow(flow, First(flow));
        Assert.Equal("unknown", stop.Kind);
        Assert.Empty(stop.Branches);
        Assert.DoesNotContain(flow.Steps, n => n.Kind == "decision");
    }

    [Fact]
    public void PreservesBoundDispatchAndNeverSilentlyPicksAnAmbiguousTarget()
    {
        var files = new Dictionary<string, string> { ["Input.cs"] = """
            namespace MediatR {
                public interface ISender { void Send(object message); }
                public interface IRequestHandler<T> { void Handle(T message); }
            }
            class SendLetter {}
            class Api { public void Run(MediatR.ISender bus) => bus.Send(new SendLetter()); }
            class First : MediatR.IRequestHandler<SendLetter> { public void Handle(SendLetter m) {} }
            """ };
        var entry = First(Read(analyzer.Analyze(files), files, "Run"));
        Assert.Single(entry.Calls, c => c.Kind == "dispatch");
        Assert.Single(entry.Calls, c => c.Kind == "calls");
        files["Other.cs"] = "class Other : MediatR.IRequestHandler<SendLetter> { public void Handle(SendLetter m) {} }";
        var choices = First(Read(analyzer.Analyze(files), files, "Run")).Calls;
        Assert.Equal(2, choices.Count(c => c.Kind == "candidate"));
        Assert.DoesNotContain(choices, c => c.Kind == "dispatch");
    }

    [Fact]
    public void ReplacesEditedBranchAndKeepsEarlierSnapshotReadable()
    {
        const string path = "Parser.cs";
        var original = new Dictionary<string, string> {
            [path] = "class Parser { int Run(int n) { if (n == 0) return 0; return 10 / n; } }",
            ["Shared.cs"] = "class Other {}"
        };
        var session = new AnalysisSession();
        var before = analyzer.Analyze(original, session: session);
        var changed = new Dictionary<string, string>(original) {
            [path] = original[path].Replace("n == 0) return 0;", "n <= 0) throw new ArgumentException();")
        };
        var after = analyzer.Analyze(changed, session: session);
        Assert.True(session.ReusedFiles > 0);
        var updated = Read(after, changed, "Run");
        var saved = Read(before, original, "Run");
        Assert.Equal("Return 0", Follow(saved, First(saved), "Yes").Label);
        Assert.Equal("throw", Follow(updated, First(updated), "Yes").Kind);
        Assert.Equal("n <= 0", First(updated).Label);
        Assert.Equal(JsonSerializer.Serialize(Read(analyzer.Analyze(changed), changed, "Run")), JsonSerializer.Serialize(updated));
    }

    [Fact]
    public void RechecksHelpersInTheSelectedSnapshotAndMatchesCleanAnalysis()
    {
        var sources = new Dictionary<string, string>
        {
            ["Call.cs"] = "class A { void Run() { Policy.Check(); } }",
            ["Rules.cs"] = "static class Policy { public static void Check() { } }"
        };
        var session = new AnalysisSession();
        var before = analyzer.Analyze(sources, session: session);
        Assert.Equal("action", First(Read(before, sources, "Run")).Kind);
        var changed = new Dictionary<string, string>(sources) {
            ["Rules.cs"] = "static class Policy { public static void Check() { throw new Exception(); } }"
        };
        var graph = analyzer.Analyze(changed, session: session);
        Assert.True(session.ReusedFiles > 0);
        var flow = Read(graph, changed, "Run");
        Assert.Equal("exceptionCall", First(flow).Kind);
        Assert.Equal(JsonSerializer.Serialize(Read(analyzer.Analyze(changed), changed, "Run")), JsonSerializer.Serialize(flow));
        Assert.Equal("action", First(Read(before, sources, "Run")).Kind);
    }
}
