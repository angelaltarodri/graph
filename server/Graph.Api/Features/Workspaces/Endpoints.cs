using Graph.Infrastructure.Storage;

namespace Graph.Api.Features.Workspaces;

internal static class Endpoints
{
    public static void MapWorkspaces(this WebApplication app)
    {
        app.MapGet("/api/catalog", (Catalog db) => new { spaces = db.Spaces(), repos = db.Repos() });
        app.MapPost("/api/spaces", (SpaceInput input, Catalog db) => new { id = db.AddSpace(input.Name) });
        app.MapPost("/api/repos", (RepoInput input, Catalog db) => new { id = db.AddRepo(input.Workspace, input.Path) });
        app.MapPost("/api/{repo}/notes", (string repo, Note note, Catalog db) =>
        {
            db.Annotate(db.Find(repo).Id, note);
            return Results.NoContent();
        });
    }
}

internal record SpaceInput(string Name);
internal record RepoInput(string Workspace, string Path);
