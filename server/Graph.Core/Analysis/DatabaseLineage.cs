using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis;

// Keep facts independent of the resolved model. A mapping in another file can move
// without invalidating the query that references its CLR type.
public record StoreFact(string Owner, string Entity, string Kind, int Line, string Detail,
    string? Related = null, string? Condition = null);

public record TableMapping(string Id, string Name, string Entity, string Owner, int Line);
public record TableAccess(string Owner, string Table, string Kind, int Line, string Via, string? Condition);
public record TableKey(string Child, string Parent, string Property, string Owner, int Line);
public record SaveSite(string Owner, int Line, string Via, string? Condition);
public record DatabaseLineage(List<TableMapping> Tables, List<TableAccess> Accesses, List<TableKey> Keys,
    List<SaveSite> Saves, int Unmapped)
{
    public static DatabaseLineage Resolve(IReadOnlyList<StoreFact> facts)
    {
        var groups = facts.Where(f => f.Kind == "map").GroupBy(f => f.Entity);
        var tables = new Dictionary<string, TableMapping>();
        foreach (var group in groups)
        {
            // Conflicting mappings can belong to different DbContexts. Do not choose one.
            if (group.Select(m => m.Detail).Distinct().Count() != 1) continue;
            var map = group.First();
            tables.Add(map.Entity, new(Hash.Of(map.Entity), map.Detail, map.Entity.Split('.', ':').Last(), map.Owner, map.Line));
        }
        var result = new DatabaseLineage(tables.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList(), [], [], [], 0);
        int unmapped = 0;
        foreach (var fact in facts)
        {
            if (fact.Kind == "map") continue;
            if (fact.Kind == "save")
            {
                result.Saves.Add(new(fact.Owner, fact.Line, fact.Detail, fact.Condition));
                continue;
            }
            if (!tables.TryGetValue(fact.Entity, out var table))
            {
                if (fact.Kind != "key") unmapped++;
                continue;
            }
            if (fact.Kind == "key")
            {
                if (fact.Related != null && tables.TryGetValue(fact.Related, out var principal))
                    result.Keys.Add(new(table.Id, principal.Id, fact.Detail, fact.Owner, fact.Line));
                continue;
            }
            result.Accesses.Add(new(fact.Owner, table.Id, fact.Kind, fact.Line, fact.Detail, fact.Condition));
        }
        return result with { Unmapped = unmapped };
    }
}

internal static class StoreReader
{
    private static string Key(ITypeSymbol type) => type.ContainingAssembly?.Name + ":" +
        type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    private static bool Ef(ITypeSymbol? type) => type?.ContainingNamespace?.ToDisplayString() is
        "Microsoft.EntityFrameworkCore" or "Microsoft.EntityFrameworkCore.Metadata.Builders";

