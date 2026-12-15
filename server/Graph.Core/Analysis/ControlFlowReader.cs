using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Graph.Core.Analysis;

/// <summary>Projects a selected saved declaration without rebuilding the solution.</summary>
public static partial class ControlFlowReader
{
    public static ControlFlow Read(CodeGraph graph, IReadOnlyDictionary<string, string> files, string owner)
    {
        var node = graph.Nodes.FirstOrDefault(n => n.Id == owner && n.Kind is "method" or "test")
            ?? throw new ArgumentException("Method unavailable in this snapshot.");
        var reader = new Reader(graph, files, node);
        return reader.Build();
    }

    // Assign every statement its normal successor. Lower blocks from the end so
    // both arms share one continuation, even with nested exits and loop jumps.
    private sealed partial class Reader(CodeGraph graph, IReadOnlyDictionary<string, string> files, Node method, int depth = 0)
    {
        readonly ILookup<string, ServiceBinding> bindings = graph.Bindings.ToLookup(b => b.Contract);
        readonly ILookup<int, CallHint> hints = graph.Hints.Where(h => h.Owner == method.Id).ToLookup(h => h.Site);
        readonly Dictionary<string, SyntaxNode> roots = [];
        readonly Dictionary<string, bool> throwing = [];
        ScenarioReader? scenario;
        readonly List<FlowStep> steps = [];
        readonly HashSet<string> warnings = [];
        readonly ILookup<int?, Link> sites = graph.Links.Where(e => e.From == method.Id &&
            e.Kind is "calls" or "tests" or "dispatch" or "candidate").ToLookup(e => e.Site);
        readonly record struct Jumps(int? Break = null, int? Continue = null);

        SyntaxNode? Declaration(Node node)
        {
            if (!files.TryGetValue(node.Path, out var text)) return null;
            if (!roots.TryGetValue(node.Path, out var root))
                roots[node.Path] = root = CSharpSyntaxTree.ParseText(text).GetRoot();
            if (node.Id == node.Path + "#main" && Hash.Of(root.ToString()) == node.Hash) return root;
            return root.DescendantNodes().FirstOrDefault(n =>
                n is BaseMethodDeclarationSyntax or LambdaExpressionSyntax &&
                Line(n) == node.Line && Hash.Of(n.ToString()) == node.Hash);
        }

        public ControlFlow Build()
        {
            var syntax = Declaration(method);
            if (syntax == null || syntax.ContainsDiagnostics)
                return new(method.Id, null, [], ["No matching, parseable declaration in this snapshot."]);
            return BuildBody(syntax);
        }

        ControlFlow BuildBody(SyntaxNode syntax)
        {
            scenario = new ScenarioReader(graph, method, Declaration, depth == 0 ? syntax : Declaration(method)!);
            if (sites[null].Any()) warnings.Add("This snapshot lacks precise call sites. Rescan to follow helpers.");
            if (graph.Unresolved.TryGetValue(method.Path, out var lines) &&
                lines.Any(line => line >= method.Line && line <= method.End))
                warnings.Add("Some calls in this source range could not be resolved. Inspect the source before following effects.");
            var end = Step("exit", null, depth == 0 ? "End of method" : "End of callback");
            if (depth != 0)
            {
                var last = syntax.GetLocation().GetLineSpan().EndLinePosition.Line + 1;
                steps[end] = steps[end] with { Line = last, End = last };
            }
            int? first = syntax switch
            {
                BaseMethodDeclarationSyntax { Body: { } body } => Statement(body, end, default),
                BaseMethodDeclarationSyntax { ExpressionBody.Expression: { } expr } => ExpressionBody(expr),
                LambdaExpressionSyntax { Body: BlockSyntax block } => Statement(block, end, default),
                LambdaExpressionSyntax { Body: ExpressionSyntax expr } => ExpressionBody(expr),
                CompilationUnitSyntax unit => Block(unit.Members.OfType<GlobalStatementSyntax>()
                    .Select(s => s.Statement), end, default),
                _ => null
            };
            if (first == null) return new(method.Id, null, [], ["This declaration has no executable body."]);
            var reachable = new HashSet<int>();
            var pending = new Stack<int>();
            pending.Push(first.Value);
            while (pending.TryPop(out var id))
                if (reachable.Add(id))
                    foreach (var edge in steps[id].Branches) pending.Push(edge.To);
            return new(method.Id, first, steps.Where(s => reachable.Contains(s.Id)).OrderBy(s => s.Line)
                .ThenByDescending(s => s.Id).ToList(), warnings.Order().ToList(), scenario.Parameters);
        }

