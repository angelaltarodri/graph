using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis;

public record Guard(int Line, string Condition, string Action, string? Field);

/// <summary>Read only the selected declaration in the saved source. No assumptions about runtime paths.</summary>
public static class GuardReader
{
    public static List<Guard> Read(Node node, string text)
    {
        if (node.Kind != "method") return [];
        var tree = CSharpSyntaxTree.ParseText(text);
        var declaration = tree.GetRoot().DescendantNodes()
            .Where(n => n is BaseMethodDeclarationSyntax or LambdaExpressionSyntax)
            .FirstOrDefault(m => m.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == node.Line &&
                Hash.Of(m.ToString()) == node.Hash);
        if (declaration == null) return [];
        var result = new List<Guard>();
        foreach (var branch in declaration.DescendantNodes(n => n == declaration ||
            n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax).OfType<IfStatementSyntax>())
        {
            var first = branch.Statement is BlockSyntax block ? block.Statements.FirstOrDefault() : branch.Statement;
            string? field = null;
            string action;
            if (first is ThrowStatementSyntax thrown)
                action = thrown.Expression is ObjectCreationExpressionSyntax ex ? $"Throws {ex.Type}" : "Throws";
            else if (first is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } &&
                     call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Throw" })
            {
                action = $"Calls {call.Expression}";
                if (call.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal
                    && literal.Token.Value is string value && value.Length is > 0 and <= 96 &&
                    value.All(c => char.IsLetterOrDigit(c) || c is '_' or '.')) field = value;
            }
            else continue;
            result.Add(new(branch.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                branch.Condition.ToString(), action, field));
        }
        return result;
    }
}
