using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Navigation;

internal static class Endpoints
{
    public static void MapNavigation(this WebApplication app)
    {
        app.MapGet("/api/{repo}/source", (string repo, string snapshot, string id, SnapshotReader reader, Catalog db) =>
            reader.Source(db.Find(repo), snapshot, id));
        app.MapGet("/api/{repo}/guards", (string repo, string snapshot, string id, SnapshotReader reader, Catalog db) =>
            reader.Guards(db.Find(repo), snapshot, id));
        app.MapGet("/api/{repo}/control-flow", (string repo, string snapshot, string id, SnapshotReader reader, Catalog db) =>
            reader.Flow(db.Find(repo), snapshot, id));
        app.MapGet("/api/{repo}/modules", (string repo, string snapshot, string project, SnapshotReader reader, Catalog db) =>
            reader.Modules(db.Find(repo), snapshot, project));
        app.MapGet("/api/{repo}/lineage", (string repo, string snapshot, SnapshotReader reader, Catalog db) =>
            reader.Lineage(db.Find(repo), snapshot));
    }
}
