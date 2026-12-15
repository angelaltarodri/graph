using Graph.Core.Analysis;
using Graph.Domain;
using System.Text.Json;
using Xunit;

namespace Graph.Tests;

public class LinqCaptionTests
{
    static ControlFlow Read(CodeGraph graph, Dictionary<string, string> files) =>
        ControlFlowReader.Read(graph, files, graph.Nodes.Single(n => n.Name == "Run").Id);

    static ControlFlow Analyze(string source)
    {
        var files = new Dictionary<string, string> { ["Report.cs"] = source };
        return Read(new GraphAnalyzer().Analyze(files), files);
    }

    [Theory]
    [InlineData("archive", "linkedVolumes", "linked volumes", "Catalog.cs")]
    [InlineData("site", "nearbyStations", "nearby stations", "Weather/Service.cs")]
    public void AsyncLookupListAndIterationKeepTheirSourceAndPaths(string item, string list, string words, string path)
    {
        var files = new Dictionary<string, string>
        {
            ["Extensions.cs"] = """
                namespace Microsoft.EntityFrameworkCore;
                public static class EntityFrameworkQueryableExtensions {
                    public static Task<T> FirstOrDefaultAsync<T>(this IQueryable<T> source, CancellationToken token) => default;
                    public static Task<List<T>> ToListAsync<T>(this IQueryable<T> source, CancellationToken token) => default;
                }
                """,
            [path] = $$"""
                using Microsoft.EntityFrameworkCore;
                class Reader {
                    async Task Run(IQueryable<string> rows, CancellationToken token) {
                        var {{item}} = await rows.Where(r => r != "a  b").FirstOrDefaultAsync(token);
                        if ({{item}} is null) throw new Exception();
                        var {{list}} = await rows.ToListAsync(token);
                        foreach (var entry in {{list}}) Console.WriteLine(entry);
                    }
                }
                """
        };
        var graph = new GraphAnalyzer().Analyze(files);
        Assert.Empty(graph.Warnings);
        var flow = Read(graph, files);
        FlowStep Next(FlowStep from, string label = "Next") =>
            flow.Steps.Single(s => s.Id == from.Branches.Single(b => b.Label == label).To);
        var lookup = flow.Steps.Single(s => s.Id == flow.First);
        Assert.Equal($"Find matching {item}", lookup.Hint?.Title);
        Assert.Equal($"{item} = await rows.Where(r => r != \"a  b\").FirstOrDefaultAsync(token)", lookup.Source);
        Assert.Equal(4, lookup.Line);
        var guard = Next(lookup);
        Assert.Equal(char.ToUpperInvariant(item[0]) + item[1..] + " not found?", guard.Hint?.Title);
        Assert.Equal("throw", Next(guard, "Yes").Kind);
        var load = Next(guard, "No");
        Assert.Equal("Load " + words, load.Hint?.Title);
        var loop = Next(load);
        Assert.Equal($"Any {words} left to process?", loop.Hint?.Title);
        Assert.Equal($"foreach (var entry in {list})", loop.Source);
        Assert.Equal(loop.Id, Next(Next(loop, "Yes")).Id);
        Assert.Equal("exit", Next(loop, "No").Kind);
        Assert.Empty(graph.Store);
    }

    [Fact]
    public void UsesOnlyTheOutermostBoundOperationAndKeepsPredicatePolarity()
    {
        var flow = Analyze("""
            class Report {
                int Run(IQueryable<int> readings, int[] scores) {
                    var positives = readings.Where(n => n > 0);
                    var samples = positives.Select(n => n * 2).ToArray();
                    var winner = Enumerable.SingleOrDefault(scores);
                    var total = scores.Sum();
                    var highScores = scores.Count(n => n > 10);
                    if (!readings.Any()) return 0;
                    if (scores.All(n => n > 0)) return 1;
                    return samples.Count();
                }
            }
            """);
        var titles = flow.Steps.Select(s => s.Hint?.Title).ToArray();
        Assert.Contains("Filter readings", titles);
        Assert.Contains("Load samples", titles);
        Assert.Contains("Find a single matching winner", titles);
        Assert.Contains("Sum scores", titles);
        Assert.Contains("Count matching scores", titles);
        Assert.Contains("Are there no readings?", titles);
        Assert.Contains("Do all scores match?", titles);
        Assert.Contains("Return the number of samples", titles);
    }

