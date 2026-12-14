using System.Diagnostics;
using System.Text;
using Graph.Api.Storage;
using Graph.Core;
using Graph.Core.Analysis;
using Graph.Core.Repositories;
using Graph.Core.Testing;

namespace Graph.Api;

public sealed class ScanService(Catalog catalog, RepositoryMonitor monitor, GraphAnalyzer analyzer)
{
    private readonly object scanLock = new();
    const string AnalyzerVersion = "13";
    private AnalysisSession session = new();
    private string? workspaceKey;
    private string? activeSnapshot;
    // Keep the last inspected version for source navigation without repeated full decompressions.
    private (string Repo, Snapshot Data)? recent;
    public object View(Repo repo, string? rev)
    {
        lock (scanLock)
        {
            var watch = Stopwatch.StartNew();
            var local = string.IsNullOrEmpty(rev) || rev == "local";
            var saved = rev?.StartsWith("s:") == true;
            if (Directory.Exists(repo.Root)) monitor.Watch(repo.Root);
            var activeProfile = catalog.Profile(repo.Id);
            var cached = true;
            var analysisMs = 0.0;
            var s = saved ? Require(repo, rev![2..]) :
                Index(repo, local ? SourceReader.Local(repo.Root, activeProfile) : SourceReader.AtCommit(repo.Root, rev!, activeProfile),
                    activeProfile, local, out cached, out analysisMs);
            recent = (repo.Id, s);
            if (local) ImportStampedReports(repo, s);
            var remote = SourceReader.GitHub(repo.Root);
            var profile = s.Profile ?? AnalysisProfile.Default;
            var matchesCommit = remote != null && s.Commit != null && (!local && !saved || MatchesCommit(repo.Root, s, profile));
            var source = s.Files.Where(f => f.Key.EndsWith(".cs")).ToList();
            var storedBytes = catalog.StoredBytes(repo.Id, s.Id);
            var sourceBytes = source.Sum(f => (long)Encoding.UTF8.GetByteCount(f.Value));
            using var process = Process.GetCurrentProcess();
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
                revisions = SourceReader.Versions(repo.Root).Concat(catalog.History(repo.Id)).ToList(),
                notes = catalog.Notes(repo.Id),
                runs = catalog.Runs(repo.Id),
                github = remote,
                matchesCommit,
                profile,
                activeProfile,
                metrics = new
                {
                    cached,
                    scanKind = cached ? "cached" : local && session.ReusedFiles > 0 ? "incremental" : "full",
                    reusedFiles = local && !cached ? session.ReusedFiles : 0,
                    analyzedFiles = cached ? 0 : local ? session.AnalyzedFiles : s.Graph.Nodes.Count(n => n.Kind == "file"),
                    analysisMs,
                    storedBytes,
                    sourceBytes,
                    sourceFiles = source.Count,
                    workingSetBytes = process.WorkingSet64,
                    elapsedMs = Math.Round(watch.Elapsed.TotalMilliseconds, 1)
                }
            };
        }
    }

    static bool MatchesCommit(string root, Snapshot snapshot, AnalysisProfile profile)
    {
        try { return snapshot.Fingerprint == SourceReader.AtCommit(root, snapshot.Commit!, profile).Fingerprint; }
        catch (ArgumentException) { return false; }
    }

    Snapshot Index(Repo repo, SourceSet input, AnalysisProfile profile, bool local, out bool cached, out double analysisMs)
    {
        var fingerprint = input.Fingerprint;
        var metadata = PackageMetadata.Discover(repo.Root, input.Files.Keys);
        var key = Hash.Of($"{AnalyzerVersion}|{profile.Key}|{metadata.Signature}|{fingerprint}|{input.Commit}|{input.Branch}");
        cached = true;
        analysisMs = 0;
        var scope = repo.Id + ":" + profile.Key;
        if (local && scope != workspaceKey)
        {
            workspaceKey = scope;
            activeSnapshot = null;
            session = new();
        }
        if (catalog.Load(repo.Id, key) is Snapshot existing)
        {
            if (local && activeSnapshot != key)
            {
                session.Restore(existing.Files, existing.Graph, metadata.Signature);
                activeSnapshot = key;
            }
            return existing;
        }
        cached = false;
        var watch = Stopwatch.StartNew();
        var graph = analyzer.Analyze(input.Files, metadata, local ? session : null);
        if (local) activeSnapshot = key;
        analysisMs = Math.Round(watch.Elapsed.TotalMilliseconds, 1);
        var snapshot = new Snapshot(key, fingerprint, input.Commit, input.Branch, DateTimeOffset.UtcNow, graph, input.Files, profile);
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

    public Snapshot Require(Repo repo, string snapshot)
    {
        lock (scanLock)
        {
            if (recent is { } last && last.Repo == repo.Id && last.Data.Id == snapshot) return last.Data;
            return catalog.Load(repo.Id, snapshot) ?? throw new ArgumentException("Version unavailable.");
        }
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