        static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        static string Compact(SyntaxNode syntax, int limit = 160)
        {
            var text = string.Join(' ', syntax.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length > limit ? text[..limit] + "…" : text;
        }

        static InvocationExpressionSyntax? OuterCall(SyntaxNode? syntax, bool forCaption = false)
        {
            var value = syntax switch
            {
                ReturnStatementSyntax ret => ret.Expression,
                VariableDeclaratorSyntax v => v.Initializer?.Value,
                AssignmentExpressionSyntax a => a.Right,
                ExpressionSyntax expression => expression,
                _ => null
            };
            // Looking through a negation for a caption must not turn its
            // operand into a primary call for delegation or scenario inputs.
            if (!forCaption)
                return (value is AwaitExpressionSyntax a ? a.Expression : value) as InvocationExpressionSyntax;
            while (true)
            {
                switch (value)
                {
                    case AwaitExpressionSyntax awaited: value = awaited.Expression; break;
                    case ParenthesizedExpressionSyntax parens: value = parens.Expression; break;
                    case PrefixUnaryExpressionSyntax n when n.IsKind(SyntaxKind.LogicalNotExpression):
                        value = n.Operand; break;
                    default: return value as InvocationExpressionSyntax;
                }
            }
        }

        FlowHint? Caption(string kind, SyntaxNode? syntax, InvocationExpressionSyntax? primary)
        {
            var call = primary ?? OuterCall(syntax, forCaption: true);
            var hint = call == null ? null : hints[call.SpanStart].FirstOrDefault()?.Description;
            if (hint != null && (primary != null || hint.Role is "query" or "lookup" or "condition" or "return"))
            {
                if (kind == "action" && hint.Role == "query" && hint.Subject.Length > 0 &&
                    call is { Expression: MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax select } } &&
                    StepDescription.Name(call) == "ToList" && StepDescription.Name(select) == "Select" &&
                    select.ArgumentList.Arguments is [{ Expression: SimpleLambdaExpressionSyntax { Body: InvocationExpressionSyntax builder } }] &&
                    StepDescription.Words(StepDescription.Name(builder)).StartsWith("build "))
                    return new("assign", hint.Subject, "Build " + hint.Subject);
                if (kind == "return" || kind == "action" && hint.Role != "http") return hint;
                if (kind == "decision" && hint.Role == "condition" && syntax is not PrefixUnaryExpressionSyntax &&
                    GuardDescription.Query(call!) is { } match) return match;
                if (kind is "decision" or "loop" && hint.Role == "condition") return hint;
            }
            if (kind == "decision" && syntax is ExpressionSyntax test && GuardDescription.RequiredFields(test) != null)
                return new("guard", "Required fields missing", "Any required fields missing?");
            if (kind == "decision" && LookupCheck(syntax) is { } check) return check;
            return StepDescription.Describe(kind, syntax);
        }

