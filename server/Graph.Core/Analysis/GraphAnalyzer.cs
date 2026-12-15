using Graph.Domain;
using Graph.Core.Analysis.EntityFrameworkCore;
using Graph.Core.Analysis.MediatR;
using Graph.Core.Analysis.AspNetCore;
using Graph.Core.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis;

public sealed class GraphAnalyzer
{
    private static readonly Lazy<MetadataReference[]> Runtime = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(p => !Path.GetFileName(p).StartsWith("Graph."))
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray());

    public CodeGraph Analyze(Dictionary<string, string> sources, PackageMetadata? metadata = null, AnalysisSession? session = null)
    {
        var graph = new CodeGraph([], [], []);
        var projects = ProjectReader.ReadProjects(sources, graph);
        var index = BindSymbols(projects, sources, graph, metadata, session);
        ConnectCalls(index, graph);
        session?.Remember(sources, graph, metadata?.Signature, index.Compilers);
        return graph;
    }

    private sealed class Index
    {
        public Dictionary<string, Dictionary<string, string>> PackageOwners { get; } = new();
        public Dictionary<string, string> Methods { get; } = new();
        public Dictionary<string, AnalysisSession.CompilationState> Compilers { get; } = [];
        public List<FileCalls> Calls { get; } = [];
    }

    private sealed class FileCalls(string path)
    {
        public string Path { get; } = path;
        public List<(Node Node, SyntaxNode Body, SemanticModel Model)> Bodies { get; } = [];
        public HashSet<SyntaxNode> Handlers { get; } = [];
        public List<Link> Links { get; } = [];
        public List<DispatchSite> Sites { get; } = [];
        public List<ServiceBinding> Bindings { get; } = [];
        public List<HostingFact> Hosting { get; } = [];
        public List<CallHint> Hints { get; } = [];
        public List<StoreFact> Store { get; } = [];
    }

    private static Index BindSymbols(List<Project> projects, Dictionary<string, string> files, CodeGraph graph, PackageMetadata? metadata, AnalysisSession? session)
    {
        var plan = session?.Plan(files, metadata?.Signature, projects);
        var index = new Index();
        var folders = new HashSet<string>();
        var typeIds = new HashSet<string>();
        var physical = new Dictionary<(string Path, int Start), string>();
        var aliases = new List<(string Key, string Path, int Start)>();
        var built = new Dictionary<string, CSharpCompilation>();
        var pending = projects.ToList();
        while (pending.Count > 0)
        {
            var project = pending.FirstOrDefault(p => p.References.All(built.ContainsKey)) ?? pending[0];
            pending.Remove(project);
            var compilation = session?.Replace(project, plan, files, built, index.PackageOwners)
                ?? Compile(project, files, built, graph, metadata, index);
            index.Compilers[project.Id] = new(compilation, index.PackageOwners.GetValueOrDefault(project.Name) ?? []);
            built.Add(project.Id, compilation);
            foreach (var tree in compilation.SyntaxTrees.Where(t => t.FilePath != ""))
            {
                var path = tree.FilePath;

                if (project.Linked.Contains(path))
                {
                    var linkedModel = compilation.GetSemanticModel(tree);
                    foreach (var method in tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
                        if (linkedModel.GetDeclaredSymbol(method) is IMethodSymbol linked)
                            aliases.Add((SymbolKey(linked), path, method.SpanStart));
                    continue;
                }
                foreach (var diagnostic in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(3))
                    graph.Warnings.Add(diagnostic.ToString());
                var parent = ProjectReader.FileParent(project, path, graph, folders);
                var calls = new FileCalls(path);
                index.Calls.Add(calls);
                if (plan != null && !plan.Edited.Contains(path))
                {
                    session!.ReusedFiles++;
                    foreach (var node in plan.Nodes[path])
                    {
                        graph.Nodes.Add(node);
                        calls.Hosting.AddRange(plan.Hosting[node.Id]);
                        if (node.Kind is not ("method" or "test")) continue;
                        if (node.Id.StartsWith(project.Id + "#", StringComparison.Ordinal))
                            index.Methods.Add(node.Id[(project.Id.Length + 1)..], node.Id);
                        calls.Links.AddRange(plan.Links[node.Id]);
                        calls.Sites.AddRange(plan.Sites[node.Id]);
                        calls.Bindings.AddRange(plan.Bindings[node.Id]);
                        calls.Hints.AddRange(plan.Hints[node.Id]);
                        calls.Store.AddRange(plan.Store[node.Id]);
                    }
                    if (plan.Unresolved.TryGetValue(path, out var lines)) graph.Unresolved[path] = lines;
                    continue;
                }
                if (session != null) session.AnalyzedFiles++;
                var root = tree.GetRoot();
                var model = compilation.GetSemanticModel(tree);
                graph.Nodes.Add(new(path, "file", Path.GetFileName(path), project.Name, parent,
                    path, 1, tree.GetText().Lines.Count, Hash.Of(files[path])));
                foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    var name = type.Identifier.ValueText;
                    var id = $"{path}#{model.GetDeclaredSymbol(type)?.ToDisplayString() ?? name}";
                    if (!typeIds.Add(id)) id += ":" + type.SpanStart;
                    var declarationNode = At(type, id, "type", name, Path.GetFileName(path), path);
                    graph.Nodes.Add(declarationNode);
                    HostingReader.Declaration(model.GetDeclaredSymbol(type) as INamedTypeSymbol, declarationNode, project.Id, calls.Hosting);
                    foreach (var method in type.ChildNodes().OfType<BaseMethodDeclarationSyntax>())
                    {
                        if (model.GetDeclaredSymbol(method) is not IMethodSymbol symbol) continue;
                        var key = SymbolKey(symbol);
                        var methodId = project.Id + "#" + key;
                        if (!index.Methods.TryAdd(key, methodId))
                        {
                            graph.Warnings.Add($"Duplicate symbol in {path} · {symbol.Name}");
                            continue;
                        }
                        physical[(path, method.SpanStart)] = methodId;
                        var scenario = method is MethodDeclarationSyntax m ? TestDiscovery.Describe(m) : null;
                        var label = method is ConstructorDeclarationSyntax ? name : symbol.Name;
                        var node = At(method, methodId, scenario == null ? "method" : "test", label,
                            name, id, symbol.ContainingType.ToDisplayString() + "." + symbol.Name, scenario);
                        if (scenario != null) node = node with { Checks = TestDiscovery.Assertions(method) };
                        if (method is MethodDeclarationSyntax declaration)
                            node = node with { Endpoint = HttpRoutes.Action(declaration, symbol.ContainingType, model),
                                Handles = MediatorDispatch.Handler(symbol) };
                        graph.Nodes.Add(node);
                        if (HostingReader.Entry(symbol)) calls.Hosting.Add(new(node.Id, "entry", node.Line));
                        calls.Bodies.Add((node, method, model));
                    }
                }
                var top = root.ChildNodes().OfType<GlobalStatementSyntax>().ToList();
                if (top.Count > 0)
                {
                    var main = At(root, path + "#main", "method", "Main", "Program", path);
                    graph.Nodes.Add(main);
                    calls.Hosting.Add(new(main.Id, "topLevel", top[0].GetLocation().GetLineSpan().StartLinePosition.Line + 1));
                    foreach (var statement in top) calls.Bodies.Add((main, statement, model));
                }
                var routeIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (endpoint, handler) in HttpRoutes.InlineHandlers(root, model))
                {
                    var id = $"{path}#http:{endpoint}";
                    if (!routeIds.Add(id)) id += ":" + handler.SpanStart;
                    var route = At(handler, id, "method", endpoint[(endpoint.IndexOf(' ') + 1)..],
                        "Minimal API", path, endpoint) with { Endpoint = endpoint };
                    graph.Nodes.Add(route);
                    calls.Handlers.Add(handler);
                    calls.Bodies.Add((route, handler, model));
                }
            }
        }
        foreach (var alias in aliases)
            if (physical.TryGetValue((alias.Path, alias.Start), out var methodId))
                index.Methods.TryAdd(alias.Key, methodId);
        return index;
    }

    private static Node At(SyntaxNode syntax, string id, string kind, string name, string detail,
        string parent, string? qualified = null, string? scenario = null)
    {
        var span = syntax.GetLocation().GetLineSpan();
        return new(id, kind, name, detail, parent, span.Path, span.StartLinePosition.Line + 1,
            span.EndLinePosition.Line + 1, Hash.Of(syntax.ToString()), qualified, scenario);
    }

    private static CSharpCompilation Compile(Project project, Dictionary<string, string> files,
        Dictionary<string, CSharpCompilation> built, CodeGraph graph, PackageMetadata? metadata, Index index)
    {
        var trees = project.Sources.Concat(project.Linked).Select(p => CSharpSyntaxTree.ParseText(files[p], path: p)).ToList();
        if (project.ImplicitUsings || project.Imports.Length > 0)
        {
            var imports = !project.ImplicitUsings ? "" : "global using System; global using System.Collections.Generic; global using System.IO; " +
                "global using System.Linq; global using System.Threading; global using System.Threading.Tasks; global using System.Net.Http;";
            if (project.Worker && project.ImplicitUsings) imports += """
                global using Microsoft.Extensions.Configuration;
                global using Microsoft.Extensions.DependencyInjection;
                global using Microsoft.Extensions.Hosting;
                global using Microsoft.Extensions.Logging;
                """;
            if (project.Web && project.ImplicitUsings) imports += """
                global using Microsoft.AspNetCore.Builder;
                global using Microsoft.AspNetCore.Hosting;
                global using Microsoft.AspNetCore.Http;
                global using Microsoft.AspNetCore.Routing;
                global using Microsoft.Extensions.Configuration;
                global using Microsoft.Extensions.DependencyInjection;
                global using Microsoft.Extensions.Hosting;
                global using Microsoft.Extensions.Logging;
                global using System.Net.Http.Json;
                """;
            imports += string.Join("", project.Imports.Select(name => $"global using {name};"));
            trees.Add(CSharpSyntaxTree.ParseText(imports));
        }
        foreach (var friend in project.Friends)
        {
            var literal = SymbolDisplay.FormatLiteral(friend, quote: true);
            trees.Add(CSharpSyntaxTree.ParseText($"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo({literal})]"));
        }
        var assemblies = Runtime.Value.DistinctBy(r => Path.GetFileNameWithoutExtension(r.Display!))
            .ToDictionary(r => Path.GetFileNameWithoutExtension(r.Display!), StringComparer.OrdinalIgnoreCase);
        if (metadata != null) index.PackageOwners[project.Name] = metadata.References(project, graph, assemblies);
        var references = assemblies.Values.Concat(project.References.Where(built.ContainsKey).Select(p => built[p].ToMetadataReference()));
        return CSharpCompilation.Create(project.Name, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static void ConnectCalls(Index index, CodeGraph graph)
    {
        foreach (var file in index.Calls)
        {
            graph.Links.AddRange(file.Links);
            graph.Dispatches.AddRange(file.Sites);
            graph.Bindings.AddRange(file.Bindings);
            graph.Hints.AddRange(file.Hints);
            graph.Store.AddRange(file.Store);
            ResolveFile(index, graph, file);
            graph.Hosting.AddRange(file.Hosting.OrderBy(f => f.Line).ThenBy(f => f.Owner, StringComparer.Ordinal));
        }
        var unresolved = graph.Unresolved.Sum(row => row.Value.Count);
        if (unresolved > 0)
        {
            graph.Warnings.Insert(0, $"Unresolved calls · {unresolved}. Showing up to ten locations.");
            graph.Warnings.AddRange(index.Calls.SelectMany(file =>
                (graph.Unresolved.GetValueOrDefault(file.Path) ?? []).Select(line =>
                    $"Unresolved call · {file.Path} · L{line}")).Take(10));
        }
        MediatorDispatch.Connect(graph);
    }

    private static void ResolveFile(Index index, CodeGraph graph, FileCalls file)
    {
        foreach (var (node, body, model) in file.Bodies)
        {
            Func<SyntaxNode, bool>? descend = file.Handlers.Count == 0 ? null :
                child => child == body || !file.Handlers.Contains(child);
            EfCoreReader.Observe(node, body, model, graph.Store, descend);
            foreach (var call in body.DescendantNodes(descend).Where(s => s is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax))
            {
                if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol target)
                {
                    // Roslyn parses nameof(...) as invocation syntax, but it never calls the referenced member.
                    if (call is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } && model.GetOperation(call) is Microsoft.CodeAnalysis.Operations.INameOfOperation) continue;
                    if (!graph.Unresolved.TryGetValue(node.Path, out var lines)) graph.Unresolved[node.Path] = lines = [];
                    lines.Add(call.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    continue;
                }
                if (call is InvocationExpressionSyntax invocation)
                {
                    if ((FrameworkCalls.Caption(target, invocation) ?? LinqCalls.Caption(target, invocation)) is { } caption)
                        graph.Hints.Add(new(node.Id, call.SpanStart, caption));
                    FrameworkCalls.Register(target, invocation, node, index.Methods, graph.Bindings);
                    HostingReader.Call(target, invocation, node, file.Hosting);
                }
                MediatorDispatch.ObserveSend(model, call, target, node, graph);
                if (!index.Methods.TryGetValue(SymbolKey(target), out var to))
                {
                    if (target.ContainingAssembly is { } assembly && index.PackageOwners.TryGetValue(model.Compilation.Assembly.Name, out var owners)
                        && owners.TryGetValue(assembly.Name, out var package))
                        graph.Links.Add(new(node.Id, package, "uses", call.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
                    continue;
                }
                graph.Links.Add(new(node.Id, to, node.Kind == "test" ? "tests" : "calls",
                    call.GetLocation().GetLineSpan().StartLinePosition.Line + 1, call.SpanStart));
            }
        }
    }

    internal static string SymbolKey(IMethodSymbol symbol)
    {
        var original = (symbol.ReducedFrom ?? symbol).OriginalDefinition;
        return original.ContainingAssembly.Name + ":" + original.GetDocumentationCommentId();
    }
}
