using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graph.Core.Testing;

public static class TestDiscovery
{
    public static string? Describe(MethodDeclarationSyntax method)
    {
        var marker = method.AttributeLists.SelectMany(a => a.Attributes).FirstOrDefault(a =>
            Regex.Replace(a.Name.ToString().Split('.').Last(), "Attribute$", "") is
            "Test" or "Fact" or "Theory" or "TestCase" or "TestMethod" or "DataTestMethod" or "TestCaseSource");
        if (marker == null) return null;
        var display = marker.ArgumentList?.Arguments.FirstOrDefault(a =>
            a.NameEquals?.Name.ToString() is "DisplayName" or "TestName")?.Expression as LiteralExpressionSyntax;
        if (display != null) return display.Token.ValueText;
        var summary = Regex.Match(method.GetLeadingTrivia().ToString(), @"<summary>(.+?)</summary>", RegexOptions.Singleline);
        if (summary.Success) return Regex.Replace(summary.Groups[1].Value.Replace("///", ""), @"\s+", " ").Trim();
        return Humanize(method.Identifier.ValueText);
    }

    // Describe the assertion form, without guessing business intent from variable names.
    public static string[] Assertions(BaseMethodDeclarationSyntax method)
    {
        var checks = new List<string>();
        foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax access ||
                access.Expression.ToString().Split('.').Last() is not ("Assert" or "CollectionAssert" or "StringAssert"))
                continue;
            var check = access.Name.Identifier.ValueText switch
            {
                "Equal" or "AreEqual" => "Values match",
                "NotEqual" or "AreNotEqual" => "Values differ",
                "True" or "IsTrue" => "Condition is true",
                "False" or "IsFalse" => "Condition is false",
                "NotNull" or "IsNotNull" => "A value is present",
                "Null" or "IsNull" => "Value is null",
                "Single" => "Exactly one match",
                "Contains" => "Expected item is present",
                "DoesNotContain" => "Unexpected item is absent",
                "Empty" => "Collection is empty",
                "NotEmpty" => "Collection has items",
                "Throws" or "ThrowsAsync" or "ThrowsException" => "An exception is raised",
                _ => null
            };
            if (check != null && !checks.Contains(check)) checks.Add(check);
        }
        return checks.ToArray();
    }

    public static string Humanize(string name) =>
        Regex.Replace(name.Replace('_', ' '), @"(?<=[\p{Ll}0-9])(?=\p{Lu})", " ").Trim();
}
