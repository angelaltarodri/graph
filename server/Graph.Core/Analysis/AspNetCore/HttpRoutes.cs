using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis.AspNetCore;

internal static class HttpRoutes
{
    private static readonly HashSet<string> Verbs = ["Get", "Post", "Put", "Delete", "Patch", "Head", "Options"];

    // Prefer a resolved MVC symbol, including an alias. Retain conventional
    // attribute syntax for snapshots with missing framework references.
    private static string Name(AttributeSyntax attribute, SemanticModel model)
    {
        string name;
        if (model.GetSymbolInfo(attribute).Symbol is IMethodSymbol constructor)
        {
            if (constructor.ContainingNamespace.ToDisplayString() != "Microsoft.AspNetCore.Mvc") return "";
            name = constructor.ContainingType.Name;
        }
        else name = attribute.Name.ToString().Split('.').Last();
        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^9] : name;
    }

    public static string? Action(MethodDeclarationSyntax method, INamedTypeSymbol owner, SemanticModel model)
    {
        if (method.AttributeLists.Count == 0 || method.Parent is not ClassDeclarationSyntax type) return null;
        var attributes = method.AttributeLists.SelectMany(a => a.Attributes)
            .Select(a => (Name: Name(a, model), Syntax: a)).ToList();
        if (attributes.Any(a => a.Name == "NonAction")) return null;
        var http = attributes.FirstOrDefault(a => a.Name is ['H', 't', 't', 'p', .. var verb] && Verbs.Contains(verb));
        if (http.Syntax == null) return null;
        var markers = type.AttributeLists.SelectMany(a => a.Attributes)
            .Select(a => (Name: Name(a, model), Syntax: a)).ToList();
        if (markers.Any(a => a.Name == "NonController") ||
            (!owner.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase) &&
             !markers.Any(a => a.Name is "Controller" or "ApiController"))) return null;

        static string? Path(AttributeSyntax? attribute) => attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression
            is LiteralExpressionSyntax arg && arg.Token.Value is string text ? text : null;
        var prefix = Path(markers.FirstOrDefault(a => a.Name == "Route").Syntax);
        var suffix = Path(http.Syntax) ?? Path(attributes.FirstOrDefault(a => a.Name == "Route").Syntax);
        var route = suffix?.StartsWith('/') == true || suffix?.StartsWith("~/") == true
            ? suffix.TrimStart('~') : (prefix ?? "") + "/" + suffix;
        var controller = owner.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)
            ? owner.Name[..^10] : owner.Name;
        return http.Name[4..].ToUpperInvariant() + " /" + route.Trim('/')
            .Replace("[controller]", controller).Replace("[action]", method.Identifier.ValueText);
    }

    internal record Inline(string Endpoint, LambdaExpressionSyntax Handler);

    // Registration is not invocation. Give a supported lambda its own source
    // owner, leaving startup calls on the enclosing declaration.
    public static IEnumerable<Inline> InlineHandlers(SyntaxNode root, SemanticModel model)
    {
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax member ||
                member.Name.Identifier.ValueText is not ['M', 'a', 'p', .. var verb] || !Verbs.Contains(verb) ||
                call.ArgumentList.Arguments is not [{ Expression: LiteralExpressionSyntax path },
                    { Expression: LambdaExpressionSyntax handler }] || path.Token.Value is not string route)
                continue;
            if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol target ||
                target.ContainingType.ToDisplayString() != "Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions" ||
                model.GetTypeInfo(member.Expression).Type?.ToDisplayString() is not
                    ("Microsoft.AspNetCore.Builder.WebApplication" or "Microsoft.AspNetCore.Routing.IEndpointRouteBuilder"))
                continue;
            yield return new(verb.ToUpperInvariant() + " /" + route.TrimStart('/'), handler);
        }
    }
}
