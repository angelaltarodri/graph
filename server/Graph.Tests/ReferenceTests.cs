using Graph.Domain;
using Graph.Core.Analysis;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Graph.Tests;

public class ReferenceTests
{
    /// <summary>Finds a call through a linked file without duplicating its declaration</summary>
    [Theory]
    [InlineData("../Shared/Lookup.cs")]
    [InlineData("../Shared/*.cs")]
    public void LinkedCompile(string include)
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["App/App.csproj"] = $"""<Project><ItemGroup><Compile Include="{include}" Link="Lookup.cs" /></ItemGroup></Project>""",
            ["Shared/Shared.csproj"] = "<Project/>",
            ["Shared/Lookup.cs"] = "static class Lookup { public static int Read() => 10; }",
            ["App/A.cs"] = "class A { int Run() => Lookup.Read(); }"
        });
        var read = Assert.Single(graph.Nodes, n => n.Name == "Read");
        Assert.Contains(graph.Links, e => e.To == read.Id && e.Kind == "calls");
        Assert.Empty(graph.Warnings);
    }

    /// <summary>Resolves internal calls from an explicitly trusted test assembly</summary>
    [Fact]
    public void FriendAssembly()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["Specs/Specs.csproj"] = """<Project><ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup></Project>""",
            ["Lib/Lib.csproj"] = """<Project><ItemGroup><InternalsVisibleTo Include="Specs" /></ItemGroup></Project>""",
            ["Lib/Stock.cs"] = "internal static class Stock { internal static int Read() => 42; }",
            ["Specs/ReadTests.cs"] = "class ReadTests { [Fact] void Check() => Stock.Read(); }"
        });
        Assert.Contains(graph.Links, e => e.Kind == "tests");
        Assert.Empty(graph.Warnings);
    }

    /// <summary>Excludes build ordering references from compiler dependencies</summary>
    [Fact]
    public void BuildOnlyReference()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["A/A.csproj"] = """<Project><ItemGroup><ProjectReference Include="../B/B.csproj" ReferenceOutputAssembly="false" /></ItemGroup></Project>""",
            ["B/B.csproj"] = "<Project/>"
        });
        Assert.Empty(graph.Links);
    }

    /// <summary>Follows restored compile dependencies inherited from another project</summary>
    [Fact]
    public void InheritedMetadata()
    {
        var root = Directory.CreateTempSubdirectory("graph-assets-");
        try
        {
            var app = root.CreateSubdirectory("App/obj");
            const string package = "2.9.2";
            File.WriteAllText(Path.Combine(app.FullName, "project.assets.json"), $$$$"""
                {
                  "targets":{"net9.0":{
                    "Shared/1.0.0":{"type":"project","dependencies":{"xunit.assert":"{{{{package}}}}"}},
                    "xunit.assert/{{{{package}}}}":{"type":"package","compile":{"lib/net6.0/xunit.assert.dll":{}}}
                  }},
                  "libraries":{"Shared/1.0.0":{"msbuildProject":"../Shared/Shared.csproj"}}
                }
                """);
            var files = new Dictionary<string, string>
            {
                ["App/App.csproj"] = """<Project><ItemGroup><ProjectReference Include="../Shared/Shared.csproj" /></ItemGroup></Project>""",
                ["Shared/Shared.csproj"] = "<Project/>",
                ["App/App.cs"] = "class A { void Test() => Xunit.Assert.True(true); }"
            };
            var graph = new CodeGraph([], [], []);
            var projects = ProjectReader.ReadProjects(files, graph);
            var assemblies = new Dictionary<string, MetadataReference>();
            var metadata = PackageMetadata.Discover(root.FullName, files.Keys);
            var owners = metadata.References(projects.Single(p => p.Name == "App"), graph, assemblies);
            Assert.Contains("xunit.assert", assemblies.Keys);
            Assert.Empty(owners);
            Assert.Empty(graph.Warnings);
        }
        finally { root.Delete(true); }
    }
}
