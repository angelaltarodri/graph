using System.Diagnostics;
using System.Text;
using Graph.Domain;
using Graph.Infrastructure.Repositories;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Analysis;

internal static class SnapshotView
{
    public static object Read(Catalog catalog, Repo repo, ScanResult result, AnalysisProfile activeProfile,
        bool local, bool saved, Stopwatch watch, List<string> importWarnings)
    {
        var (s, cached, analysisMs, _, _) = result;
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
            architecture = SystemArchitecture.Read(s.Graph),
            s.Graph.Links,
            warnings = s.Graph.Warnings.Concat(importWarnings),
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
                scanKind = cached ? "cached" : result.ReusedFiles > 0 ? "incremental" : "full",
                result.ReusedFiles,
                result.AnalyzedFiles,
                analysisMs,
                storedBytes,
                sourceBytes,
                sourceFiles = source.Count,
                workingSetBytes = process.WorkingSet64,
                elapsedMs = Math.Round(watch.Elapsed.TotalMilliseconds, 1)
            }
        };
    }

    static bool MatchesCommit(string root, Snapshot snapshot, AnalysisProfile profile)
    {
        try { return snapshot.Fingerprint == SourceReader.AtCommit(root, snapshot.Commit!, profile).Fingerprint; }
        catch (ArgumentException) { return false; }
    }
}
