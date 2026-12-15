using Graph.Core.Analysis;
using Graph.Domain;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Navigation;

public sealed class SnapshotReader(Catalog catalog)
{
    // Readers use an immutable cache entry and never start a scan.
    private sealed record Cached(string Repo, Snapshot Data);
    private volatile Cached? recent;

    internal void Remember(Repo repo, Snapshot snapshot) => recent = new(repo.Id, snapshot);

    public Snapshot Require(Repo repo, string snapshot)
    {
        if (recent is { } last && last.Repo == repo.Id && last.Data.Id == snapshot) return last.Data;
        return catalog.Load(repo.Id, snapshot) ?? throw new ArgumentException("Version unavailable.");
    }

    public ModuleMap Modules(Repo repo, string snapshot, string project) =>
        FunctionalModules.Read(Require(repo, snapshot).Graph, project);

    public DatabaseLineage Lineage(Repo repo, string snapshot) =>
        DatabaseLineage.Resolve(Require(repo, snapshot).Graph.Store);

    public ControlFlow Flow(Repo repo, string snapshot, string id)
    {
        var version = Require(repo, snapshot);
        return ControlFlowReader.Read(version.Graph, version.Files, id);
    }

    private (Node Node, string Text) Declaration(Repo repo, string snapshot, string id)
    {
        var s = Require(repo, snapshot);
        var node = s.Graph.Nodes.FirstOrDefault(n => n.Id == id);
        if (node == null || !s.Files.TryGetValue(node.Path, out var text)) throw new ArgumentException("Source unavailable.");
        return (node, text);
    }

    public List<Guard> Guards(Repo repo, string snapshot, string id)
    {
        var (node, text) = Declaration(repo, snapshot, id);
        return GuardReader.Read(node, text);
    }

    public object Source(Repo repo, string snapshot, string id)
    {
        var (node, text) = Declaration(repo, snapshot, id);
        return new { text, node.Path, node.Line, node.End };
    }
}
