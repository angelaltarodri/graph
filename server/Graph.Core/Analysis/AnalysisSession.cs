using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Graph.Core.Analysis;

/// <summary>Single working tree. The API serializes access and keeps Git reads separate.</summary>
public sealed class AnalysisSession
{
    internal sealed record CompilationState(CSharpCompilation Compiler, Dictionary<string, string> Owners);
    internal sealed class Reuse(CodeGraph previous, HashSet<string> edited)
    {
        public HashSet<string> Edited { get; } = edited;
        public ILookup<string, Node> Nodes { get; } = previous.Nodes
            .Where(n => n.Kind is "file" or "type" or "test" or "method").ToLookup(n => n.Path);
        public ILookup<string, Link> Links { get; } = previous.Links
            .Where(l => l.Kind is "calls" or "uses" or "tests").ToLookup(l => l.From);
        public ILookup<string, DispatchSite> Sites { get; } = previous.Dispatches.ToLookup(d => d.From);
        public ILookup<string, ServiceBinding> Bindings { get; } = previous.Bindings.ToLookup(d => d.Owner);
        public ILookup<string, HostingFact> Hosting { get; } = previous.Hosting.ToLookup(h => h.Owner);
        public ILookup<string, CallHint> Hints { get; } = previous.Hints.ToLookup(d => d.Owner);
        public ILookup<string, StoreFact> Store { get; } = previous.Store.ToLookup(d => d.Owner);
        public Dictionary<string, List<int>> Unresolved { get; } = previous.Unresolved;
    }

    private Dictionary<string, string>? files;
    private CodeGraph? previous;
    private string? signature;
    internal Dictionary<string, CompilationState> Compilers { get; private set; } = [];
    public int ReusedFiles { get; internal set; }
    public int AnalyzedFiles { get; internal set; }

    public void Restore(Dictionary<string, string> sources, CodeGraph graph, string? metadata)
    {
        if (ReferenceEquals(previous, graph)) return;
        Compilers.Clear();
        Remember(sources, graph, metadata, []);
    }

    internal void Remember(Dictionary<string, string> sources, CodeGraph graph, string? metadata,
        Dictionary<string, CompilationState> compilers)
    {
        files = new(sources);
        signature = metadata;
        previous = graph;
        Compilers = compilers;
    }

    internal Reuse? Plan(Dictionary<string, string> sources, string? metadata, List<Project> projects)
    {
        ReusedFiles = AnalyzedFiles = 0;
        if (previous == null || files == null || signature != metadata || files.Count != sources.Count ||
            previous.Warnings.Any(s => s.StartsWith("Duplicate symbol") || s.StartsWith("Partial package"))) return null;
        var edited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, text) in sources)
        {
            if (!files.TryGetValue(path, out var old)) return null;
            if (old == text) continue;
            if (!path.EndsWith(".cs") || !LocalChange(old, text, sources)) return null;
            edited.Add(path);
        }
        // Rebuild physical declarations used as aliases by another compilation.
        foreach (var project in projects) edited.UnionWith(project.Linked);
        return new(previous, edited);
    }

    // Method bodies can change without altering the symbols visible to other files.
    // Also permit new isolated types in an existing file if no other source can name them.
    private bool LocalChange(string before, string after, Dictionary<string, string> sources)
    {
        var a = SyntaxFactory.ParseCompilationUnit(before);
        var b = SyntaxFactory.ParseCompilationUnit(after);
        if (a.ContainsDiagnostics || b.ContainsDiagnostics) return false;
        if (SyntaxFactory.AreEquivalent(a, b, topLevel: true)) return true;
        var additions = b.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(t => t.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .Where(t => !before.Contains(t.Identifier.ValueText, StringComparison.Ordinal)).ToArray();
        if (additions.Length == 0) return false;
        foreach (var type in additions)
        {
            var name = type.Identifier.ValueText;
            if (name.EndsWith("Attribute", StringComparison.Ordinal) || type.Modifiers.Any(SyntaxKind.PartialKeyword)
                || type.DescendantNodes().OfType<ParameterSyntax>().Any(p => p.Modifiers.Any(SyntaxKind.ThisKeyword))
                || type.DescendantNodes().Any(n => n is ExtensionDeclarationSyntax)
                || files!.Values.Any(text => Mentions(text, name))
                || sources.Values.Any(text => !ReferenceEquals(text, after) && Mentions(text, name))) return false;
        }
        return SyntaxFactory.AreEquivalent(a, b.RemoveNodes(additions, SyntaxRemoveOptions.KeepNoTrivia), topLevel: true);
    }

    private static bool Mentions(string text, string name) =>
        text.Contains(name, StringComparison.Ordinal) ||
        ((text.Contains(@"\u") || text.Contains(@"\U")) && SyntaxFactory.ParseCompilationUnit(text)
            .DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name));

    internal CSharpCompilation? Replace(Project project, Reuse? plan, Dictionary<string, string> sources,
        Dictionary<string, CSharpCompilation> built, Dictionary<string, Dictionary<string, string>> owners)
    {
        if (plan == null || !Compilers.TryGetValue(project.Id, out var state)) return null;
        var compiler = state.Compiler;
        owners[project.Name] = state.Owners;
        foreach (var tree in state.Compiler.SyntaxTrees)
            if (plan.Edited.Contains(tree.FilePath) && files![tree.FilePath] != sources[tree.FilePath])
                compiler = compiler.ReplaceSyntaxTree(tree, tree.WithChangedText(SourceText.From(sources[tree.FilePath])));
        foreach (var reference in compiler.References.OfType<CompilationReference>().ToArray())
        {
            var key = project.References.FirstOrDefault(id => Compilers.TryGetValue(id, out var saved)
                && ReferenceEquals(saved.Compiler, reference.Compilation));
            if (key != null && built.TryGetValue(key, out var updated) && updated != reference.Compilation)
                compiler = compiler.ReplaceReference(reference, updated.ToMetadataReference());
        }
        return compiler;
    }
}
