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

    public CodeGraph Analyze(Dictionary<string, string> sources, PackageMetadata? metadata = null)
    {
        var graph = new CodeGraph([], [], []);
        var projects = ProjectReader.ReadProjects(sources, graph);
        var index = BindSymbols(projects, sources, graph, metadata);
        ConnectCalls(index, graph);
        return graph;
    }

    private sealed class Index
    {
        public Dictionary<string, Dictionary<string, string>> PackageOwners { get; } = new();
        public Dictionary<string, string> Methods { get; } = new();
        public List<(Node Node, SyntaxNode Body, SemanticModel Model)> Bodies { get; } = [];
    }

    private static Index BindSymbols(List<Project> projects, Dictionary<string, string> files, CodeGraph graph, PackageMetadata? metadata)
    {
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
            var compilation = Compile(project, files, built, graph, metadata, index);
            built.Add(project.Id, compilation);
            foreach (var tree in compilation.SyntaxTrees.Where(t => t.FilePath != ""))
            {
                var path = tree.FilePath;
                var root = tree.GetRoot();
                var model = compilation.GetSemanticModel(tree);
                if (project.Linked.Contains(path))
                {
                    foreach (var method in root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
                        if (model.GetDeclaredSymbol(method) is IMethodSymbol linked)
                            aliases.Add((SymbolKey(linked), path, method.SpanStart));
                    continue;
                }
                foreach (var diagnostic in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(3))
                    graph.Warnings.Add(diagnostic.ToString());
                var parent = ProjectReader.FileParent(project, path, graph, folders);
                graph.Nodes.Add(new(path, "file", Path.GetFileName(path), project.Name, parent,
                    path, 1, tree.GetText().Lines.Count, Hash.Of(files[path])));
                foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    var name = type.Identifier.ValueText;
                    var id = $"{path}#{model.GetDeclaredSymbol(type)?.ToDisplayString() ?? name}";
                    if (!typeIds.Add(id)) id += ":" + type.SpanStart;
                    graph.Nodes.Add(At(type, id, "type", name, Path.GetFileName(path), path));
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
                        graph.Nodes.Add(node);
                        index.Bodies.Add((node, method, model));
                    }
                }
                var top = root.ChildNodes().OfType<GlobalStatementSyntax>().ToList();
                if (top.Count == 0) continue;
                var main = At(root, path + "#main", "method", "Main", "Program", path);
                graph.Nodes.Add(main);
                foreach (var statement in top) index.Bodies.Add((main, statement, model));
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
        int unresolved = 0;
        foreach (var (node, body, model) in index.Bodies)
        {
            foreach (var call in body.DescendantNodes().Where(s => s is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax))
            {
                if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol target)
                {
                    // Roslyn parses nameof(...) as invocation syntax, but it never calls the referenced member.
                    if (call is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } && model.GetOperation(call) is Microsoft.CodeAnalysis.Operations.INameOfOperation) continue;
                    unresolved++;
                    if (unresolved <= 10)
                        graph.Warnings.Add($"Unresolved call · {node.Path} · L{call.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
                    continue;
                }
                if (!index.Methods.TryGetValue(SymbolKey(target), out var to))
                {
                    if (target.ContainingAssembly is { } assembly && index.PackageOwners.TryGetValue(model.Compilation.Assembly.Name, out var owners)
                        && owners.TryGetValue(assembly.Name, out var package))
                        graph.Links.Add(new(node.Id, package, "uses", call.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
                    continue;
                }
                graph.Links.Add(new(node.Id, to, node.Kind == "test" ? "tests" : "calls",
                    call.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            }
        }
        if (unresolved > 0) graph.Warnings.Insert(0, $"Unresolved calls · {unresolved}. Showing up to ten locations.");
    }

    private static string SymbolKey(IMethodSymbol symbol)
    {
        var original = (symbol.ReducedFrom ?? symbol).OriginalDefinition;
        return original.ContainingAssembly.Name + ":" + original.GetDocumentationCommentId();
    }
}
