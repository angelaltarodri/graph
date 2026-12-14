using Graph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Analysis.AspNetCore;

// Interpret bound symbols, never a bare method name or a project's directory layout.
internal static class FrameworkCalls
{
    public static void Register(IMethodSymbol method, InvocationExpressionSyntax call, Node owner,
        IReadOnlyDictionary<string, string> ids, List<ServiceBinding> bindings)
    {
        if (method.Name is not ("AddScoped" or "AddTransient" or "AddSingleton") ||
            method.ContainingType.ToDisplayString() != "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions" ||
            method.TypeArguments is not [INamedTypeSymbol service, INamedTypeSymbol implementation] ||
            service.TypeKind != TypeKind.Interface || implementation.TypeKind != TypeKind.Class) return;
        var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        foreach (var member in service.GetMembers().OfType<IMethodSymbol>())
        {
            if (implementation.FindImplementationForInterfaceMember(member) is not IMethodSymbol actual ||
                !ids.TryGetValue(GraphAnalyzer.SymbolKey(member), out var contract) ||
                !ids.TryGetValue(GraphAnalyzer.SymbolKey(actual), out var target) || contract == target) continue;
            bindings.Add(new(owner.Id, line, contract, target));
        }
    }

    public static FlowHint? Caption(IMethodSymbol method, InvocationExpressionSyntax call)
    {
        var type = method.ContainingType;
        if (type == null) return null;
        var name = type.OriginalDefinition.ToDisplayString();
        var ns = type.ContainingNamespace.ToDisplayString();
        if (ns == "Microsoft.AspNetCore.Identity" && type.Name == "UserManager" && type.Arity == 1)
        {
            var title = method.Name switch
            {
                "CreateAsync" => method.Parameters.Any(p => p.Name == "password") ? "Create user with password" : "Create user",
                "AddToRoleAsync" => "Assign role to user",
                "AddToRolesAsync" => "Assign roles to user",
                "UpdateAsync" => "Update user",
                "DeleteAsync" => "Delete user",
                "FindByIdAsync" => "Find user by ID",
                "FindByEmailAsync" => "Find user by email",
                _ => null
            };
            return title == null ? null : new("identity", method.Name, title);
        }
        if (name is "Xunit.Assert" or "NUnit.Framework.Assert" or "Microsoft.VisualStudio.TestTools.UnitTesting.Assert")
        {
            if (method.Name is "True" or "IsTrue" or "False" or "IsFalse")
            {
                var yes = method.Name is "True" or "IsTrue";
                var test = call.ArgumentList.Arguments.FirstOrDefault()?.Expression;
                var text = test is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Succeeded" }
                    ? (yes ? "Verify operation succeeded" : "Verify operation did not succeed")
                    : (yes ? "Verify condition is true" : "Verify condition is false");
                return new("assertion", "assertion", text);
            }
            if (method.Name is "Equal" or "AreEqual") return new("assertion", "assertion", "Verify expected value");
        }
        if (name is "Microsoft.AspNetCore.Mvc.ControllerBase" or "Microsoft.AspNetCore.Http.Results" or "Microsoft.AspNetCore.Http.TypedResults")
        {
            var result = method.Name switch
            {
                "BadRequest" => "400 Bad Request",
                "Ok" => "200 OK",
                "Created" or "CreatedAtAction" or "CreatedAtRoute" => "201 Created",
                "NoContent" => "204 No Content",
                "NotFound" => "404 Not Found",
                "Conflict" => "409 Conflict",
                "Unauthorized" => "401 Unauthorized",
                "StatusCode" when call.ArgumentList.Arguments.FirstOrDefault()?.Expression is { } arg => arg.ToString(),
                _ => null
            };
            return result == null ? null : new("http", method.Name, "Return HTTP " + result);
        }
        return null;
    }
}
