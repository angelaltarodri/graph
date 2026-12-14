using Graph.Infrastructure.Storage;
using Graph.Domain;
using Graph.Infrastructure.Repositories;
using Xunit;

namespace Graph.Tests;

public class StorageTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("graph-").FullName;

    /// <summary>Restores snapshots and notes on restart</summary>
    [Fact]
    public void PersistsState()
    {
        var db = new Catalog(dir, dir);
        var space = db.AddSpace("Purchasing");
        var repo = db.AddRepo(space, dir);
        db.Save(repo, new Snapshot("version", "abc", null, null, DateTimeOffset.Now, new([], [], []), new() { ["File.cs"] = "test" }));
        db.Annotate(repo, new Note("m", "Rule", "Note", "a"));
        db.Record(repo, new TestRun("id", DateTimeOffset.Now, "abc", "TRX", [], 0));
        var reopened = new Catalog(dir, dir);
        Assert.Equal("test", reopened.Load(repo, "version")!.Files["File.cs"]);
        Assert.Equal("Rule", Assert.Single(reopened.Notes(repo)).Label);
        Assert.Single(reopened.Runs(repo));
        Assert.Empty(reopened.Notes("self"));
        Assert.Null(reopened.Load("self", "version"));
    }

    /// <summary>Skips build output and symlinks</summary>
    [Fact]
    public void ExcludesBuildOutput()
    {
        Directory.CreateDirectory(Path.Combine(dir, "obj"));
        File.WriteAllText(Path.Combine(dir, "obj", "Generated.cs"), "class C {}");
        var file = Path.Combine(dir, "Real.cs");
        File.WriteAllText(file, "class Real {}");
        File.CreateSymbolicLink(Path.Combine(dir, "alias.cs"), file);
        Assert.Equal("Real.cs", Assert.Single(SourceReader.Local(dir).Files).Key);
    }

    /// <summary>Detects edits on the same branch</summary>
    [Fact]
    public void DetectsChanges()
    {
        var file = Path.Combine(dir, "Demo.cs");
        File.WriteAllText(file, "class A {}");
        var before = SourceReader.Local(dir);
        File.WriteAllText(file, "class B {}");
        Assert.NotEqual(before.Fingerprint, SourceReader.Local(dir).Fingerprint);
    }

    /// <summary>Preserves fingerprints across file ordering</summary>
    [Fact]
    public void StableHash()
    {
        var a = new SourceSet(new() { ["a"] = "x", ["b"] = "z" }, null, null);
        var b = new SourceSet(new() { ["b"] = "z", ["a"] = "x" }, null, "feature");
        Assert.Equal(a.Fingerprint, b.Fingerprint);
    }

    public void Dispose() => Directory.Delete(dir, true);
}