    [Fact]
    public void DistinguishesAssignmentsNegationAndTheBodyOfAnUnbracedLoop()
    {
        var flow = Analyze("""
            class Review {
                bool Allowed() => true;
                bool Run(int[] values) {
                    int[] sortedValues;
                    sortedValues = values.OrderByDescending(n => n).ToArray();
                    var complete = !(sortedValues.Any(n => n < 0));
                    if (!Allowed()) return false;
                    if (!(values.Any(n => n > 0))) return false;
                    foreach (var n in sortedValues.Where(n => n > 0)) return values.Contains(n);
                    return !values.All(n => n == 0);
                }
            }
            """);
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Load sorted values");
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Check whether no sorted values match");
        var custom = flow.Steps.Single(s => s.Source == "!Allowed()");
        Assert.False(Assert.Single(custom.Calls).Primary);
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Are there no matching values?");
        var loop = flow.Steps.Single(s => s.Kind == "loop");
        Assert.Equal("Any items left to process?", loop.Hint?.Title);
        var body = flow.Steps.Single(s => s.Id == loop.Branches.Single(b => b.Label == "Yes").To);
        Assert.Equal("return values.Contains(n);", body.Source);
        Assert.Equal("Return whether the value is in values", body.Hint?.Title);
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Return whether any values fail to match");
    }

    [Fact]
    public void LookalikesUnresolvedCallsAndUnrelatedNullChecksStayGeneric()
    {
        var flow = Analyze("""
            class Report {
                Task<string> FirstOrDefaultAsync() => default;
                async Task Run(string[] rows, string other) {
                    var file = await FirstOrDefaultAsync();
                    if (file == null) return;
                    var copy = await rows.Where(s => true).ToListAsync();
                    var page = rows.FirstOrDefault();
                    if (other == null) return;
                    var rank = rows.FirstOrDefault("none");
                    if (rank == null) return;
                    var result = rows.ToList().ToString();
                }
            }
            """);
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "File missing?");
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Other missing?");
        Assert.Contains(flow.Steps, s => s.Hint?.Title == "Rank missing?");
        Assert.DoesNotContain(flow.Steps, s => s.Hint?.Title is "Find matching file" or "Load copy" or "Filter rows" or "Load result");
        Assert.Contains(flow.Steps, s => s.Calls.Any(c => c.Target.Contains("FirstOrDefaultAsync")));
    }

    [Fact]
    public void KeepsTheWholeExpressionAndRebindsAfterRestoringASnapshot()
    {
        var expression = "rows.Where(r => r != \"" + new string('a', 450) + "\")\n            .ToList()";
        var files = new Dictionary<string, string>
        {
            ["Report.cs"] = $"class Report {{ void Run(string[] rows) {{ var names = {expression}; }} }}",
            ["Other.cs"] = "class Other { int Size(int[] values) => values.Count(); }"
        };
        var analyzer = new GraphAnalyzer();
        var graph = analyzer.Analyze(files);
        var saved = JsonSerializer.Deserialize<CodeGraph>(JsonSerializer.Serialize(graph))!;
        var step = Assert.Single(Read(saved, files).Steps, s => s.Kind == "action");
        Assert.Equal("Load names", step.Hint?.Title);
        Assert.Equal("names = " + expression, step.Source);
        var session = new AnalysisSession();
        session.Restore(files, saved, null);
        files["Report.cs"] = files["Report.cs"].Replace("var names", "var name").Replace("ToList()", "FirstOrDefault()");
        var updated = analyzer.Analyze(files, session: session);
        Assert.Equal(1, session.ReusedFiles);
        var clean = analyzer.Analyze(files);
        Assert.Equal(clean.Hints.ToArray(), updated.Hints.ToArray());
        Assert.Contains(Read(updated, files).Steps, s => s.Hint?.Title == "Find matching name");
        Assert.Equal(JsonSerializer.Serialize(Read(clean, files)), JsonSerializer.Serialize(Read(updated, files)));
    }
}
