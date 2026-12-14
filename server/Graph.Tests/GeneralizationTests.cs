using Graph.Domain;
using Graph.Core.Analysis;
using Xunit;

namespace Graph.Tests;

// These are source inputs to the production analyzer. No fixture is built or executed.
public class GeneralizationTests
{
    const string Web = """<Project Sdk="Microsoft.NET.Sdk.Web" />""";
    readonly GraphAnalyzer analyzer = new();

    [Theory]
    [InlineData("Bookings", "Reserve", "Calendar", "Insert", true)]
    [InlineData("Readings", "Publish", "Telemetry", "Append", false)]
    [InlineData("Parcels", "Accept", "Depot", "Record", true)]
    public void FindsTheSameServicePathAfterRenamingAndMovingCode(
        string area, string action, string owner, string write, bool split)
    {
        var controller = $$"""
            using Microsoft.AspNetCore.Mvc;
            namespace {{area}};
            [Route("v1/[controller]")]
            public class {{area}}Controller({{owner}} service) {
                [HttpPost("[action]")]
                public void {{action}}(int value) => service.Apply(value);
            }
            """;
        var service = $$"""
            public class {{owner}}(Journal data) {
                public void Apply(int n) {
                    if (n < 0) throw new ArgumentException();
                    data.{{write}}(n);
                }
            }
            public class Journal {
                public void {{write}}(int n) {}
                public void {{write}}(string n) {}
            }
            """;
        var files = new Dictionary<string, string> { [$"{area}.csproj"] = Web };
        if (split)
        {
            files[$"Modules/{area}/Features/{action}/Work.cs"] = $"namespace {area};\n" + service;
            files["Http/Endpoint.cs"] = controller;
        }
        else files["unrelated/legacy/mixed.cs"] = controller + "\n" + service;

        var graph = analyzer.Analyze(files);
        var endpoint = Assert.Single(graph.Nodes, n => n.Endpoint != null);
        Assert.Equal($"POST /v1/{area}/{action}", endpoint.Endpoint);
        var apply = Target(graph, endpoint, "calls");
        Assert.Equal($"{area}.{owner}.Apply", apply.Qualified);
        var destination = Target(graph, apply, "calls");
        Assert.Equal($"{area}.Journal.{write}", destination.Qualified);
        Assert.Contains("(int n)", SourceLine(files, destination, destination.Line));
        var call = Assert.Single(graph.Links, e => e.From == apply.Id && e.Kind == "calls");
        Assert.Contains($"data.{write}(n)", SourceLine(files, apply, call.Line));
        var guard = Assert.Single(GuardReader.Read(apply, files[apply.Path]));
        Assert.Equal("n < 0", guard.Condition);
        Assert.Contains("throw new ArgumentException", SourceLine(files, apply, guard.Line));
        Assert.Empty(graph.Dispatches);
    }

    [Fact]
    public void ResolvesAttributedActionsAndRejectsLookalikeOrSuppressedRoutes()
    {
        var graph = analyzer.Analyze(new()
        {
            ["Web.csproj"] = Web,
            ["Routes.cs"] = """
                using Microsoft.AspNetCore.Mvc;
                using Read = Microsoft.AspNetCore.Mvc.HttpGetAttribute;
                [ApiController, Route("v2/[controller]")]
                public class Schedule : ControllerBase {
                    [Read("today")] public void Today() {}
                }
                public class LocalController {
                    [Other.HttpGet("bogus")] public void Display() {}
                    [HttpPost("internal"), NonAction] public void Hidden() {}
                }
                [NonController]
                public class DisabledController {
                    [HttpPost("inactive")] public void Run() {}
                }
                namespace Other { public class HttpGetAttribute(string template) : Attribute {} }
                """
        });
        var endpoint = Assert.Single(graph.Nodes, n => n.Endpoint != null);
        Assert.Equal("GET /v2/Schedule/today", endpoint.Endpoint);
        Assert.Equal("Today", endpoint.Name);
    }

