using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

namespace Graph.Core.Analysis;

// Read syntax before compacting source. Names suggest captions, never database
// evidence, failure behavior or guarantees about a runtime invocation.
internal static class StepDescription
{
    internal static string Words(string name) => Regex.Replace(name.Trim('_').Replace('_', ' '),
        @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").ToLowerInvariant();

    internal static string Name(ExpressionSyntax? expr) => expr switch
    {
        SimpleNameSyntax n => n.Identifier.ValueText,
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        InvocationExpressionSyntax call => Name(call.Expression),
        AwaitExpressionSyntax a => Name(a.Expression),
        ParenthesizedExpressionSyntax p => Name(p.Expression),
        _ => ""
    };

    // Keep type checks explicit when a comparison refers to pattern variables.
    static string? Comparison(ExpressionSyntax expr)
    {
        var inputs = new Dictionary<string, string>();
        var terms = new List<string>();
        bool Collect(ExpressionSyntax value)
        {
            if (value is BinaryExpressionSyntax andAlso && andAlso.IsKind(SyntaxKind.LogicalAndExpression))
                return Collect(andAlso.Left) && Collect(andAlso.Right);
            if (value is IsPatternExpressionSyntax { Pattern: DeclarationPatternSyntax { Designation: SingleVariableDesignationSyntax id } pattern } test
                && Name(test.Expression) is { Length: > 0 } member)
            {
                inputs[id.Identifier.ValueText] = Words(member);
                terms.Add(Words(member) + " is " + pattern.Type);
                return true;
            }
            if (value is not BinaryExpressionSyntax cmp || cmp.Kind() is not (SyntaxKind.LessThanExpression
                or SyntaxKind.GreaterThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanOrEqualExpression))
                return false;
            string? Part(ExpressionSyntax x) => x switch {
                LiteralExpressionSyntax l when l.IsKind(SyntaxKind.NumericLiteralExpression) => l.ToString(),
                IdentifierNameSyntax key when inputs.TryGetValue(key.Identifier.ValueText, out var name) => name,
                IdentifierNameSyntax or MemberAccessExpressionSyntax => Words(Name(x)),
                _ => null
            };
            if (Part(cmp.Left) is not { } left || Part(cmp.Right) is not { } right) return false;
            terms.Add(left + " " + cmp.OperatorToken + " " + right);
            return true;
        }
        return Collect(expr) ? string.Join(" and ", terms) : null;
    }

    static string? Condition(ExpressionSyntax expr) => expr switch
    {
        IsPatternExpressionSyntax { Pattern: RecursivePatternSyntax { Type: null, PositionalPatternClause: null,
            PropertyPatternClause.Subpatterns.Count: 0 } } test when Name(test.Expression) is { Length: > 0 } item =>
            Words(item) + " provided",
        PrefixUnaryExpressionSyntax { Operand: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "HasValue" } member }
            neg when neg.IsKind(SyntaxKind.LogicalNotExpression) && Name(member.Expression).Length > 0 =>
            Words(Name(member.Expression)) + " missing",
        BinaryExpressionSyntax b when b.Left is BinaryExpressionSyntax sum && sum.IsKind(SyntaxKind.AddExpression)
            && Name(sum.Left).EndsWith("Count") && Name(sum.Right).EndsWith("Count")
            && b.IsKind(SyntaxKind.EqualsExpression) && b.Right.ToString() == "0" =>
            "combined " + (Words(Name(sum.Left)).Split(' ').Reverse().Skip(1).FirstOrDefault() is { } unit &&
                Words(Name(sum.Right)).EndsWith(unit + " count") ? unit + " " : "") + "count is zero",
        BinaryExpressionSyntax b when b.Left is BinaryExpressionSyntax sum && sum.IsKind(SyntaxKind.AddExpression)
            && Name(sum.Left).EndsWith("Count") && Name(sum.Right).EndsWith("Count")
            && b.IsKind(SyntaxKind.GreaterThanExpression) && Name(b.Right).Length > 0 =>
            "combined count exceeds " + Words(Name(b.Right)),
        BinaryExpressionSyntax b when b.Left is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Count" } collection
            && b.Right.ToString() == "0" && Name(collection.Expression).Length > 0 &&
            b.Kind() is SyntaxKind.GreaterThanExpression or SyntaxKind.EqualsExpression =>
            Words(Name(collection.Expression)) + (b.IsKind(SyntaxKind.EqualsExpression) ? " empty" : " present"),
        BinaryExpressionSyntax cmp when Comparison(cmp) is { } comparison => comparison,
        BinaryExpressionSyntax b when b.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression &&
            b.Right.IsKind(SyntaxKind.NullLiteralExpression) && Name(b.Left) is { Length: > 0 } operand =>
            Words(operand) + (b.IsKind(SyntaxKind.EqualsExpression) ? " missing" : " provided"),
        IsPatternExpressionSyntax test when Name(test.Expression) is { Length: > 0 } key &&
            test.Pattern.ToString() is "null" or "not null" =>
            Words(key) + (test.Pattern is UnaryPatternSyntax ? " provided" : " missing"),
        PrefixUnaryExpressionSyntax pre when pre.IsKind(SyntaxKind.LogicalNotExpression)
            && Condition(pre.Operand) is { } inner => "not (" + inner + ")",
        BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression
            && Condition(binary.Left) is { } left && Condition(binary.Right) is { } right =>
            left + (binary.IsKind(SyntaxKind.LogicalAndExpression) ? " and " : " or ") + right,
        BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression
            && Name(binary.Left) is { Length: > 0 } lhs && Name(binary.Right) is { Length: > 0 } rhs =>
            Words(lhs) + (binary.IsKind(SyntaxKind.EqualsExpression) ? " equals " : " differs from ") + Words(rhs),
        InvocationExpressionSyntax { ArgumentList.Arguments.Count: 1, Expression: MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax type } } call
            when type.Keyword.IsKind(SyntaxKind.StringKeyword) && Name(call) is "IsNullOrEmpty" or "IsNullOrWhiteSpace"
            && Name(call.ArgumentList.Arguments[0].Expression) is { Length: > 0 } value =>
            Words(value) + (Name(call) == "IsNullOrEmpty" ? " missing or empty" : " missing or blank"),
        InvocationExpressionSyntax call when Name(call) is { Length: > 0 } predicate =>
            Words(predicate) + (call.ArgumentList.Arguments.Count == 1 && Name(call.ArgumentList.Arguments[0].Expression) is { Length: > 0 } arg
                ? " (" + Words(arg) + ")" : "(" + call.ArgumentList.Arguments.ToString() + ")"),
        IdentifierNameSyntax or MemberAccessExpressionSyntax => Words(Name(expr)),
        _ => null
    };

    internal static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    internal static string? CreationTitle(BaseObjectCreationExpressionSyntax creation, string entity)
    {
        var fields = creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()
            .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                a.Right is MemberAccessExpressionSyntax m && char.IsUpper(Name(m).FirstOrDefault())).ToList();
        if (fields == null) return null;
        string? Attribute(string suffix) => fields.FirstOrDefault(a => Name(a.Left).EndsWith(suffix, StringComparison.Ordinal))
            is { } field ? Words(Name(field.Right)) : null;
        var status = Attribute("Status") ?? Attribute("State");
        return status == null ? null : "Create " + status + " " + (Attribute("Kind") ?? entity);
    }

    static string Receiver(string name) => Regex.Replace(Words(name), @" (support|service|helper|extensions|utils)$", "");

    public static FlowHint? Describe(string kind, SyntaxNode? syntax)
    {
        if (kind == "decision" && syntax is ExpressionSyntax test && Condition(test) is { Length: > 0 and < 120 } question)
            return new("condition", Words(Name(test)), Capitalize(question) + "?");
        if (kind == "loop" && syntax is ExpressionSyntax collection && syntax.Parent is CommonForEachStatementSyntax)
        {
            var items = collection is IdentifierNameSyntax or MemberAccessExpressionSyntax ? Words(Name(collection)) : "";
            return new("iterate", items, $"Any {(items.Length > 0 ? items : "items")} left to process?");
        }
        if (kind == "return" && syntax is ReturnStatementSyntax { Expression: IdentifierNameSyntax result })
            return new("return", Words(Name(result)), "Return " + Words(Name(result)));
        if (kind == "return" && syntax is ReturnStatementSyntax { Expression: InvocationExpressionSyntax mapping }
            && Words(Name(mapping)) is { } mapper && mapper.StartsWith("map "))
            return new("return", mapper[4..], "Return " + mapper[4..]);
        if (kind != "action") return null;

        var (target, value) = syntax switch
        {
            VariableDeclaratorSyntax v => (v.Identifier.ValueText, v.Initializer?.Value),
            AssignmentExpressionSyntax a when a.IsKind(SyntaxKind.SimpleAssignmentExpression) => (Name(a.Left), a.Right),
            _ => ("", syntax as ExpressionSyntax)
        };
        var subject = Words(target);
        if (syntax is VariableDeclaratorSyntax && value is MemberAccessExpressionSyntax time &&
            Name(time) is "Now" or "UtcNow")
            return new("prepare", "timestamp", "Read the current time");
        if (value is AwaitExpressionSyntax awaited) value = awaited.Expression;
        if (value is BaseObjectCreationExpressionSyntax creation)
        {
            var entity = creation is ObjectCreationExpressionSyntax obj ? Words(Name(obj.Type)) : subject;
            if (entity.Length == 0) return null;
            var title = subject.Length > 0 && syntax is AssignmentExpressionSyntax
                ? "Assign " + subject : "Prepare " + entity;
            if (syntax is VariableDeclaratorSyntax && CreationTitle(creation, entity) is { } description)
                return new("create", entity, description);
            var attributes = creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                    (a.Right is LiteralExpressionSyntax literal && literal.Token.Value is bool ||
                     a.Right is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax qualifier }
                        && char.IsUpper(qualifier.Identifier.ValueText.FirstOrDefault())))
                .Select(a => Words(Name(a.Left)) + " = " + (a.Right is LiteralExpressionSyntax ? a.Right.ToString() : Name(a.Right)))
                .Take(1).FirstOrDefault();
            return new("create", entity, attributes == null ? title : title + " · " + attributes);
        }
        if (syntax is VariableDeclaratorSyntax && value is MemberAccessExpressionSyntax read &&
            read.Expression is IdentifierNameSyntax origin && Name(read).Length > 0 &&
            string.Equals(Name(read), target, StringComparison.OrdinalIgnoreCase))
            return new("extract", Words(Name(origin)), "Use " + subject + " from " + Words(Name(origin)));
        if (value is InvocationExpressionSyntax invocation && Name(invocation) is { Length: > 0 } operation &&
            (operation.EndsWith("Async", StringComparison.Ordinal) || subject.Length == 0))
        {
            var action = Words(operation.EndsWith("Async", StringComparison.Ordinal) ? operation[..^5] : operation);
            var owner = invocation.Expression is MemberAccessExpressionSyntax m ? Receiver(Name(m.Expression)) : "";
            if (action is "apply" or "sync" && owner.Length > 0)
                return new("invoke", subject, Capitalize(action) + " " + owner);
            if (action.Split(' ')[0] is "calculate" or "resolve" or "load" or "build" or "validate" or "ensure"
                or "check" or "register" or "execute" or "queue" or "create" or "verify" or "require" or "guard")
                return new("invoke", subject, Capitalize(action));
            if (action.StartsWith("stage ") && owner.Length > 0)
                return new("invoke", subject, "Stage " + owner);
            if (subject.Length > 0) return new("invoke", subject, "Call " + action);
        }
        if (subject.Length > 0)
            return new(syntax is VariableDeclaratorSyntax ? "prepare" : "assign", subject,
                (syntax is VariableDeclaratorSyntax ? "Prepare " : "Set ") + subject);
        if (value is not InvocationExpressionSyntax call || Name(call) is not { Length: > 0 } name) return null;
        var receiver = call.Expression is MemberAccessExpressionSyntax member ? Words(Name(member.Expression)) : "";
        var verb = Words(name.EndsWith("Async") ? name[..^5] : name);
        if (receiver.Length > 0 && verb is "add" or "remove" or "update")
            return new("invoke", receiver, Capitalize(verb) + (verb == "add" ? " to " : verb == "remove" ? " from " : " ") + receiver);
        if (verb.StartsWith("validate ") || verb.StartsWith("ensure ") || verb.StartsWith("check ") || verb.StartsWith("stage "))
            return new("invoke", receiver, Capitalize(verb));
        return new("invoke", receiver, "Call " + verb);
    }
}
