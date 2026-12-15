using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Graph.Core.Analysis.StepDescription;

namespace Graph.Core.Analysis;

public static partial class ControlFlowReader
{
    private sealed partial class Reader
    {
        // A name only shortlists calls. The overview still needs an unambiguous
        // target with an inspectable body, real decisions and terminal throws.
        bool CanInspectValidation(InvocationExpressionSyntax call, string target)
        {
            var verb = Words(Name(call)).Split(' ')[0];
            if (verb is not ("validate" or "ensure" or "check" or "guard" or "verify" or "require")) return false;
            if (graph.Nodes.FirstOrDefault(n => n.Id == target) is not { } node ||
                Declaration(node) is not MethodDeclarationSyntax methodSyntax ||
                methodSyntax.Modifiers.Any(m => m.Kind() is SyntaxKind.VirtualKeyword or SyntaxKind.AbstractKeyword
                    or SyntaxKind.OverrideKeyword or SyntaxKind.ExternKeyword)) return false;
            if (call.Parent is AwaitExpressionSyntax) return true;
            if (methodSyntax.ReturnType is QualifiedNameSyntax qualified && qualified.Right.Identifier.ValueText is "Task" or "ValueTask") return false;
            return !methodSyntax.Modifiers.Any(SyntaxKind.AsyncKeyword) &&
                Name(methodSyntax.ReturnType) is not ("Task" or "ValueTask");
        }

        // A resolved result factory wraps the awaited operation. Preserve
        // the HTTP return as a distinct continuation, reachable on success.
        int? WrappedDispatch(ExpressionSyntax expression)
        {
            if (Unwrap(expression) is not InvocationExpressionSyntax { ArgumentList.Arguments:
                    [{ Expression: AwaitExpressionSyntax { Expression: InvocationExpressionSyntax inner } awaited }] } result ||
                hints[result.SpanStart].FirstOrDefault()?.Description is not { Role: "http" } response ||
                sites[inner.SpanStart].Where(l => l.Kind is "dispatch" or "candidate").ToArray()
                    is not [{ Kind: "dispatch" }]) return null;
            var finish = Step("return", result, response.Title, slice: result.Expression.Span, caption: response);
            return Step("action", awaited, Summary(awaited), finish);
        }

        static ExpressionSyntax Unwrap(ExpressionSyntax e)
        {
            while (e is ParenthesizedExpressionSyntax p) e = p.Expression;
            return e;
        }

        static bool BranchValue(ExpressionSyntax e) => Unwrap(e) is ConditionalExpressionSyntax ||
            Unwrap(e) is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.CoalesceExpression)
            && Unwrap(binary.Right) is ThrowExpressionSyntax;

        static bool HasChoice(ExpressionSyntax e) => BranchValue(e) ||
            Unwrap(e) is BaseObjectCreationExpressionSyntax { Initializer: { } init } &&
            init.Expressions.Any(m => m is AssignmentExpressionSyntax a && a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left is IdentifierNameSyntax && BranchValue(a.Right));