    [Theory]
    [InlineData("Ledger", "Debit", "Consumer", "Write")]
    [InlineData("Library", "ReturnBook", "Clerk", "Archive")]
    public void ResolvesDispatchByTypeAcrossModulesWithRepeatedSimpleNames(
        string module, string message, string role, string effect)
    {
        var files = new Dictionary<string, string>
        {
            ["Contracts/Public.csproj"] = "<Project/>",
            ["Contracts/Contracts.cs"] = $$"""
                namespace MediatR {
                    public interface ISender { void Send(object value); }
                    public interface IRequestHandler<T> { void Handle(T request); }
                }
                namespace {{module}} { public record {{message}}(); }
                namespace Unrelated { public record {{message}}(); }
                """,
            ["Host/Http.csproj"] = """
                <Project Sdk="Microsoft.NET.Sdk.Web"><ItemGroup>
                  <ProjectReference Include="../Contracts/Public.csproj"/>
                </ItemGroup></Project>
                """,
            ["Host/Actions.cs"] = $$"""
                using Microsoft.AspNetCore.Mvc;
                [Route("operations")]
                public class EntryController(MediatR.ISender bus) {
                    [HttpPost("start")]
                    public void Start() => bus.Send(new {{module}}.{{message}}());
                }
                """,
            ["Feature/Module.csproj"] = """
                <Project><ItemGroup><ProjectReference Include="../Contracts/Public.csproj"/></ItemGroup></Project>
                """,
            ["Feature/Deep/Implementation.cs"] = $$"""
                namespace {{module}} {
                    class {{role}} : MediatR.IRequestHandler<{{message}}> {
                        public void Handle({{message}} request) => {{effect}}();
                        void {{effect}}() {}
                    }
                }
                namespace Unrelated {
                    class {{role}} : MediatR.IRequestHandler<{{message}}> {
                        public void Handle({{message}} request) {}
                    }
                }
                """
        };
        var session = new AnalysisSession();
        var graph = analyzer.Analyze(files, session: session);
        var entry = graph.Nodes.Single(n => n.Endpoint == "POST /operations/start");
        var handler = Target(graph, entry, "dispatch");
        Assert.Equal($"{module}.{role}.Handle", handler.Qualified);
        Assert.Equal(effect, Target(graph, handler, "calls").Name);
        Assert.DoesNotContain(graph.Links, e => e.Kind == "candidate");

        files["Host/Actions.cs"] = files["Host/Actions.cs"].Replace($"new {module}.", "new Unrelated.");
        var changed = analyzer.Analyze(files, session: session);
        Assert.True(session.ReusedFiles > 0);
        Assert.Equal($"Unrelated.{role}.Handle", Target(changed, entry, "dispatch").Qualified);
        Assert.Equal(analyzer.Analyze(files).Links.ToArray(), changed.Links.ToArray());
    }

    [Fact]
    public void RejectsLookalikeMediatorStorageAndHttpMethods()
    {
        var graph = analyzer.Analyze(new()
        {
            ["Legacy.cs"] = """
                interface IRequestHandler<T> { void Handle(T value); }
                class Local : IRequestHandler<string> {
                    void Send(string value) {}
                    public void Handle(string value) {}
                    void SaveChanges() {}
                    void ToTable(string table) {}
                    void MapGet(string route, Action handler) {}
                    void Run() {
                        Send("payload");
                        ToTable("items");
                        new List<int>().Add(1);
                        SaveChanges();
                        MapGet("/not-an-endpoint", SaveChanges);
                    }
                }
                """
        });
        Assert.Empty(graph.Dispatches);
        Assert.Empty(graph.Store);
        Assert.DoesNotContain(graph.Nodes, n => n.Endpoint != null || n.Handles != null);
        Assert.Equal(4, graph.Links.Count(l => l.Kind == "calls"));
    }

    [Fact]
    public void TracesWorkerAndApiToSharedCodeWithoutInventingMessageDelivery()
    {
        var graph = analyzer.Analyze(new()
        {
            ["Host.csproj"] = Web,
            ["Background.cs"] = """
                class Processor : BackgroundService {
                    protected override Task ExecuteAsync(CancellationToken ct) => Jobs.Run(ct);
                }
                """,
            ["Shared.cs"] = "static class Jobs { public static Task Run(CancellationToken ct) => Task.CompletedTask; }",
            ["Api.cs"] = """
                using Microsoft.AspNetCore.Mvc;
                public class ManualController {
                    [HttpPost("run")] public Task Trigger(CancellationToken ct) => Jobs.Run(ct);
                }
                """
        });
        var job = graph.Nodes.Single(n => n.Detail == "Jobs" && n.Name == "Run");
        var callers = graph.Links.Where(e => e.To == job.Id).Select(e => graph.Nodes.Single(n => n.Id == e.From).Name);
        Assert.Equal(["ExecuteAsync", "Trigger"], callers.Order().ToArray());
        Assert.Single(graph.Nodes, n => n.Endpoint != null);
        Assert.All(graph.Links, e => Assert.Equal("calls", e.Kind));
    }

