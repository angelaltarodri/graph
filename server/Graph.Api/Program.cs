using Graph.Api.Features.Analysis;
using Graph.Api.Features.Navigation;
using Graph.Api.Features.TestEvidence;
using Graph.Api.Features.Workspaces;
using Graph.Core.Analysis;
using Graph.Infrastructure.Repositories;
using Graph.Infrastructure.Storage;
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
builder.Services.AddSingleton<SnapshotReader>();
builder.Services.AddSingleton<ReportImporter>();
builder.Services.AddSingleton<OpenRepository>();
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
app.MapWorkspaces();
app.MapAnalysis();
app.MapNavigation();
app.MapTestEvidence();
app.Run();
