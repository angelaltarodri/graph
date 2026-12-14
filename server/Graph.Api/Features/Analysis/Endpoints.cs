using Graph.Infrastructure.Repositories;
using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Analysis;

internal static class Endpoints
{
    public static void MapAnalysis(this WebApplication app)
    {
        app.MapGet("/api/pulse", (RepositoryMonitor monitor) => monitor.Version);
        app.MapGet("/api/{repo}/view", (string repo, string? rev, OpenRepository open, Catalog db) =>
            open.Handle(db.Find(repo), rev));
        app.MapPost("/api/{repo}/profile", (string repo, AnalysisProfile profile, Catalog db, RepositoryMonitor monitor) =>
        {
            db.SetProfile(db.Find(repo).Id, profile);
            monitor.Changed();
            return Results.NoContent();
        });
    }
}
