using Graph.Core.Testing;
using Graph.Domain;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.TestEvidence;

public sealed class ReportImporter(Catalog catalog)
{
    public object Import(string repo, Snapshot snapshot, string xml, bool confirmed)
    {
        var run = TrxReader.Read(xml, snapshot.Graph, confirmed ? snapshot.Fingerprint : null,
            confirmed ? "TRX · user-confirmed version" : "TRX · unverified");
        catalog.Record(repo, run);
        return new { matched = run.Results.Count, run.Unmatched };
    }

    internal List<string> ImportStampedReports(Repo repo, Snapshot s)
    {
        var warnings = new List<string>();
        string folder = Path.Combine(repo.Root, "TestResults");
        if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget != null) return warnings;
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
            { warnings.Add($"Invalid report · {Path.GetFileName(file)}"); }
        }
        return warnings;
    }
}
