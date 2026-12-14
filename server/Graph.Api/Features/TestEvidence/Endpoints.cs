using Graph.Api.Features.Navigation;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.TestEvidence;

internal static class Endpoints
{
    public static void MapTestEvidence(this WebApplication app)
    {
        app.MapPost("/api/{repo}/reports",
            (string repo, ReportInput input, SnapshotReader reader, ReportImporter reports, Catalog db) =>
                reports.Import(repo, reader.Require(db.Find(repo), input.Snapshot), input.Xml, input.Confirmed));
    }
}

internal record ReportInput(string Xml, string Snapshot, bool Confirmed);