        // A null check only reads as a failed search directly after a lookup
        // into that local. Unrelated parameters and explicit defaults stay generic.
        FlowHint? LookupCheck(SyntaxNode? syntax)
        {
            if (syntax?.Parent is not IfStatementSyntax { Parent: BlockSyntax block } branch) return null;
            var name = syntax switch
            {
                BinaryExpressionSyntax { Left: IdentifierNameSyntax id } b when b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression) => id.Identifier.ValueText,
                IsPatternExpressionSyntax { Expression: IdentifierNameSyntax id, Pattern: ConstantPatternSyntax p }
                    when p.Expression.IsKind(SyntaxKind.NullLiteralExpression) => id.Identifier.ValueText,
                _ => null
            };
            if (name == null) return null;
            var index = block.Statements.IndexOf(branch);
            if (index < 1 || block.Statements[index - 1] is not LocalDeclarationStatementSyntax
                { Declaration.Variables: [var variable] } || variable.Identifier.ValueText != name ||
                OuterCall(variable, forCaption: true) is not { } call ||
                hints[call.SpanStart].FirstOrDefault()?.Description is not { Role: "lookup" } lookup) return null;
            return new("condition", lookup.Subject, StepDescription.Capitalize(lookup.Subject) + " not found?");
        }

        static string Source(SyntaxNode? syntax) => syntax switch
        {
            null => "",
            { Parent: CommonForEachStatementSyntax loop } when loop.Expression == syntax =>
                loop.SyntaxTree.GetText().ToString(TextSpan.FromBounds(loop.SpanStart, loop.CloseParenToken.Span.End)),
            StatementSyntax and not (ReturnStatementSyntax or ThrowStatementSyntax) => Compact(syntax, 420),
            _ => syntax.ToString()
        };

