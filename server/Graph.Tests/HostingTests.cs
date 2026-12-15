using Graph.Core.Analysis;
using Graph.Domain;
using System.Text.Json;
using Xunit;

namespace Graph.Tests;

public class HostingTests
{
    static readonly GraphAnalyzer Analyzer = new();
    static ArchitectureProject[] Map(CodeGraph graph) => SystemArchitecture.Read(graph)!;

    [Theory]
    [InlineData("Reservations", "Sweep", "src")]
    [InlineData("Reports", "Export", "Components")]
    public void SeparatesApplicationsRegistrationsAndSharedProjects(string name, string task, string folder)
    {
        var files = new Dictionary<string, string>
        {
            [$"{folder}/Web/{name}.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"><ItemGroup><ProjectReference Include="../Shared/Common.csproj"/></ItemGroup></Project>""",
            [$"{folder}/Web/App.cs"] = $$"""
                var host = WebApplication.CreateBuilder(args);
                host.Services.AddHostedService<{{task}}>();
                var app = host.Build();
                app.MapGet("/check", () => "ok");
                app.Run();
                """,
            [$"{folder}/Shared/Common.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"/>""",
            [$"{folder}/Shared/Task.cs"] = $$"""
                using Microsoft.Extensions.Hosting;
                public sealed class {{task}} : BackgroundService {
                    protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;
                }
                public class Worker {}
                """,
            ["Batch/Jobs.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Worker"/>""",
            ["Batch/Launch.cs"] = """
                var services = new ServiceCollection();
                services.AddHostedService(sp => sp.GetRequiredService<Runner>());
                class Runner : IHostedService {
                    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
                    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
                }
                """,
            ["Tool/Tools.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""",
            ["Tool/Cli.cs"] = "class Startup { static int Main(string[] args) => 0; }",
            ["Checks/Checks.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestProject>true</IsTestProject><OutputType>Exe</OutputType></PropertyGroup></Project>""",
            ["Checks/Specs.cs"] = "class Checks { [Fact] public void Example() {} }"
        };
        var graph = Analyzer.Analyze(files);
        var projects = Map(graph);
        Assert.Equal(5, projects.Length);
        var api = Assert.Single(projects, p => p.Role == "api");
        Assert.Single(api.Routes);
        Assert.Contains(api.Evidence, e => e.Kind == "topLevel");
        var hosted = Assert.Single(api.Workers);
        Assert.Equal(task, hosted.Name);
        Assert.Equal(2, Assert.Single(hosted.Registrations).Line);
        Assert.Contains(graph.Nodes, n => n.Id == Assert.Single(hosted.Declarations).Method && n.Name == "ExecuteAsync");
        Assert.Empty(Assert.Single(projects, p => p.Role == "library").Workers);
        var workerHost = Assert.Single(projects, p => p.Role == "workerHost");
        Assert.Single(Assert.Single(workerHost.Workers).Registrations);
        Assert.Contains(Assert.Single(projects, p => p.Role == "executable").Evidence, e => e.Kind == "entry");
        Assert.Equal(1, Assert.Single(projects, p => p.Role == "tests").Tests);
    }

    [Fact]
    public void DistinguishesUnregisteredWorkersAndUnrelatedMethods()
    {
        var graph = Analyzer.Analyze(new()
        {
            ["Area.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"/>""",
            ["Example.cs"] = """
                using Microsoft.Extensions.Hosting;
                class Service : BackgroundService {
                    protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;
                }
                abstract class Template : BackgroundService {}
                class Worker { void AddHostedService<T>() {} void Setup() => AddHostedService<Service>(); }
                """
        });
        var project = Assert.Single(Map(graph));
        Assert.Equal("library", project.Role);
        var worker = Assert.Single(project.Workers);
        Assert.Equal("Service", worker.Name);
        Assert.Empty(worker.Registrations);
        Assert.Single(worker.Declarations);
        Assert.Null(SystemArchitecture.Read(new([], [], [])));
    }

    [Fact]
    public void UsesProjectEvidenceAndKeepsAmbiguousOutputsUnclassified()
    {
        var projects = Map(Analyzer.Analyze(new()
        {
            ["Portal/View.csproj"] = """
                <?xml version="1.0"?>
                <Project Sdk="Microsoft.NET.Sdk.Web"/>
                """,
            ["Portal/Program.cs"] = """
                var services = new ServiceCollection();
                services.AddSingleton<IHostedService, TimerService>();
                class TimerService : IHostedService {
                    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
                    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
                }
                """,
            ["Shared/Web.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><OutputType>Library</OutputType></PropertyGroup></Project>""",
            ["Maybe/Target.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup Condition=" '$(Run)' == 'true' "><OutputType>Exe</OutputType></PropertyGroup></Project>""",
            ["Checks/Other.csproj"] = """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk"/></ItemGroup></Project>""",
            ["Free.cs"] = "class MainRunner { static void Main() {} }"
        }));
        var app = Assert.Single(projects, p => p.Role == "web");
        Assert.Equal(2, Assert.Single(app.Evidence, e => e.Kind == "webSdk").Line);
        Assert.Single(Assert.Single(app.Workers).Registrations);
        Assert.Equal("Shared/Web.csproj", Assert.Single(projects, p => p.Role == "library").Id);
        Assert.Equal("Checks/Other.csproj", Assert.Single(projects, p => p.Role == "tests").Id);
        Assert.Equal(2, projects.Count(p => p.Role == "unknown"));
    }

    [Fact]
    public void RebuildsRegistrationGroupsOnIncrementalEditsAndSnapshotRestore()
    {
        var session = new AnalysisSession();
        var files = new Dictionary<string, string>
        {
            ["App.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web"/>""",
            ["Hosted.cs"] = """
                class Runner : BackgroundService {
                    protected override Task ExecuteAsync(CancellationToken ct) => Task.CompletedTask;
                }
                """,
            ["Config.cs"] = "class Setup { void Bind(IServiceCollection s) { s.AddHostedService<Runner>(); } }"
        };
        var before = Analyzer.Analyze(files, session: session);
        Assert.Single(Map(before).Single().Workers.Single().Registrations);
        session.Restore(files, JsonSerializer.Deserialize<CodeGraph>(JsonSerializer.Serialize(before))!, null);
        foreach (var path in new[] { "Hosted.cs", "Config.cs" })
        {
            files[path] = path == "Hosted.cs" ? files[path].Replace("Task.CompletedTask", "Task.Delay(1)") :
                files[path].Replace("s.AddHostedService<Runner>();", "");
            var changed = Analyzer.Analyze(files, session: session);
            Assert.Equal(1, session.ReusedFiles);
            Assert.Equal(JsonSerializer.Serialize(Map(Analyzer.Analyze(files))), JsonSerializer.Serialize(Map(changed)));
            Assert.Equal(path == "Hosted.cs" ? 1 : 0, Map(changed).Single().Workers.Single().Registrations.Length);
        }
    }
}
