using Graph.Api;
using Graph.Api.Storage;
using Graph.Core;
using Graph.Core.Analysis;
using Graph.Core.Repositories;
using Graph.Core.Testing;
using Microsoft.Extensions.FileProviders;

if (args is ["fingerprint", var target])
{
    Console.WriteLine(SourceReader.Local(Path.GetFullPath(target)).Fingerprint);
    return;
}
var builder = WebApplication.CreateBuilder(args);
var root = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "../.."));
var data = Environment.GetEnvironmentVariable("GRAPH_DATA") ?? Path.Combine(root, ".graph");
var ui = Path.Combine(root, "client/dist/browser");
builder.WebHost.UseUrls($"http://127.0.0.1:{Environment.GetEnvironmentVariable("GRAPH_PORT") ?? "5178"}");
builder.Services.AddSingleton(new Catalog(data, root));
builder.Services.AddSingleton<GraphAnalyzer>();
builder.Services.AddSingleton<ScanService>();
builder.Services.AddSingleton<RepositoryMonitor>();
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
var app = builder.Build();

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (ctx.Request.Host.Host is not ("localhost" or "127.0.0.1") ||
        (ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Headers["X-Graph"] != "local"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    try { await next(); }
    catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Xml.XmlException)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
});

if (Directory.Exists(ui))
{
    var provider = new PhysicalFileProvider(ui);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
}
app.MapGet("/api/catalog", (Catalog db) => new { spaces = db.Spaces(), repos = db.Repos() });
app.MapPost("/api/spaces", (SpaceInput input, Catalog db) => new { id = db.AddSpace(input.Name) });
app.MapPost("/api/repos", (RepoInput input, Catalog db) => new { id = db.AddRepo(input.Workspace, input.Path) });
app.MapGet("/api/pulse", (RepositoryMonitor m) => m.Version);
app.MapGet("/api/{repo}/view", (string repo, string? rev, ScanService scans, Catalog db) => scans.View(db.Find(repo), rev));
app.MapPost("/api/{repo}/profile", (string repo, AnalysisProfile profile, Catalog db, RepositoryMonitor monitor) =>
{
    db.SetProfile(db.Find(repo).Id, profile);
    monitor.Changed();
    return Results.NoContent();
});
app.MapGet("/api/{repo}/source", (string repo, string snapshot, string id, ScanService scans, Catalog db) =>
    scans.Source(db.Find(repo), snapshot, id));
app.MapGet("/api/{repo}/guards", (string repo, string snapshot, string id, ScanService scans, Catalog db) =>
    scans.Guards(db.Find(repo), snapshot, id));
app.MapGet("/api/{repo}/lineage", (string repo, string snapshot, ScanService scans, Catalog db) =>
    DatabaseLineage.Resolve(scans.Require(db.Find(repo), snapshot).Graph.Store));
app.MapPost("/api/{repo}/notes", (string repo, Note note, Catalog db) =>
{
    db.Annotate(db.Find(repo).Id, note);
    return Results.NoContent();
});
app.MapPost("/api/{repo}/reports", (string repo, ReportInput input, ScanService scans, Catalog db) =>
{
    var snapshot = scans.Require(db.Find(repo), input.Snapshot);
    var run = TrxReader.Read(input.Xml, snapshot.Graph, input.Confirmed ? snapshot.Fingerprint : null,
        input.Confirmed ? "TRX · user-confirmed version" : "TRX · unverified version");
    db.Record(repo, run);
    return new { matched = run.Results.Count, run.Unmatched };
});
app.Run();

record SpaceInput(string Name);
record RepoInput(string Workspace, string Path);
record ReportInput(string Xml, string Snapshot, bool Confirmed);
