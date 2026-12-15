using System.Globalization;
using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Term = Graph.Domain.ScenarioTerm;

namespace Graph.Core.Analysis;

// On-demand syntax projection. Only follow a source helper through an exact
// saved call site. No target assembly, method or property getter is executed.
internal sealed class ScenarioReader(CodeGraph graph, Node owner, Func<Node, SyntaxNode?> declaration, SyntaxNode body)
{
    static readonly Term Unknown = new("unknown");
    static Term Apply(string op, params Term[] terms) => new(op, Args: terms);
    static string[] Names(SeparatedSyntaxList<ParameterSyntax> parameters) =>
        parameters.Select(p => p.Identifier.ValueText).ToArray();

    public string[] Parameters { get; } = body switch
    {
        BaseMethodDeclarationSyntax m => Names(m.ParameterList.Parameters),
        ParenthesizedLambdaExpressionSyntax l => Names(l.ParameterList.Parameters),
        SimpleLambdaExpressionSyntax l => [l.Parameter.Identifier.ValueText],
        _ => []
    };

    static string? Path(ExpressionSyntax? expr) => expr switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        MemberAccessExpressionSyntax m when m.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            && Path(m.Expression) is { } root => root + "." + m.Name.Identifier.ValueText,
        PostfixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.SuppressNullableWarningExpression) => Path(p.Operand),
        _ => null
    };

    public static string? CreatedMember(SyntaxNode? syntax) =>
        syntax is AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax left, Right: BaseObjectCreationExpressionSyntax } a
            && a.IsKind(SyntaxKind.SimpleAssignmentExpression) ? Path(left) : null;

    public string?[]? Forwarded(InvocationExpressionSyntax call)
    {
        var args = call.ArgumentList.Arguments;
        if (args.Any(a => a.NameColon != null || a.RefKindKeyword.RawKind != 0)) return null;
        return args.Select(a => Path(a.Expression) is { } path && Parameters.Contains(path.Split('.')[0])
            ? path : null).ToArray();
    }

    readonly Dictionary<string, VariableDeclaratorSyntax[]> locals = body.DescendantNodes()
        .OfType<VariableDeclaratorSyntax>().GroupBy(v => v.Identifier.ValueText)
        .ToDictionary(g => g.Key, g => g.ToArray());
    readonly HashSet<string> changed = body.DescendantNodes().Select(n => n switch
    {
        AssignmentExpressionSyntax a when a.Parent is not InitializerExpressionSyntax => Path(a.Left),
        ArgumentSyntax a when a.RefKindKeyword.RawKind != 0 => Path(a.Expression),
        PostfixUnaryExpressionSyntax p when !p.IsKind(SyntaxKind.SuppressNullableWarningExpression) => Path(p.Operand),
        PrefixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.PreIncrementExpression)
            || p.IsKind(SyntaxKind.PreDecrementExpression) => Path(p.Operand),
        _ => null
    }).OfType<string>().ToHashSet();
    readonly Dictionary<string, Term> aliases = [];
    readonly List<ScenarioOrigin> sources = [];
    int budget;
    record Scope(Node Method, Dictionary<string, Term> Arguments, int Depth);

    public ScenarioRule Missing(ExpressionSyntax value)
    {
        aliases.Clear();
        sources.Clear();
        budget = 96;
        var term = Apply("==", Read(value, "presence", new(owner, [], 0)), new Term("null"));
        return FitsResponse(term) ? new(term, sources.Distinct().ToList()) : new(Unknown, []);
    }

    public ScenarioRule Read(ExpressionSyntax test)
    {
        aliases.Clear();
        sources.Clear();
        budget = 96;
        var term = GuardDescription.RequiredFields(test) is { } conditions
            ? conditions.Select(c => Read(c, "boolean", new(owner, [], 0))).Aggregate((a,b) => Apply("||",a,b))
            : Read(test, "boolean", new(owner, [], 0));
        return FitsResponse(term) ? new(term, sources.Distinct().ToList()) : new(Unknown, []);
    }

    // Nested terms use an object and an array per level in the flow response.
    // Also bound the expanded size when an inlined helper repeats an argument.
    static bool FitsResponse(Term root)
    {
        var remaining = 256;
        bool Fits(Term term, int level) =>
            level <= 21 && --remaining >= 0 && term.Args.All(child => Fits(child, level + 1));
        return Fits(root, 0);
    }

    Term Read(ExpressionSyntax? expr, string type, Scope scope)
    {
        if (--budget <= 0 || expr == null) return Unknown;
        switch (expr)
        {
            case MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax id, Name.Identifier.ValueText: "HasValue" }
                when scope.Depth == 0 && body is MethodDeclarationSyntax declarationSyntax &&
                declarationSyntax.ParameterList.Parameters.Any(p => p.Identifier.ValueText == id.Identifier.ValueText &&
                    p.Type is NullableTypeSyntax { ElementType: PredefinedTypeSyntax }):
                return Apply("!=", Read(id, "presence", scope), new Term("null"));
            case AwaitExpressionSyntax { Expression: InvocationExpressionSyntax awaited } when scope.Depth == 0 &&
                type == "boolean" && StepDescription.Name(awaited) is { Length: > 0 } operation:
                return new("state", operation + "()", "boolean");
            case ParenthesizedExpressionSyntax group:
                return Read(group.Expression, type, scope);
            case LiteralExpressionSyntax literal:
                return Literal(literal);
            case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.LogicalNotExpression):
                return Apply("not", Read(unary.Operand, "boolean", scope));
            case PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax n } neg
                when neg.IsKind(SyntaxKind.UnaryMinusExpression) && Literal(n) is { Op: "number" } number:
                return new("number", "-" + number.Value);
            case BinaryExpressionSyntax binary:
                var op = binary.OperatorToken.Text;
                if (op is "&&" or "||")
                    return Apply(op, Read(binary.Left, "boolean", scope), Read(binary.Right, "boolean", scope));
                if (op == "??")
                    return Apply(op, Read(binary.Left, type, scope), Read(binary.Right, type, scope));
                if (op is not ("==" or "!=" or "<" or ">" or "<=" or ">=")) return Unknown;
                var expected = op is "==" or "!=" ? ComparisonType(binary) : "number";
                if (expected == null) return Unknown;
                return Apply(op, Read(binary.Left, expected, scope), Read(binary.Right, expected, scope));
            case IsPatternExpressionSyntax test:
                return Pattern(test.Expression, test.Pattern, scope);
            case InvocationExpressionSyntax call:
                return Call(call, type, scope);
        }
        if (Path(expr) is not { } path) return Unknown;
        if (scope.Depth != 0)
        {
            if (scope.Arguments.TryGetValue(path, out var argument)) return argument;
            // Only literal constants declared on the helper's own type.
            if (expr is IdentifierNameSyntax && expr.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } parent)
            {
                var constants = parent.Members.OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword))
                    .SelectMany(f => f.Declaration.Variables).Where(v => v.Identifier.ValueText == path).ToArray();
                if (constants is [{ Initializer.Value: LiteralExpressionSyntax value }]) return Literal(value);
            }
            return Unknown;
        }
        if (aliases.TryGetValue(path, out var alias)) return alias;
        var root = path.Split('.')[0];
        if (Parameters.Contains(root))
            return changed.Contains(root) || changed.Contains(path) ? Unknown : new("input", path, type);
        if (locals.TryGetValue(root, out var list) && list is [{ Initializer.Value: { } init }] &&
            init.Span.End < expr.SpanStart && !changed.Contains(root) && !changed.Contains(path) &&
            list[0].FirstAncestorOrSelf<BlockSyntax>()?.Span.Contains(expr.Span) == true)
        {
            ExpressionSyntax? definition = path == root ? init : null;
            if (init is BaseObjectCreationExpressionSyntax { Initializer: { } values })
                definition = values.Expressions.OfType<AssignmentExpressionSyntax>()
                    .FirstOrDefault(a => root + "." + Path(a.Left) == path)?.Right;
            if (definition != null && definition is not (AwaitExpressionSyntax or ConditionalExpressionSyntax))
            {
                var result = Read(definition, type, scope);
                if (result.Op != "unknown") return result;
            }
        }
        return new("state", path, type);
    }

    static Term Literal(LiteralExpressionSyntax expr) => expr.Token.Value switch
    {
        bool b => new("boolean", b ? "true" : "false"),
        string text when text.Length <= 160 => new("text", text),
        int or uint or long or ulong or decimal => new("number", Convert.ToString(expr.Token.Value, CultureInfo.InvariantCulture)),
        _ when expr.IsKind(SyntaxKind.NullLiteralExpression) => new("null"),
        _ => Unknown
    };

    static string? ComparisonType(BinaryExpressionSyntax cmp)
    {
        var literal = cmp.Left as LiteralExpressionSyntax ?? cmp.Right as LiteralExpressionSyntax;
        if (literal == null) return null;
        return Literal(literal).Op switch { "null" => "presence", "unknown" => null, var op => op };
    }

    Term Pattern(ExpressionSyntax value, PatternSyntax pattern, Scope scope)
    {
        switch (pattern)
        {
            case RecursivePatternSyntax { Type: null, PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: 0 }:
                return Apply("!=", Read(value, "presence", scope), new Term("null"));
            case UnaryPatternSyntax not:
                return Apply("not", Pattern(value, not.Pattern, scope));
            case ConstantPatternSyntax { Expression: LiteralExpressionSyntax lit }:
                var term = Literal(lit);
                if (term == Unknown) return Unknown;
                return Apply("==", Read(value, term.Op == "null" ? "presence" : term.Op, scope), term);
            case DeclarationPatternSyntax { Type: PredefinedTypeSyntax type, Designation: SingleVariableDesignationSyntax id }
                when type.Keyword.ValueText is "decimal" or "int" or "long":
                var numeric = Read(value, "number", scope);
                aliases[id.Identifier.ValueText] = numeric;
                return Apply("isNumber", numeric);
            case RelationalPatternSyntax rel:
                return Apply(rel.OperatorToken.Text, Read(value, "number", scope), Read(rel.Expression, "number", scope));
            case RecursivePatternSyntax { Type: null, PositionalPatternClause: null,
                PropertyPatternClause.Subpatterns: [{ NameColon.Name: IdentifierNameSyntax member,
                    Pattern: RelationalPatternSyntax condition }] } when Path(value) is { } path:
                var parent = Read(value, "presence", scope);
                if (parent.Op is not ("input" or "state")) return Unknown;
                var count = new Term(parent.Op, path + "." + member.Identifier.ValueText, "number");
                return Apply("&&", Apply("!=", parent, new Term("null")),
                    Apply(condition.OperatorToken.Text, count, Read(condition.Expression, "number", scope)));
        }
        return Unknown;
    }

    Term Call(InvocationExpressionSyntax call, string type, Scope scope)
    {
        var args = call.ArgumentList.Arguments;
        var method = call.Expression.ToString();
        if (method is "string.IsNullOrWhiteSpace" or "string.IsNullOrEmpty" && args.Count == 1)
            return Apply(method.EndsWith("Empty") ? "empty" : "blank", Read(args[0].Expression, "text", scope));
        if (method == "string.Equals" && args.Count is 2 or 3 && args.All(a => a.NameColon == null))
        {
            var mode = args.Count == 2 ? "StringComparison.Ordinal" : args[2].Expression.ToString();
            if (mode is not ("StringComparison.Ordinal" or "StringComparison.OrdinalIgnoreCase")) return Unknown;
            return Apply(mode.EndsWith("IgnoreCase") ? "equalsIgnoreCase" : "==",
                Read(args[0].Expression, "text", scope), Read(args[1].Expression, "text", scope));
        }
        if (scope.Depth > 0 && args.Count == 0 &&
            call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Trim" } trim &&
            Path(trim.Expression) is { } name && scope.Arguments.TryGetValue(name, out var text) && text.Type == "text")
            return Apply("trim", text);

        if (scope.Depth < 3 && args.All(a => a.NameColon == null && a.RefKindKeyword.RawKind == 0))
        {
            var targets = graph.Links.Where(l => l.From == scope.Method.Id && l.Site == call.SpanStart &&
                l.Kind is "calls" or "tests").Take(2).ToArray();
            if (targets is [var edge] && graph.Nodes.FirstOrDefault(n => n.Id == edge.To) is { } target &&
                declaration(target) is MethodDeclarationSyntax { ExpressionBody.Expression: { } expression } helper &&
                helper.Modifiers.Any(SyntaxKind.StaticKeyword) && !helper.ContainsDiagnostics &&
                helper.ParameterList.Parameters.Count == args.Count && !helper.Modifiers.Any(SyntaxKind.AsyncKeyword))
            {
                var values = new Dictionary<string, Term>();
                for (int i = 0; i < args.Count; i++)
                {
                    var param = helper.ParameterList.Parameters[i];
                    var expected = param.Type?.ToString().TrimEnd('?') switch
                    {
                        "string" => "text", "bool" => "boolean", "decimal" or "int" or "long" => "number", _ => type
                    };
                    values[param.Identifier.ValueText] = Read(args[i].Expression, expected, scope);
                }
                var result = Read(expression, type, new(target, values, scope.Depth + 1));
                if (result.Op != "unknown")
                {
                    sources.Add(new(target.Id, target.Line));
                    return result;
                }
            }
        }
        // Unmodeled boolean calls are outcomes the developer may explicitly
        // assume, never inferred return values or observations of a database.
        if (scope.Depth == 0 && type is "boolean" or "presence" && Path(call.Expression) is { } symbol)
            return new("state", symbol + "()", type);
        return Unknown;
    }
}
