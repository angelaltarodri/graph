using Graph.Domain;
using Graph.Core.Analysis;
using Graph.Infrastructure.Repositories;
using Xunit;

namespace Graph.Tests;

public class AnalyzerTests
{
    /// <summary>Links calls across Graph projects</summary>
    [Fact]
    public void MapsOwnCode()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var files = SourceReader.Local(path).Files;
        var graph = new GraphAnalyzer().Analyze(files, PackageMetadata.Discover(path, files.Keys));
        var analyze = graph.Nodes.Single(n => n.Name == "Analyze" && n.Detail == "GraphAnalyzer");
        var test = graph.Nodes.Single(n => n.Name == nameof(MapsOwnCode));
        var scan = graph.Nodes.Single(n => n.Name == "Index" && n.Detail == "ScanService");
        Assert.Contains(graph.Links, e => e.From == test.Id && e.To == analyze.Id && e.Kind == "tests");
        Assert.Contains(graph.Links, e => e.From == scan.Id && e.To == analyze.Id && e.Kind == "calls");
        var names = graph.Nodes.ToDictionary(n => n.Id, n => n.Name);
        Assert.Equal(["ReadProjects", "BindSymbols", "ConnectCalls", "Remember"],
            graph.Links.Where(e => e.From == analyze.Id).Select(e => names[e.To]));
        Assert.Contains(graph.Nodes, n => n.Kind == "package" && n.Name == "xunit");
        Assert.Contains(graph.Links, e => e.Kind == "uses" && e.To.StartsWith("pkg:Microsoft.CodeAnalysis.CSharp@"));
        var view = Assert.Single(graph.Nodes, n => n.Endpoint == "GET /api/{repo}/view");
        var open = graph.Nodes.Single(n => n.Detail == "OpenRepository" && n.Name == "Handle");
        Assert.Contains(graph.Links, e => e.From == view.Id && e.To == open.Id && e.Kind == "calls");
        Assert.DoesNotContain(graph.Links, e => e.To == open.Id && e.From != view.Id && e.Kind == "calls");
    }

    /// <summary>Resolves overloaded methods</summary>
    [Fact]
    public void ResolvesOverloads()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["A.cs"] = """
                class A {
                  int Find(int i) => i;
                  int Find(string s) => 2;
                  int Run() => Find("ABC");
                }
                """
        });
        var call = Assert.Single(graph.Links);
        Assert.Equal(4, call.Line);
        Assert.Equal(3, graph.Nodes.Single(n => n.Id == call.To).Line);
    }

    /// <summary>Maps files to their nested folders</summary>
    [Fact]
    public void MapsFolders()
    {
        var graph = new GraphAnalyzer().Analyze(new() { ["Api/Lib.csproj"] = "<Project/>", ["Api/Models/Core/A.cs"] = "class A {}" });
        var file = graph.Nodes.Single(n => n.Kind == "file");
        var folder = graph.Nodes.Single(n => n.Id == file.Parent);
        Assert.Equal("Core", folder.Name);
        Assert.Equal("Models", graph.Nodes.Single(n => n.Id == folder.Parent).Name);
    }

    /// <summary>Summarizes assertions without guessing outcomes</summary>
    [Fact]
    public void ReadsAssertions()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["Test.cs"] = "class A { [Fact] void Check() { Assert.Equal(1, 2); Assert.NotNull(null); Unknown.Run(); } }"
        });
        var test = Assert.Single(graph.Nodes, n => n.Kind == "test");
        Assert.Equal(["Values match", "A value is present"], test.Checks!);
    }

    /// <summary>Distinguishes a name lookup from a method call</summary>
    [Fact]
    public void IgnoresNameOf()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["Name.cs"] = "class A { string Read() => nameof(Read); }"
        });
        Assert.Empty(graph.Warnings);
        Assert.Empty(graph.Links);
    }

    /// <summary>Preserves recursive calls</summary>
    [Fact]
    public void KeepsRecursion()
    {
        var graph = new GraphAnalyzer().Analyze(new() { ["A.cs"] = "class C { void F(){ F(); Missing(); } }" });
        var call = Assert.Single(graph.Links);
        Assert.Equal(call.From, call.To);
        Assert.NotEmpty(graph.Warnings);
    }

    /// <summary>Labels NUnit and MSTest cases</summary>
    [Fact]
    public void DetectsTestFrameworks()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["Specs.cs"] = "class C { [TestMethod] void SaveOrder() {} [NUnit.Framework.Test] void RejectOrder() {} }"
        });
        Assert.Equal(["Save Order", "Reject Order"], graph.Nodes.Where(n => n.Kind == "test").Select(n => n.Scenario));
    }
}
