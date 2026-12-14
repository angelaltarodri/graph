using Graph.Infrastructure.Storage;
using Graph.Core.Analysis;
using Graph.Infrastructure.Repositories;
using Xunit;

namespace Graph.Tests;

public sealed class ProfileTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("graph-profile-").FullName;

    /// <summary>Leaves migration history out of every analysis profile</summary>
    [Fact]
    public void ExcludesSchemaHistory()
    {
        foreach (var mode in new[] { "application", "application-tests", "custom" })
        {
            var profile = new AnalysisProfile(mode, []).Validate();
            Assert.False(profile.Includes("server/Migrations/Old.Designer.cs"));
            Assert.False(profile.Includes("server/Db.Migrations/2025_Changes.cs"));
            Assert.False(profile.Includes("src/Model/AppModelSnapshot.cs"));
            Assert.True(profile.Includes("src/Model/OrderConfiguration.cs"));
        }
    }

    /// <summary>Preserves tests by default and scopes local reads to the profile</summary>
    [Fact]
    public void ScopesLocalRead()
    {
        foreach (var path in new[] { "Tests/StockTests.cs", "Model/Stock.cs", "Model2/Price.cs", "Migrations/Old.cs" })
        {
            var file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "class A {}");
        }
        Assert.Equal(3, SourceReader.Local(root).Files.Count);
        Assert.Equal(2, SourceReader.Local(root, new("application", [])).Files.Count);
        var custom = new AnalysisProfile("custom", ["Model/", "Tests/StockTests.cs"]).Validate();
        Assert.Equal("Model2/Price.cs", Assert.Single(SourceReader.Local(root, custom).Files).Key);
        Assert.Throws<ArgumentException>(() => new AnalysisProfile("custom", ["../outside"]).Validate());
    }

    /// <summary>Retains each repository profile after restarting Graph</summary>
    [Fact]
    public void SavesScope()
    {
        var db = new Catalog(root, root);
        db.SetProfile("self", new("custom", ["archive"]));
        var restored = new Catalog(root, root).Profile("self");
        Assert.False(restored.Includes("archive/Past.cs"));
        Assert.Equal("application-tests", db.Profile("other").Mode);
    }

    /// <summary>Honors literal and subtree exclusions in project files</summary>
    [Fact]
    public void ExcludesLegacySource()
    {
        var graph = new GraphAnalyzer().Analyze(new()
        {
            ["App.csproj"] = """<Project><ItemGroup><Compile Remove="Legacy/**/*.cs;Old.cs" /></ItemGroup></Project>""",
            ["Legacy/Duplicate.cs"] = "class A {}",
            ["Old.cs"] = "class B {}",
            ["Current.cs"] = "class Active {}"
        });
        Assert.Equal("Active", Assert.Single(graph.Nodes, n => n.Kind == "type").Name);
    }
    public void Dispose() => Directory.Delete(root, true);
}
