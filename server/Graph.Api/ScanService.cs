using Graph.Api.Storage;
using Graph.Core;
using Graph.Core.Analysis;
using Graph.Core.Repositories;
using Graph.Core.Testing;

namespace Graph.Api;

public sealed class ScanService(Catalog catalog, RepositoryMonitor monitor, GraphAnalyzer analyzer)
{
    private readonly object scanLock = new();
    const string AnalyzerVersion = "5";
    public object View(Repo repo, string? rev)
    {
        lock (scanLock)
        {
            var local = string.IsNullOrEmpty(rev) || rev == "local";
            if (Directory.Exists(repo.Root)) monitor.Watch(repo.Root);
            var s = rev?.StartsWith("s:") == true ? Require(repo, rev[2..]) :
                Index(repo, local ? SourceReader.Local(repo.Root) : SourceReader.AtCommit(repo.Root, rev!));
            if (local) ImportStampedReports(repo, s);
            var remote = SourceReader.GitHub(repo.Root);
            return new
            {
                s.Id,
                s.At,
                s.Fingerprint,
                s.Branch,
                s.Commit,
                s.Graph.Nodes,
                s.Graph.Links,
                s.Graph.Warnings,
                revisions = SourceReader.Versions(repo.Root).Concat(catalog.History(repo.Id)),
                notes = catalog.Notes(repo.Id),
                runs = catalog.Runs(repo.Id),
                github = remote,
                matchesCommit = remote != null && s.Commit != null && (!local && !rev!.StartsWith("s:")
                    || MatchesCommit(repo.Root, s))
            };
        }
    }

    static bool MatchesCommit(string root, Snapshot snapshot)
    {
        try { return snapshot.Fingerprint == SourceReader.AtCommit(root, snapshot.Commit!).Fingerprint; }
        catch (ArgumentException) { return false; } // The checkout can outlive a Git object.
    }

    Snapshot Index(Repo repo, SourceSet input)
    {
        var fingerprint = input.Fingerprint;
        var metadata = PackageMetadata.Discover(repo.Root, input.Files.Keys);
        var key = Hash.Of($"{AnalyzerVersion}|{metadata.Signature}|{fingerprint}|{input.Commit}|{input.Branch}");
        if (catalog.Load(repo.Id, key) is Snapshot cached) return cached;
        var graph = analyzer.Analyze(input.Files, metadata);
        var snapshot = new Snapshot(key, fingerprint, input.Commit, input.Branch, DateTimeOffset.UtcNow, graph, input.Files);
        catalog.Save(repo.Id, snapshot);
        return snapshot;
    }

    void ImportStampedReports(Repo repo, Snapshot s)
    {
        string folder = Path.Combine(repo.Root, "TestResults");
        if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget != null) return;
        var existing = catalog.Runs(repo.Id).Select(r => r.Id).ToHashSet();
        foreach (var stamp in Directory.EnumerateFiles(folder, "*.trx.sha256").OrderDescending().Take(20))
        {
            var file = stamp[..^7];
            if (new FileInfo(stamp).LinkTarget != null || new FileInfo(file).LinkTarget != null ||
                !File.Exists(file) || new FileInfo(file).Length > 25_000_000) continue;
            var data = File.ReadAllText(stamp).Trim().Split(' ');
            if (data.Length != 2 || data[0] != s.Fingerprint) continue;
            var xml = File.ReadAllText(file);
            if (existing.Contains(Hash.Of(xml)) || Hash.Of(xml) != data[1]) continue;
            try { catalog.Record(repo.Id, TrxReader.Read(xml, s.Graph, s.Fingerprint, "Local · fingerprint")); }
            catch (Exception e) when (e is ArgumentException or System.Xml.XmlException)
            { s.Graph.Warnings.Add($"Invalid report · {Path.GetFileName(file)}"); }
        }
    }

    public Snapshot Require(Repo repo, string snapshot) => catalog.Load(repo.Id, snapshot)
        ?? throw new ArgumentException("Version unavailable.");

    public object Source(Repo repo, string snapshot, string id)
    {
        var s = Require(repo, snapshot);
        var node = s.Graph.Nodes.FirstOrDefault(n => n.Id == id);
        if (node == null || !s.Files.TryGetValue(node.Path, out var text)) throw new ArgumentException("Source unavailable.");
        return new { text, node.Path, node.Line, node.End };
    }
}