        int Step(string kind, SyntaxNode? syntax, string label, int? next = null,
            TextSpan? slice = null, FlowHint? caption = null)
        {
            var id = steps.Count;
            var calls = new List<FlowCall>();
            var primary = slice == null ? OuterCall(syntax) : null;
            if (syntax != null && syntax is not (AnonymousFunctionExpressionSyntax or ForStatementSyntax) && kind != "unknown")
            {
                // Calls in nested lambdas and local functions have separate execution contexts.
                var positions = syntax.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax
                    and not LocalFunctionStatementSyntax).Where(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax)
                    .Where(n => slice == null || slice.Value.Contains(n.SpanStart)).Select(n => n.SpanStart).Distinct();
                foreach (var position in positions)
                {
                    foreach (var link in sites[position])
                    {
                        var outer = primary?.SpanStart == position;
                        calls.Add(new(link.To, link.Kind, link.Line, outer, ValidationCandidate:
                            outer && link.Kind == "calls" && CanInspectValidation(primary!, link.To)));
                        var matches = bindings[link.To].ToArray();
                        foreach (var binding in matches)
                            calls.Add(new(binding.Implementation, matches.Length == 1 ? "implementation" : "possibleImplementation",
                                link.Line, outer, binding.Owner, binding.Line));
                    }
                }
            }
            var source = slice is { } span ? syntax!.SyntaxTree.GetText().ToString(span).Trim() : Source(syntax);
            var hint = caption ?? Caption(kind, syntax, primary);
            ControlFlow? callback = null;
            if (primary != null && kind is "action" or "return")
            {
                var blocks = primary.ArgumentList.Arguments.Select(a => a.Expression)
                    .OfType<LambdaExpressionSyntax>().Where(l => l.Body is BlockSyntax).ToArray();
                if (blocks.Length == 1 && depth == 0)
                    callback = new Reader(graph, files, method, depth + 1).BuildBody(blocks[0]);
                else if (blocks.Length > 0) warnings.Add($"L{Line(primary)} · Additional callbacks require source inspection.");
            }
            var step = new FlowStep(id, kind, label, syntax == null ? method.End : Line(syntax),
                syntax?.GetLocation().GetLineSpan().EndLinePosition.Line + 1 ?? method.End, source, [], calls,
                hint, syntax?.SpanStart, syntax?.Span.End, callback,
                kind == "decision" && syntax is ExpressionSyntax condition ? scenario!.Read(condition) : null,
                kind == "action" ? ScenarioReader.CreatedMember(syntax) : null,
                primary != null && calls.Any(c => c.Primary) ? scenario!.Forwarded(primary) : null);
            if (slice is { } part)
            {
                var lines = syntax!.SyntaxTree.GetLineSpan(part);
                step = step with { Line = lines.StartLinePosition.Line + 1, End = lines.EndLinePosition.Line + 1,
                    StartOffset = part.Start, EndOffset = part.End, CreatedMember = null };
            }
            steps.Add(step);
            if (next != null) Connect(id, "Next", next.Value);
            return id;
        }

        void Connect(int from, string label, int to) => steps[from].Branches.Add(new(label, to));

        int Choice(ExpressionSyntax test, int yes, int no)
        {
            var id = Step("decision", test, Compact(test));
            Connect(id, "Yes", yes);
            Connect(id, "No", no);
            return id;
        }

        int Block(IEnumerable<StatementSyntax> statements, int next, Jumps jumps)
        {
            foreach (var item in statements.Reverse()) next = Statement(item, next, jumps);
            return next;
        }

        int Loop(ExpressionSyntax test, string label, StatementSyntax body, int next,
            bool after = false, SeparatedSyntaxList<ExpressionSyntax> increments = default)
        {
            var head = Step("loop", test, label);
            var repeat = head;
            foreach (var update in increments.Reverse()) repeat = Action(update, repeat);
            var start = Statement(body, repeat, new(next, repeat));
            Connect(head, "Yes", start);
            Connect(head, "No", next);
            return after ? start : head;
        }

        int Statement(StatementSyntax item, int next, Jumps jumps)
        {
            switch (item)
            {
                case EmptyStatementSyntax or LocalFunctionStatementSyntax: return next;
                case BlockSyntax block: return Block(block.Statements, next, jumps);
                case IfStatementSyntax branch:
                    return Choice(branch.Condition, Statement(branch.Statement, next, jumps),
                        branch.Else == null ? next : Statement(branch.Else.Statement, next, jumps));
                case SwitchStatementSyntax selection:
                    var key = Step("switch", selection.Expression, Compact(selection.Expression));
                    var hasDefault = false;
                    foreach (var section in selection.Sections)
                    {
                        var start = Block(section.Statements, next, jumps with { Break = next });
                        foreach (var label in section.Labels)
                        {
                            hasDefault |= label is DefaultSwitchLabelSyntax;
                            Connect(key, Compact(label).TrimEnd(':'), start);
                        }
                    }
                    if (!hasDefault) Connect(key, "No match", next);
                    return key;
                case WhileStatementSyntax w:
                    return Loop(w.Condition, Compact(w.Condition), w.Statement, next);
                case DoStatementSyntax d:
                    return Loop(d.Condition, Compact(d.Condition), d.Statement, next, after: true);
                case CommonForEachStatementSyntax f:
                    return Loop(f.Expression, "For each item in " + Compact(f.Expression), f.Statement, next);
                case ForStatementSyntax f:
                    var first = f.Condition == null ? Step("loop", f, "Repeat") :
                        Loop(f.Condition, Compact(f.Condition), f.Statement, next, increments: f.Incrementors);
                    if (f.Condition == null)
                    {
                        var repeat = first;
                        foreach (var update in f.Incrementors.Reverse()) repeat = Action(update, repeat);
                        Connect(first, "Next", Statement(f.Statement, repeat, new(next, repeat)));
                    }
                    foreach (var init in f.Initializers.Reverse()) first = Action(init, first);
                    return f.Declaration == null ? first : Local(f.Declaration, first);
                case ContinueStatementSyntax when jumps.Continue is int target:
                    return Step("continue", item, "Continue loop", target);
                case BreakStatementSyntax when jumps.Break is int target:
                    return Step("break", item, "Break", target);
                case ReturnStatementSyntax { Expression: { } result } when WrappedDispatch(result) is int start: return start;
                case ReturnStatementSyntax { Expression: { } value } when HasChoice(value):
                    return Value(value, null, "return", item);
                case ReturnStatementSyntax ret:
                    return Step("return", ret, ret.Expression == null ? "Return" : "Return " + Compact(ret.Expression));
                case ThrowStatementSyntax thr:
                    return Step("throw", thr, ExceptionLabel(thr.Expression));
                case LocalDeclarationStatementSyntax local:
                    return Local(local.Declaration, next);
                case ExpressionStatementSyntax expr:
                    return Action(expr.Expression, next);
                case CheckedStatementSyntax check:
                    return Statement(check.Block, next, jumps);
                case LockStatementSyntax sync:
                    return Step("action", sync.Expression, "Enter lock on " + Compact(sync.Expression),
                        Statement(sync.Statement, next, jumps));
                default:
                    var name = item.Kind().ToString().Replace("Statement", "");
                    warnings.Add($"L{Line(item)} · {name} flow is unresolved. Open the source to continue.");
                    return Step("unknown", item, name + " · inspect source");
            }
        }

        static string ExceptionLabel(ExpressionSyntax? expression) =>
            expression is ObjectCreationExpressionSyntax creation ? "Throw " + creation.Type :
            expression == null ? "Rethrow" : "Throw " + Compact(expression);

        int ExpressionBody(ExpressionSyntax expression) => expression switch
        {
            _ when WrappedDispatch(expression) is int start => start,
            _ when HasChoice(expression) => Value(expression, null, "return", expression),
            ThrowExpressionSyntax thr => Step("throw", thr, ExceptionLabel(thr.Expression)),
            _ => Step("return", expression, "Finish with " + Compact(expression))
        };

        int Local(VariableDeclarationSyntax declaration, int next)
        {
            foreach (var variable in declaration.Variables.Reverse())
            {
                var expression = variable.Initializer?.Value;
                if (expression == null) continue;
                next = HasChoice(expression) ? Value(expression, next, "action", variable)
                    : Step("action", variable, "Set " + variable.Identifier.ValueText + " = " + Summary(expression), next);
            }
            return next;
        }

        static string Summary(ExpressionSyntax expression) => expression switch
        {
            ObjectCreationExpressionSyntax obj => "new " + obj.Type,
            AwaitExpressionSyntax awaited => "await " + Summary(awaited.Expression),
            InvocationExpressionSyntax call => Compact(call.Expression),
            _ => Compact(expression)
        };

        int Action(ExpressionSyntax expression, int next)
        {
            if (expression is AssignmentExpressionSyntax set && set.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && set.Left is IdentifierNameSyntax or MemberAccessExpressionSyntax && HasChoice(set.Right))
                return Value(set.Right, next, "action", set);
            var label = expression is AssignmentExpressionSyntax assignment
                ? Compact(assignment.Left) + " " + assignment.OperatorToken + " " + Summary(assignment.Right)
                : Summary(expression);
            if (expression is InvocationExpressionSyntax call)
            {
                var links = sites[call.SpanStart].ToArray();
                if (links.Length == 1 && links[0].Kind is "calls" or "tests" && ThrowsDirectly(links[0].To))
                    return Step("exceptionCall", expression, label, null);
            }
            return Step("action", expression, label, next);
        }

        // Only infer a terminal helper for a directly bound static synchronous
        // method with a simple straight-line body ending in an explicit throw.
        bool ThrowsDirectly(string target)
        {
            if (throwing.TryGetValue(target, out var known)) return known;
            var node = graph.Nodes.FirstOrDefault(n => n.Id == target);
            var result = node != null && Declaration(node) is MethodDeclarationSyntax m &&
                m.Modifiers.Any(SyntaxKind.StaticKeyword) && !m.Modifiers.Any(SyntaxKind.AsyncKeyword) &&
                !m.ContainsDiagnostics &&
                (m.ExpressionBody?.Expression is ThrowExpressionSyntax ||
                 m.Body is { Statements.Count: > 0 } body && body.Statements.Last() is ThrowStatementSyntax &&
                 body.Statements.SkipLast(1).All(s => s is LocalDeclarationStatementSyntax or ExpressionStatementSyntax));
            return throwing[target] = result;
        }
    }
}
