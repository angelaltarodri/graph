using System.Diagnostics;
using Graph.Core.Analysis;
using Graph.Domain;
using Graph.Infrastructure.Repositories;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Analysis;

internal record ScanResult(Snapshot Snapshot, bool Cached, double AnalysisMs, int ReusedFiles, int AnalyzedFiles);

public sealed class ScanService(Catalog catalog, GraphAnalyzer analyzer)
{
    const string AnalyzerVersion = "19";
    private AnalysisSession session = new();
    private string? workspaceKey;
    private string? activeSnapshot;

    internal ScanResult Analyze(Repo repo, string? rev, AnalysisProfile profile, bool local)
    {
        if (!local && rev?.StartsWith("b:", StringComparison.Ordinal) == true)
            rev = SourceReader.Versions(repo.Root).SingleOrDefault(r => r.Kind == "branch" && r.Label == rev[2..])?.Value
                ?? throw new ArgumentException("Branch unavailable in this repository.");
        var input = local ? SourceReader.Local(repo.Root, profile) : SourceReader.AtCommit(repo.Root, rev!, profile);
        var snapshot = Index(repo, input, profile, local, out var cached, out var analysisMs);
        return new(snapshot, cached, analysisMs, local && !cached ? session.ReusedFiles : 0,
            cached ? 0 : local ? session.AnalyzedFiles : snapshot.Graph.Nodes.Count(n => n.Kind == "file"));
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
}