    private static ITypeSymbol? Arg(ITypeSymbol? type, string name) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } t && t.Name == name && Ef(t)
            ? t.TypeArguments[0] : null;

    private static bool Context(ITypeSymbol? type)
    {
        for (var t = type; t != null; t = t.BaseType)
            if (t.Name == "DbContext" && Ef(t)) return true;
        return type?.TypeKind == TypeKind.Interface && type.GetMembers().OfType<IPropertySymbol>()
            .Any(p => Arg(p.Type, "DbSet") != null);
    }

    private static ITypeSymbol? Element(ITypeSymbol? type)
    {
        if (type is IArrayTypeSymbol array) return array.ElementType;
        if (type is INamedTypeSymbol { TypeArguments.Length: 1 } named &&
            named.ContainingNamespace.ToDisplayString() == "System.Collections.Generic") return named.TypeArguments[0];
        return type;
    }

    private static IEnumerable<MemberAccessExpressionSyntax> Chain(ExpressionSyntax root)
    {
        while (root.Parent is MemberAccessExpressionSyntax member && member.Expression == root &&
            member.Parent is InvocationExpressionSyntax call)
        {
            yield return member;
            root = call;
        }
    }

    private static string? When(SyntaxNode node)
    {
        var tests = new List<string>();
        foreach (var parent in node.Ancestors())
        {
            if (parent is IfStatementSyntax branch && !branch.Condition.Span.Contains(node.Span))
                tests.Add(branch.Else?.Span.Contains(node.Span) == true ? "!(" + branch.Condition + ")" : branch.Condition.ToString());
            if (parent is ForEachStatementSyntax loop && loop.Statement.Span.Contains(node.Span))
                tests.Add("for each " + loop.Identifier.ValueText + " in " + loop.Expression);
            if (parent is ConditionalExpressionSyntax choice && !choice.Condition.Span.Contains(node.Span))
                tests.Add(choice.WhenTrue.Span.Contains(node.Span) ? choice.Condition.ToString() : "!(" + choice.Condition + ")");
        }
        tests.Reverse();
        return tests.Count == 0 ? null : string.Join(" · ", tests);
    }

    private static string? Operation(string name) => name switch
    {
        "Add" or "AddAsync" or "AddRange" or "AddRangeAsync" => "insert",
        "Update" or "UpdateRange" or "ExecuteUpdate" or "ExecuteUpdateAsync" => "update",
        "Remove" or "RemoveRange" or "ExecuteDelete" or "ExecuteDeleteAsync" => "delete",
        _ => null
    };

    public static void Observe(Node method, SyntaxNode body, SemanticModel model, List<StoreFact> output)
    {
        var facts = new List<StoreFact>();
        var members = body.DescendantNodes().OfType<MemberAccessExpressionSyntax>().ToArray();
        var tracked = new Dictionary<ISymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        var added = new Dictionary<ISymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        ITypeSymbol? Type(ExpressionSyntax expression) => model.GetTypeInfo(expression).Type;
        ISymbol? Symbol(ExpressionSyntax expression) => model.GetSymbolInfo(expression).Symbol;

        void Add(ExpressionSyntax at, ITypeSymbol entity, string kind, string via, ITypeSymbol? related = null) =>
            facts.Add(new(method.Id, Key(entity), kind, Line(at), via, related == null ? null : Key(related),
                kind is "key" or "map" ? null : When(at)));

        void Insert(ExpressionSyntax argument, ITypeSymbol entity)
        {
            if (argument is IdentifierNameSyntax && Symbol(argument) is ISymbol symbol) added[symbol] = entity;
            if (argument is BaseObjectCreationExpressionSyntax { Initializer: { } init })
                Initializer(init);
        }

        void Initializer(InitializerExpressionSyntax init)
        {
            foreach (var item in init.Expressions.OfType<AssignmentExpressionSyntax>())
                if (item.Right is BaseObjectCreationExpressionSyntax && Type(item.Right) is { } child)
                    Add(item, child, "related", item.Left + " · new dependent");
        }

        foreach (var member in members)
        {
            var name = member.Name.Identifier.ValueText;
            var call = member.Parent as InvocationExpressionSyntax;
            if (call != null && call.Expression == member)
            {
                if (name == "ToTable" && Arg(Type(member.Expression), "EntityTypeBuilder") is { } mapped)
                {
                    var args = call.ArgumentList.Arguments;
                    if (args.Count == 0 || model.GetConstantValue(args[0].Expression).Value is not string table) continue;
                    if (args.Count > 1 && args[1].Expression is not AnonymousFunctionExpressionSyntax)
                    {
                        var schema = model.GetConstantValue(args[1].Expression);
                        if (!schema.HasValue) continue;
                        if (schema.Value is string s && s.Length > 0) table = s + "." + table;
                    }
                    Add(member.Name, mapped, "map", table);
                }
                if (name is "HasOne" or "HasMany" && Arg(Type(member.Expression), "EntityTypeBuilder") is { } source)
                {
                    var fk = Chain(call).FirstOrDefault(m => m.Name.Identifier.ValueText == "HasForeignKey");
                    if (fk?.Parent is not InvocationExpressionSyntax keyCall) continue;
                    var target = Navigation(call, model);
                    if (target == null) continue;
                    var dependent = name == "HasMany" ? target : source;
                    if (fk.Name is GenericNameSyntax explicitType &&
                        Type(explicitType.TypeArgumentList.Arguments[0]) is { } declared) dependent = declared;
                    if (Key(dependent) != Key(source) && Key(dependent) != Key(target)) continue;
                    var property = keyCall.ArgumentList.Arguments.FirstOrDefault()?.Expression;
                    if (property == null) continue;
                    var selector = property is LambdaExpressionSyntax lambda ? lambda.Body : property;
                    var label = selector is MemberAccessExpressionSyntax path ? path.Name.ToString() : selector.ToString();
                    Add(fk.Name, dependent, "key", label, Key(dependent) == Key(source) ? target : source);
                }
                if (name is "SaveChanges" or "SaveChangesAsync" && Context(Type(member.Expression)))
                    facts.Add(new(method.Id, "", "save", Line(member.Name), name, Condition: When(member)));
                if (Operation(name) is { } op && Context(Type(member.Expression)) &&
                    call.ArgumentList.Arguments.FirstOrDefault()?.Expression is { } item && Element(Type(item)) is { } entity)
                {
                    Add(member.Name, entity, op, name);
                    if (op == "insert") Insert(item, entity);
                }
            }

            // Binding the receiver type avoids treating a List.Add or a DTO property as a DbSet operation.
            if (name != "Set" && (member.Name is not IdentifierNameSyntax || call?.Expression == member)) continue;
            ExpressionSyntax set = name == "Set" && call != null ? call : member;
            if (Arg(Type(set), "DbSet") is not { } row) continue;
            var chain = Chain(set).ToArray();
            // Add/Remove on a materialized collection changes memory only. Bulk
            // operations, in contrast, may follow a query filter.
            var write = chain.FirstOrDefault(m => Operation(m.Name.Identifier.ValueText) != null &&
                (m.Expression == set || m.Name.Identifier.ValueText.StartsWith("Execute", StringComparison.Ordinal)));
            if (write != null)
            {
                var action = write.Name.Identifier.ValueText;
                var kind = Operation(action)!;
                Add(write.Name, row, kind, name + "." + action);
                if (kind == "insert" && write.Parent is InvocationExpressionSyntax invoke &&
                    invoke.ArgumentList.Arguments.FirstOrDefault()?.Expression is { } value) Insert(value, row);
                continue;
            }
            if (chain.Length == 0 || chain[0].Name.Identifier.ValueText is "Attach" or "AttachRange" or "Entry") continue;
            Add(member.Name, row, "read", name);
            foreach (var link in chain)
            {
                var verb = link.Name.Identifier.ValueText;
                if (verb is not ("Include" or "ThenInclude" or "Select") ||
                    link.Parent is not InvocationExpressionSyntax query || Navigation(query, model) is not { } nav) continue;
                Add(link.Name, nav, "read", verb + " · " + nav.Name);
            }
            if (chain.Any(m => m.Name.Identifier.ValueText.StartsWith("AsNoTracking", StringComparison.Ordinal))) continue;
            if (set.Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault() is { } variable &&
                model.GetDeclaredSymbol(variable) is ILocalSymbol local && Key(local.Type) == Key(row)) tracked[local] = row;
        }

        if (added.Count > 0 || tracked.Count > 0)
        {
            foreach (var variable in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                if (variable.Initializer?.Value is BaseObjectCreationExpressionSyntax { Initializer: { } init } &&
                    model.GetDeclaredSymbol(variable) is { } symbol && added.ContainsKey(symbol)) Initializer(init);
            foreach (var member in members)
            {
                if (member.Parent is AssignmentExpressionSyntax nested && nested.Left == member &&
                    member.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax root } navigation &&
                    Symbol(root) is ILocalSymbol trackedRoot && tracked.ContainsKey(trackedRoot) &&
                    Type(navigation) is { IsReferenceType: true, SpecialType: SpecialType.None } nestedRow)
                    Add(member.Name, nestedRow, "tracked", member.Name + " · navigation assignment");
                if (member.Expression is not IdentifierNameSyntax id || Symbol(id) is not ILocalSymbol local) continue;
                if (member.Parent is AssignmentExpressionSyntax assignment && assignment.Left == member)
                {
                    if (tracked.TryGetValue(local, out var parent) && assignment.Right is not BaseObjectCreationExpressionSyntax)
                        Add(member.Name, parent, "tracked", member.Name + " · property assignment");
                    if ((added.ContainsKey(local) || tracked.ContainsKey(local)) && assignment.Right is BaseObjectCreationExpressionSyntax &&
                        Type(assignment.Right) is { } child)
                        Add(member.Name, child, "related", member.Name + " · new dependent");
                }
                if ((added.ContainsKey(local) || tracked.ContainsKey(local)) && member.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add" } collection &&
                    collection.Parent is InvocationExpressionSyntax invocation &&
                    invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression is BaseObjectCreationExpressionSyntax created &&
                    Type(created) is { } dependent) Add(collection.Name, dependent, "related", member.Name + ".Add");
            }
        }
        output.AddRange(facts.Distinct().OrderBy(f => f.Line));
    }

    private static ITypeSymbol? Navigation(InvocationExpressionSyntax call, SemanticModel model)
    {
        var arg = call.ArgumentList.Arguments.FirstOrDefault()?.Expression;
        if (arg is LambdaExpressionSyntax { Body: ExpressionSyntax expression })
        {
            if (expression is PostfixUnaryExpressionSyntax { OperatorToken.Text: "!" } suppressed)
                expression = suppressed.Operand;
            if (expression is not MemberAccessExpressionSyntax member) return null;
            var type = Element(model.GetTypeInfo(member).Type);
            return type is { IsReferenceType: true, SpecialType: SpecialType.None, TypeKind: not TypeKind.Error } ? type : null;
        }
        return call.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax generic }
            ? model.GetTypeInfo(generic.TypeArgumentList.Arguments[0]).Type : null;
    }
}
