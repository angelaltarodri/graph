using Graph.Core.Analysis;
using Graph.Domain;
using System.Text.Json;
using Xunit;

namespace Graph.Tests;

public class FunctionalModuleTests
{
    static readonly GraphAnalyzer Analyzer = new();
    static ModuleMap Read(CodeGraph graph) => FunctionalModules.Read(graph, "App.csproj");

    [Theory]
    [InlineData("Bookings", "Billing", "Features/Bookings/Submit.cs")]
    [InlineData("Parcels", "Labels", "Everything.cs")]
    public void SeparatesOwnershipFromDependencyAndPreservesRepeatedSites(string area, string other, string path)
    {
        var files = new Dictionary<string, string>
        {
            ["App.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"/>""",
            [path] = $$"""
                using Microsoft.AspNetCore.Mvc;
                namespace Site.Modules.{{area}} {
                    [Route("inbox")] class IntakeController : ControllerBase {
                        [HttpPost] public void Submit() {
                            Site.Modules.{{other}}.Service.Check();
                            Site.Modules.{{other}}.Service.Check();
                        }
                    }
                }
                """,
            ["Second.cs"] = $$"""
                using Microsoft.AspNetCore.Mvc;
                namespace Site.Modules.{{other}} {
                    public class Service { public static void Check() {} }
                    class StatusController : ControllerBase {
                        [HttpGet("/status")] public void Get() => Service.Check();
                    }
                }
                class Specs { [Fact] void Reads() => Site.Modules.{{other}}.Service.Check(); }
                """,
            ["Other/Side.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"/>""",
            ["Other/Server.cs"] = """var app = WebApplication.CreateBuilder().Build(); app.MapGet("/outside", () => 1);"""
        };
        var graph = Analyzer.Analyze(files);
        var map = Read(graph);
        Assert.Equal(2, map.Modules.Length);
        var source = Assert.Single(map.Modules, m => m.Name == area);
        var target = Assert.Single(map.Modules, m => m.Name == other);
        Assert.Single(target.Tests);
        Assert.Equal("location", Assert.Single(source.Entries).Reason);
        var dependency = Assert.Single(map.Connections);
        Assert.Equal((source.Id, target.Id), (dependency.From, dependency.To));
        Assert.Equal([5, 6], dependency.Sites.Select(l => l.Line));
        Assert.Throws<ArgumentException>(() => FunctionalModules.Read(graph, "missing"));
    }

    [Fact]
    public void DistinguishesInlineRoutesFeatureFoldersWorkersAndUnknowns()
    {
        var graph = Analyzer.Analyze(new()
        {
            ["App.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"/>""",
            ["Features/Dispatch/Launch.cs"] = """
                var builder = WebApplication.CreateBuilder();
                builder.Services.AddHostedService<Pump>();
                var app = builder.Build();
                app.MapGet("/status", () => "ok");
                class Pump : BackgroundService {
                    protected override Task ExecuteAsync(CancellationToken ct) => Task.CompletedTask;
                }
                """,
            ["Plain.cs"] = """
                class Routes {
                    void Map(WebApplication app) {
                        app.MapGet("/api/v2/parks/{id}", (int id) => id);
                        app.MapGet("/", () => "hello");
                        app.MapPost("/send", () => Logic.Application.Notices.Service.Run());
                    }
                }
                namespace Logic.Application.Notices { static class Service { public static int Run() => 42; } }
                """
        });
        var map = Read(graph);
        Assert.Equal(2, Assert.Single(map.Modules, m => m.Name == "Dispatch").Entries.Length);
        Assert.Equal("parks", Assert.Single(map.Modules, m => m.Kind == "route").Name);
        Assert.Equal("call", Assert.Single(Assert.Single(map.Modules, m => m.Name == "Notices").Entries).Reason);
        Assert.Single(map.Modules, m => m.Kind == "unknown");
    }

    [Fact]
    public void RebindsHandlerEvidenceAndKeepsCompetingHandlersUnassigned()
    {
        var session = new AnalysisSession();
        var files = new Dictionary<string, string>
        {
            ["App.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"/>""",
            ["Entry.cs"] = """
                using MediatR;
                namespace MediatR {
                    public interface ISender { void Send(object request); }
                    public interface IRequestHandler<T> { void Handle(T request); }
                }
                record Book;
                record Pack;
                class Routes {
                    void Map(WebApplication app) {
                        app.MapPost("/apply", (ISender sender) => sender.Send(new Book()));
                    }
                }
                """,
            ["Logic.cs"] = """
                using MediatR;
                namespace App.Application.Travel { class A : IRequestHandler<Book> { public void Handle(Book request) {} } }
                namespace App.Application.Shipping { class B : IRequestHandler<Pack> { public void Handle(Pack request) {} } }
                """
        };
        var first = Read(Analyzer.Analyze(files, session: session));
        Assert.Equal("Travel", Assert.Single(first.Modules).Name);
        files["Entry.cs"] = files["Entry.cs"].Replace("new Book()", "new Pack()");
        var next = Read(Analyzer.Analyze(files, session: session));
        Assert.Equal(1, session.ReusedFiles);
        Assert.Equal("Shipping", Assert.Single(next.Modules).Name);
        Assert.Equal(JsonSerializer.Serialize(Read(Analyzer.Analyze(files))), JsonSerializer.Serialize(next));
        files["Logic.cs"] += "namespace App.Application.Packing { class C : IRequestHandler<Pack> { public void Handle(Pack request) {} } }";
        var uncertain = Read(Analyzer.Analyze(files));
        var entry = Assert.Single(Assert.Single(uncertain.Modules).Entries);
        Assert.Equal("ambiguous", entry.Reason);
        Assert.Equal(2, entry.Evidence.Length);
        Assert.Empty(uncertain.Connections);
    }
}