        // Only selected values continue. The test, each arm and surrounding
        // initializer fragments have disjoint source ranges and call sites.
        int Value(ExpressionSyntax value, int? next, string kind, SyntaxNode owner)
        {
            var target = owner switch
            {
                VariableDeclaratorSyntax variable => Words(variable.Identifier.ValueText),
                AssignmentExpressionSyntax assignment => Words(Name(assignment.Left)),
                _ => ""
            };
            var expr = Unwrap(value);
            if (expr is ThrowExpressionSyntax thr)
            {
                var missing = value.Parent is ConditionalExpressionSyntax
                    {
                        Condition: IsPatternExpressionSyntax
                        {
                            Pattern: RecursivePatternSyntax
                                { Type: null, PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: 0 }
                        }
                    } t && t.WhenFalse == value ||
                    value.Parent is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.CoalesceExpression);
                return Step("throw", thr, ExceptionLabel(thr.Expression), caption: missing && target.Length > 0
                    ? new("reject", target, "Reject missing " + target) : null);
            }
            if (expr is ConditionalExpressionSyntax ternary)
            {
                var yes = Value(ternary.WhenTrue, next, kind, owner);
                var no = Value(ternary.WhenFalse, next, kind, owner);
                var id = Choice(ternary.Condition, yes, no);
                var hint = steps[id].Hint;
                steps[id] = steps[id] with { Hint = new("choice", target, hint?.Title ?? Compact(ternary.Condition) + "?") };
                return id;
            }
            if (expr is BinaryExpressionSyntax binary && BranchValue(expr))
            {
                var name = target.Length > 0 ? target : Words(Name(binary.Left));
                var title = name.Length == 0 ? "Value missing?" : Capitalize(name) + " missing?";
                var failed = Value(binary.Right, next, kind, owner);
                var resultSpan = owner switch
                {
                    VariableDeclaratorSyntax v => v.Identifier.Span,
                    AssignmentExpressionSyntax a => a.Left.Span,
                    ReturnStatementSyntax ret => ret.ReturnKeyword.Span,
                    _ => binary.OperatorToken.Span
                };
                var available = Step(kind, owner, kind == "return" ? "Return value" : "Use " + name, next,
                    resultSpan, new("assign", name, kind == "return" ? "Return value" : "Use " + name));
                var test = Step("decision", binary.Left, title, caption: new("choice", name, title));
                steps[test] = steps[test] with { Rule = scenario!.Missing(binary.Left) };
                Connect(test, "Yes", failed);
                Connect(test, "No", available);
                return test;
            }
            if (expr is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation && HasChoice(expr))
                return Initializer(owner, creation, init, next, kind, target);

            var action = kind == "return" ? "Return " + Compact(expr) : "Set " + target + " = " + Summary(expr);
            var result = Step(kind, expr, action, next);
            var existing = steps[result].Hint;
            if (kind == "action" && (existing == null || existing.Role == "invoke"))
            {
                var title = existing?.Title ?? "Set " + target + " to " + Compact(expr, 64);
                if (existing != null && target.Length > 0 && !title.Contains(target, StringComparison.OrdinalIgnoreCase))
                    title += " " + target;
                steps[result] = steps[result] with { Hint = new("assign", target, title) };
            }
            return result;
        }

        int Initializer(SyntaxNode owner, BaseObjectCreationExpressionSyntax creation, InitializerExpressionSyntax init,
            int? next, string kind, string target)
        {
            var entity = creation is ObjectCreationExpressionSyntax obj ? Words(Name(obj.Type)) : target;
            var fields = init.Expressions;
            var choices = fields.Select((field, index) => (field, index))
                .Where(p => p.field is AssignmentExpressionSyntax a && a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left is IdentifierNameSyntax && BranchValue(a.Right)).ToList();
            var caption = CreationTitle(creation, entity);
            var preparation = "Prepare " + (caption != null && target.Length > 0 ? target : entity);
            var last = choices[^1].index;
            var start = last + 1 < fields.Count ? fields[last + 1].SpanStart : init.CloseBraceToken.SpanStart;
            var current = Step(kind, owner, "Finish " + entity, next, TextSpan.FromBounds(start, creation.Span.End),
                new(kind == "return" ? "return" : "create", entity,
                    kind == "return" ? "Return " + entity : caption ?? "Create " + entity));
            for (int i = choices.Count - 1; i >= 0; i--)
            {
                var (field, index) = choices[i];
                var set = (AssignmentExpressionSyntax)field;
                current = Value(set.Right, current, "action", set);
                var first = i == 0 ? 0 : choices[i - 1].index + 1;
                if (i > 0 && first == index) continue;
                var from = i == 0 ? owner.SpanStart : fields[first].SpanStart;
                var end = first == index ? init.OpenBraceToken.Span.End : fields[index - 1].Span.End;
                current = Step("action", owner, "Prepare " + entity, current, TextSpan.FromBounds(from, end),
                    new("initialize", entity, preparation));
            }
            return current;
        }
    }
}
