using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Graph.Core.Analysis.StepDescription;

namespace Graph.Core.Analysis;

// Bind the outer operation once during analysis. A chain can share one start
// offset, so an inner Where must never supply a caption for an unknown caller.
internal static class LinqCalls
{
    public static FlowHint? Caption(IMethodSymbol method, InvocationExpressionSyntax call)
    {
        var extension = method.ReducedFrom ?? method;
        if (!extension.IsExtensionMethod || call.Parent is MemberAccessExpressionSyntax) return null;
        var type = extension.ContainingType;
        var isAsync = type.Name == "EntityFrameworkQueryableExtensions" &&
            type.ContainingNamespace.ToDisplayString() == "Microsoft.EntityFrameworkCore" &&
            method.Name.EndsWith("Async", StringComparison.Ordinal);
        if (!isAsync && (type.Name is not ("Enumerable" or "Queryable") ||
            type.ContainingNamespace.ToDisplayString() != "System.Linq" ||
            type.ContainingAssembly.Name is not ("System.Linq" or "System.Linq.Queryable"))) return null;
        var operation = isAsync ? method.Name[..^5] : method.Name;

        ExpressionSyntax value = call;
        var negated = false;
        var awaited = false;
        while (value.Parent is ParenthesizedExpressionSyntax or AwaitExpressionSyntax ||
               value.Parent.IsKind(SyntaxKind.LogicalNotExpression))
        {
            value = (ExpressionSyntax)value.Parent!;
            negated ^= value.IsKind(SyntaxKind.LogicalNotExpression);
            awaited |= value is AwaitExpressionSyntax;
        }
        var target = value.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable } => variable.Identifier.ValueText,
            AssignmentExpressionSyntax a when a.IsKind(SyntaxKind.SimpleAssignmentExpression) => Name(a.Left),
            _ => ""
        };
        var returning = value.Parent is ReturnStatementSyntax or ArrowExpressionClauseSyntax;
        var condition = value.Parent is IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax ||
            value.Parent is ForStatementSyntax loop && loop.Condition == value ||
            value.Parent is ConditionalExpressionSyntax choice && choice.Condition == value;
        if (target.Length == 0 && !returning && !condition) return null;

        var arguments = call.ArgumentList.Arguments;
        var receiver = method.ReducedFrom == null
            ? (arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "source") ??
               arguments.FirstOrDefault())?.Expression
            : (call.Expression as MemberAccessExpressionSyntax)?.Expression;
        var items = receiver is IdentifierNameSyntax or MemberAccessExpressionSyntax ? Words(Name(receiver)) : "";
        if (items.Length == 0) items = "items";
        var subject = Words(target);
        var result = subject.Length == 0 ? "item" : subject;
        var predicate = extension.Parameters.Any(p => p.Name == "predicate");
        if (operation is "Any" or "All" or "Contains")
            return Predicate(operation, items, subject, predicate, negated, condition, returning);
        if (condition || negated) return null;

        var matching = predicate ? "matching " + items : items;
        var (action, output) = DescribeQuery(operation, result, items, matching);
        if (action == null) return null;
        if (returning) return new("return", items, "Return " + output);
        var lookup = operation.EndsWith("OrDefault", StringComparison.Ordinal) && (!isAsync || awaited) &&
            !extension.Parameters.Any(p => p.Name == "defaultValue");
        return new(lookup ? "lookup" : "query", subject, action);
    }

    static FlowHint Predicate(string operation, string items, string subject, bool predicate,
        bool negated, bool condition, bool returning)
    {
        var (question, answer) = operation switch
        {
            "Any" when predicate && negated => ($"Are there no matching {items}?", $"no {items} match"),
            "Any" when predicate => ($"Do any {items} match?", $"any {items} match"),
            "Any" when negated => ($"Are there no {items}?", $"there are no {items}"),
            "Any" => ($"Are there any {items}?", $"there are any {items}"),
            "All" when negated => ($"Do any {items} fail to match?", $"any {items} fail to match"),
            "All" => ($"Do all {items} match?", $"all {items} match"),
            _ when negated => ($"Is the value absent from {items}?", $"the value is absent from {items}"),
            _ => ($"Is the value in {items}?", $"the value is in {items}")
        };
        if (condition) return new("condition", items, question);
        if (returning) return new("return", items, "Return whether " + answer);
        return new("query", subject, "Check whether " + answer);
    }

    static (string? Action, string? Output) DescribeQuery(string operation, string result, string items, string matching) =>
        operation switch
        {
            "FirstOrDefault" => ($"Find matching {result}", "the first match or the default value"),
            "First" => ($"Get the first {result}", "the first match"),
            "SingleOrDefault" => ($"Find a single matching {result}", "the single match or the default value"),
            "Single" => ($"Get the single matching {result}", "the single match"),
            "LastOrDefault" => ($"Find the last matching {result}", "the last match or the default value"),
            "Last" => ($"Get the last {result}", "the last match"),
            "ToList" or "ToArray" or "ToHashSet" or "ToDictionary" or "ToLookup" =>
                ("Load " + result, items),
            "Count" or "LongCount" => ("Count " + matching, "the number of " + matching),
            "Sum" => ("Sum " + items, "the sum of " + items),
            "Average" => ("Calculate the average of " + items, "the average of " + items),
            "Min" => ("Find the minimum in " + items, "the minimum in " + items),
            "Max" => ("Find the maximum in " + items, "the maximum in " + items),
            "Where" => ("Filter " + items, "filtered " + items),
            "Select" or "SelectMany" => ("Transform " + items, "transformed " + items),
            "Distinct" or "DistinctBy" => ("Keep distinct " + items, "distinct " + items),
            "GroupBy" => ("Group " + items, "grouped " + items),
            "Order" or "OrderBy" => ("Sort " + items + " in ascending order", "sorted " + items),
            "OrderDescending" or "OrderByDescending" => ("Sort " + items + " in descending order", "sorted " + items),
            "ThenBy" or "ThenByDescending" => ("Break ties in " + items, "sorted " + items),
            _ => (null, null)
        };
}
