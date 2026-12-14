using System.Diagnostics;
using Graph.Api.Features.Navigation;
using Graph.Api.Features.TestEvidence;
using Graph.Infrastructure.Repositories;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Analysis;

// The existing view endpoint opens a revision. Only the working tree can
// update the analysis session or import local reports.
public sealed class OpenRepository(Catalog catalog, RepositoryMonitor monitor, ScanService scans,
    SnapshotReader snapshots, ReportImporter reports)
{
    private readonly object scanLock = new();

    public object Handle(Repo repo, string? rev)
    {
        lock (scanLock)
        {
            var watch = Stopwatch.StartNew();
            var local = string.IsNullOrEmpty(rev) || rev == "local";
            var saved = rev?.StartsWith("s:") == true;
            if (Directory.Exists(repo.Root)) monitor.Watch(repo.Root);
            var profile = catalog.Profile(repo.Id);
            var result = saved
                ? new ScanResult(snapshots.Require(repo, rev![2..]), true, 0, 0, 0)
                : scans.Analyze(repo, rev, profile, local);
            var warnings = local ? reports.ImportStampedReports(repo, result.Snapshot) : [];
            snapshots.Remember(repo, result.Snapshot);
            return SnapshotView.Read(catalog, repo, result, profile, local, saved, watch, warnings);
        }
    }
}
