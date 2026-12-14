using Graph.Api.Features.Navigation;
using Graph.Core.Analysis;
using Graph.Domain;
using Graph.Infrastructure.Storage;
using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Graph.Tests;

public class ArchitectureTests
{
    [Fact]
    public void KeepsTheDomainFreeOfHostCompilerAndStorageDependencies()
    {
        var domain = typeof(CodeGraph).Assembly;
        Assert.Same(domain, typeof(DatabaseLineage).Assembly);
        Assert.All(domain.GetReferencedAssemblies(), r => Assert.StartsWith("System.", r.Name));
        var project = Path.Combine(AppContext.BaseDirectory, "../../../../Graph.Domain/Graph.Domain.csproj");
        Assert.DoesNotContain(XDocument.Load(project).Descendants(),
            e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "FrameworkReference");
    }

    [Fact]
    public void AnalyzerAndStorageAreIndependentAdapters()
    {
        var analyzer = References(typeof(GraphAnalyzer).Assembly);
        var storage = References(typeof(Catalog).Assembly);
        Assert.Contains("Graph.Domain", analyzer);
        Assert.Contains("Graph.Domain", storage);
        Assert.DoesNotContain(analyzer, name => name is "Graph.Api" or "Graph.Infrastructure" or "Microsoft.Data.Sqlite"
            || name.StartsWith("Microsoft.AspNetCore."));
        Assert.DoesNotContain(storage, name => name is "Graph.Api" or "Graph.Core"
            || name.StartsWith("Microsoft.CodeAnalysis"));
    }

    [Fact]
    public void ProjectsLineageWithoutACompilerOrFramework()
    {
        var data = DatabaseLineage.Resolve([
            new StoreFact("mapper", "records.Delivery", "map", 7, "deliveries"),
            new StoreFact("submit", "records.Delivery", "insert", 25, "save", Condition: "confirmed"),
            new StoreFact("other", "missing", "read", 10, "fetch")
        ]);
        var mapping = Assert.Single(data.Tables);
        var write = Assert.Single(data.Accesses);
        Assert.Equal(new TableAccess("submit", mapping.Id, "insert", 25, "save", "confirmed"), write);
        Assert.Equal(1, data.Unmapped);
        Assert.Empty(data.Saves);
    }

    [Fact]
    public void ReadsStoredEvidenceWithoutAWorkingTreeOrAnalysisSession()
    {
        var root = Directory.CreateTempSubdirectory("graph-query-");
        try
        {
            var db = new Catalog(root.FullName, Path.Combine(root.FullName, "missing"));
            var repo = db.Find("self");
            var graph = new CodeGraph([], [], []);
            graph.Store.Add(new("mapping", "Item", "map", 1, "items"));
            db.Save(repo.Id, new Snapshot("one", "f", null, null, DateTimeOffset.UtcNow, graph, []));
            var query = new SnapshotReader(db);
            Assert.Equal("items", Assert.Single(query.Lineage(repo, "one").Tables).Name);
            Assert.Throws<ArgumentException>(() => query.Require(repo, "absent"));
            Assert.Single(db.History(repo.Id));
            Assert.Empty(db.Runs(repo.Id));
            Assert.False(Directory.Exists(repo.Root));
        }
        finally { root.Delete(true); }
    }

    static string[] References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(r => r.Name!).ToArray();
}
