using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Graph.Core.Analysis.StepDescription;

namespace Graph.Core.Analysis;

// Keep the question and its positive outcome together. A predicate fragment
// only describes matching rows and never replaces the complete scenario test.
internal static class GuardDescription
{
    public static FlowHint? Query(InvocationExpressionSyntax call)
    {
        if (Name(call) is not ("Any" or "AnyAsync") ||
            call.Expression is not MemberAccessExpressionSyntax method ||
            call.ArgumentList.Arguments.FirstOrDefault()?.Expression is not SimpleLambdaExpressionSyntax
                { Body: ExpressionSyntax body } predicate) return null;

        var source = method.Expression;
        while (source is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax op } &&
            Name(op) is "AsNoTracking" or "Where" or "AsQueryable")
            source = op.Expression;
        if (source is not (IdentifierNameSyntax or MemberAccessExpressionSyntax)) return null;
        var items = Words(Name(source));
        var parameter = predicate.Parameter.Identifier.ValueText;
        bool Field(ExpressionSyntax term) => term is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax id }
            && id.Identifier.ValueText == parameter;
        var matches = new List<string>();
        foreach (var term in Conjuncts(body))
        {
            if (term is PrefixUnaryExpressionSyntax neg && neg.IsKind(SyntaxKind.LogicalNotExpression) && Field(neg.Operand))
            {
                var name = Words(Name(neg.Operand));
                var value = name.StartsWith("is ") ? name[3..] : name;
                return new("guard", $"Matching {items} with {value} set to false", $"Any matching {items} with {value} set to false?");
            }
            if (term is BinaryExpressionSyntax comparison && comparison.IsKind(SyntaxKind.EqualsExpression) &&
                Field(comparison.Left) && comparison.Right is IdentifierNameSyntax)
            {
                matches.Add(Words(Name(comparison.Left)));
            }
        }
        if (matches.Count == 0) return null;
        var fields = string.Join(" and ", matches.Distinct());
        return new("guard", $"Matching {fields} in {items}", $"Matching {fields} in {items}?");
    }

    static IEnumerable<ExpressionSyntax> Conjuncts(ExpressionSyntax body)
    {
        if (body is BinaryExpressionSyntax both && both.IsKind(SyntaxKind.LogicalAndExpression))
        {
            foreach (var item in Conjuncts(both.Left)) yield return item;
            foreach (var item in Conjuncts(both.Right)) yield return item;
        }
        else yield return body;
    }

    // Recognize a fresh empty list, one Add per missing nullable argument, and
    // a final count guard. Any intervening operation invalidates the pattern.
    public static ExpressionSyntax[]? RequiredFields(ExpressionSyntax expr)
    {
        if (expr is not BinaryExpressionSyntax
            { Left: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax list, Name.Identifier.ValueText: "Count" },
              Right: LiteralExpressionSyntax { Token.Value: 0 }, Parent: IfStatementSyntax { Parent: BlockSyntax block } check }
            cmp || !cmp.IsKind(SyntaxKind.GreaterThanExpression)) return null;
        var end = block.Statements.IndexOf(check);
        if (end is < 2 or > 12 || block.Statements[0] is not LocalDeclarationStatementSyntax
            { Declaration.Variables: [{ Initializer.Value: ObjectCreationExpressionSyntax
                { Type: GenericNameSyntax { Identifier.ValueText: "List" }, ArgumentList.Arguments.Count: 0, Initializer: null } } local] }
            || local.Identifier.ValueText != list.Identifier.ValueText) return null;
        var tests = new List<ExpressionSyntax>();
        for (var i = 1; i < end; i++)
        {
            if (block.Statements[i] is not IfStatementSyntax { Else: null, Condition: PrefixUnaryExpressionSyntax
                    { Operand: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax, Name.Identifier.ValueText: "HasValue" } } test } branch
                || !test.IsKind(SyntaxKind.LogicalNotExpression)) return null;
            var action = branch.Statement is BlockSyntax { Statements: [var one] } ? one : branch.Statement;
            if (action is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax
                { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner, Name.Identifier.ValueText: "Add" },
                  ArgumentList.Arguments.Count: 1 } add } || owner.Identifier.ValueText != local.Identifier.ValueText ||
                add.ArgumentList.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText == owner.Identifier.ValueText))
                return null;
            tests.Add(test);
        }
        return tests.ToArray();
    }
}
