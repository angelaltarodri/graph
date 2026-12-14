using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis;

internal static class FrameworkEvidence
{
    private static readonly HashSet<string> Verbs = ["Get", "Post", "Put", "Delete", "Patch", "Head", "Options"];

    // Only literal route templates are displayed. Never evaluate attributes or application code.
    public static string? Endpoint(MethodDeclarationSyntax method, INamedTypeSymbol owner)
    {
        if (!owner.Name.EndsWith("Controller", StringComparison.Ordinal)) return null;
        var attributes = method.AttributeLists.SelectMany(a => a.Attributes);
        static string Name(AttributeSyntax attribute) => attribute.Name.ToString().Split('.').Last().Replace("Attribute", "");
        static string? Path(AttributeSyntax? attribute) => attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression
            is LiteralExpressionSyntax arg && arg.Token.Value is string text ? text : null;
        var http = attributes.FirstOrDefault(a => Name(a) is ['H', 't', 't', 'p', .. var verb] && Verbs.Contains(verb));
        if (http == null) return null;
        var prefix = Path((method.Parent as ClassDeclarationSyntax)?.AttributeLists.SelectMany(a => a.Attributes)
            .FirstOrDefault(a => Name(a) == "Route"));
        var suffix = Path(http) ?? Path(attributes.FirstOrDefault(a => Name(a) == "Route"));
        var route = suffix?.StartsWith('/') == true || suffix?.StartsWith("~/") == true
            ? suffix.TrimStart('~') : (prefix ?? "") + "/" + suffix;
        return Name(http)[4..].ToUpperInvariant() + " /" + route.Trim('/')
            .Replace("[controller]", owner.Name[..^10]).Replace("[action]", method.Identifier.ValueText);
    }

    private static string RequestKey(ITypeSymbol type) =>
        type.ContainingAssembly?.Identity.Name + ":" + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    public static string? Handler(IMethodSymbol method)
    {
        if (method.Name != "Handle" || method.Parameters.Length == 0) return null;
        foreach (var iface in method.ContainingType.AllInterfaces)
        {
            if (iface.Name != "IRequestHandler" || iface.ContainingNamespace.ToDisplayString() != "MediatR" ||
                iface.TypeArguments.Length == 0) continue;
            if (iface.GetMembers("Handle").Any(member => SymbolEqualityComparer.Default.Equals(
                method.ContainingType.FindImplementationForInterfaceMember(member), method)))
                return RequestKey(iface.TypeArguments[0]);
        }
        return null;
    }

    public static void ObserveSend(SemanticModel model, SyntaxNode call, IMethodSymbol target, Node caller, CodeGraph graph)
    {
        if (target.Name != "Send" || target.ContainingNamespace.ToDisplayString() != "MediatR" ||
            target.ContainingType.Name is not ("ISender" or "IMediator" or "Mediator") ||
            call is not InvocationExpressionSyntax invocation ||
            model.GetOperation(invocation) is not Microsoft.CodeAnalysis.Operations.IInvocationOperation operation)
            return;
        var argument = operation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0);
        if (argument?.Syntax is not ArgumentSyntax expr ||
            model.GetTypeInfo(expr.Expression).Type is not INamedTypeSymbol request || request.TypeKind == TypeKind.Error) return;
        graph.Dispatches.Add(new(caller.Id, RequestKey(request), call.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
    }

    public static void Connect(CodeGraph graph)
    {
        var handlers = graph.Nodes.Where(n => n.Handles != null).ToLookup(n => n.Handles!);
        foreach (var site in graph.Dispatches)
        {
            var matches = handlers[site.Request].ToArray();
            foreach (var target in matches)
                graph.Links.Add(new(site.From, target.Id, matches.Length == 1 ? "dispatch" : "candidate", site.Line));
        }
    }
}
