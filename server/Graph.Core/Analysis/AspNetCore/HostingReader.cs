using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis.AspNetCore;

internal static class HostingReader
{
    static bool Contract(INamedTypeSymbol type) =>
        type.ContainingAssembly?.Name == "Microsoft.Extensions.Hosting.Abstractions" &&
        type.ToDisplayString() == "Microsoft.Extensions.Hosting.IHostedService";

    static string Key(INamedTypeSymbol type) => type.ContainingAssembly.Name + ":" +
        type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    public static void Declaration(INamedTypeSymbol? type, Node node, string project, List<HostingFact> facts)
    {
        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false } ||
            type.AllInterfaces.FirstOrDefault(Contract) is not { } contract) return;
        var run = type.GetMembers("ExecuteAsync").OfType<IMethodSymbol>().FirstOrDefault(m => m.IsOverride);
        if (run == null && contract.GetMembers("StartAsync").FirstOrDefault() is { } start)
            run = type.FindImplementationForInterfaceMember(start) as IMethodSymbol;
        var method = run != null && SymbolEqualityComparer.Default.Equals(run.ContainingType, type)
            ? project + "#" + GraphAnalyzer.SymbolKey(run) : null;
        facts.Add(new(node.Id, "worker", node.Line, Key(type), type.Name, method));
    }

    public static bool Entry(IMethodSymbol method)
    {
        if (method.Name != "Main" || !method.IsStatic || method.Arity != 0 ||
            method.ContainingType.IsGenericType || method.MethodKind != MethodKind.Ordinary) return false;
        if (method.Parameters.Length != 0 && method.Parameters is not
            [{ RefKind: RefKind.None, Type: IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_String } }])
            return false;
        return method.ReturnType.ToDisplayString() is "void" or "int" or "System.Threading.Tasks.Task" or
            "System.Threading.Tasks.Task<int>";
    }

    public static void Call(IMethodSymbol target, InvocationExpressionSyntax call, Node owner, List<HostingFact> facts)
    {
        if (target.Name is not ("AddHostedService" or "AddSingleton" or "CreateBuilder" or "CreateSlimBuilder")) return;
        var type = target.ContainingType;
        if (type == null) return;
        var assembly = type.ContainingAssembly.Name;
        var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        if (target.Name is "CreateBuilder" or "CreateSlimBuilder" && assembly == "Microsoft.AspNetCore" &&
            type.ToDisplayString() == "Microsoft.AspNetCore.Builder.WebApplication")
        {
            facts.Add(new(owner.Id, "webHost", line));
            return;
        }
        INamedTypeSymbol? service = null;
        if (target.Name == "AddHostedService" && assembly == "Microsoft.Extensions.Hosting.Abstractions" &&
            type.ToDisplayString() == "Microsoft.Extensions.DependencyInjection.ServiceCollectionHostedServiceExtensions" &&
            target.TypeArguments is [INamedTypeSymbol hosted]) service = hosted;
        if (target.Name == "AddSingleton" && assembly == "Microsoft.Extensions.DependencyInjection.Abstractions" &&
            type.ToDisplayString() == "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions" &&
            target.TypeArguments is [INamedTypeSymbol contract, INamedTypeSymbol impl] && Contract(contract)) service = impl;
        if (service is { TypeKind: TypeKind.Class, IsAbstract: false } && service.AllInterfaces.Any(Contract))
            facts.Add(new(owner.Id, "registration", line, Key(service), service.Name));
    }
}