    [Fact]
    public void IsolatesInlineMinimalApiCallsIncludingRepeatedRoutesWithDifferentVerbs()
    {
        var files = new Dictionary<string, string>
        {
            ["Site.csproj"] = Web,
            ["Startup.cs"] = """
                var app = WebApplication.Create();
                app.MapGet("/slots", () => Service.Available());
                app.MapPost("/slots", (int n) => {
                    if (n < 1) throw new ArgumentException();
                    return Service.Book(n);
                });
                app.Run();
                static class Service {
                    public static int Available() => 5;
                    public static int Book(int n) => n;
                }
                """
        };
        files["Other.cs"] = "class Unchanged {}";
        var session = new AnalysisSession();
        var graph = analyzer.Analyze(files, session: session);
        var get = graph.Nodes.Single(n => n.Endpoint == "GET /slots");
        var post = graph.Nodes.Single(n => n.Endpoint == "POST /slots");
        Assert.Equal("Available", Target(graph, get, "calls").Name);
        Assert.Equal("Book", Target(graph, post, "calls").Name);
        Assert.Equal(5, Assert.Single(graph.Links, e => e.From == post.Id && e.Kind == "calls").Line);
        Assert.Equal("n < 1", Assert.Single(GuardReader.Read(post, files[post.Path])).Condition);
        Assert.Empty(GuardReader.Read(get, files[get.Path]));
        Assert.DoesNotContain(graph.Links, e => e.Kind == "calls" && e.From == graph.Nodes.Single(n => n.Name == "Main").Id);
        files["Other.cs"] += "\n";
        var reused = analyzer.Analyze(files, session: session);
        Assert.True(session.ReusedFiles > 0);
        Assert.Equal(graph.Links.ToArray(), reused.Links.ToArray());
        Assert.Equal(post, reused.Nodes.Single(n => n.Endpoint == post.Endpoint));
    }

    [Theory]
    [InlineData("Shipment", "dispatches", "Outgoing", "routes/Ship.cs")]
    [InlineData("Booking", "reservations", "Items", "misc/Q.cs")]
    public void KeepsStorageEvidenceOnItsRouteAcrossDomainChanges(
        string type, string table, string set, string path)
    {
        var files = new Dictionary<string, string>
        {
            ["App.csproj"] = Web,
            ["Stub.cs"] = """
                namespace Microsoft.EntityFrameworkCore {
                    public class DbSet<T> : List<T> {}
                    public class DbContext { public int SaveChanges() => 0; }
                }
                namespace Microsoft.EntityFrameworkCore.Metadata.Builders {
                    public class EntityTypeBuilder<T> { public void ToTable(string name) {} }
                }
                """,
            [path] = $$"""
                using Microsoft.EntityFrameworkCore;
                using Microsoft.EntityFrameworkCore.Metadata.Builders;
                var app = WebApplication.Create();
                app.MapPost("/submit", (Store db) => {
                    db.{{set}}.Add(new {{type}}());
                    return db.SaveChanges();
                });
                class {{type}} {}
                class Store : DbContext {
                    public DbSet<{{type}}> {{set}} { get; } = new();
                    public void Configure(EntityTypeBuilder<{{type}}> builder) => builder.ToTable("{{table}}");
                }
                """
        };
        var graph = analyzer.Analyze(files);
        var endpoint = Assert.Single(graph.Nodes, n => n.Endpoint == "POST /submit");
        var data = DatabaseLineage.Resolve(graph.Store);
        var mapping = Assert.Single(data.Tables);
        Assert.Equal(table, mapping.Name);
        Assert.Equal(type, mapping.Entity);
        var write = Assert.Single(data.Accesses);
        Assert.Equal((endpoint.Id, mapping.Id, "insert", 5), (write.Owner, write.Table, write.Kind, write.Line));
        Assert.Equal(endpoint.Id, Assert.Single(data.Saves).Owner);
        Assert.Equal(0, data.Unmapped);
    }

    static Node Target(CodeGraph graph, Node source, string relation)
    {
        var link = Assert.Single(graph.Links, e => e.From == source.Id && e.Kind == relation);
        return graph.Nodes.Single(n => n.Id == link.To);
    }

    static string SourceLine(Dictionary<string, string> files, Node owner, int line) =>
        files[owner.Path].Split('\n')[line - 1];
}
