using Graph.Domain;
namespace Graph.Infrastructure.Repositories;

/// <summary>Selection is evaluated before reading the contents of local or Git files.</summary>
public sealed record AnalysisProfile(string Mode, string[] Exclude)
{
    public static readonly AnalysisProfile Default = new("application-tests", []);

    public AnalysisProfile Validate()
    {
        if (Mode is not ("application" or "application-tests" or "custom"))
            throw new ArgumentException("Choose an analysis profile.");
        if (Mode != "custom") return new(Mode, []);
        var paths = (Exclude ?? []).Select(p => p.Trim().Replace('\\', '/').TrimEnd('/'))
            .Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length > 100 || paths.Any(p => p.Length > 300 || p.Contains(':') || p.Contains('*') ||
            p.Split('/').Any(part => part is "" or "." or "..")))
            throw new ArgumentException("Use one relative path per line, without wildcards or parent directories.");
        return new(Mode, paths);
    }

    public bool Includes(string relative)
    {
        var parts = relative.Split('/');
        if (parts.Any(p => p.Equals("Migrations", StringComparison.OrdinalIgnoreCase) ||
                           p.EndsWith(".Migrations", StringComparison.OrdinalIgnoreCase)) ||
            relative.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase)) return false;
        if (Mode == "application" && parts.Any(IsTestPath)) return false;
        return Mode != "custom" || !Exclude.Any(p => relative.Equals(p, StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
    }

    static bool IsTestPath(string segment)
    {
        var name = segment.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? segment[..^7] : segment;
        return name.Equals("test", StringComparison.OrdinalIgnoreCase)
            || name.Equals("tests", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Tests.cs", StringComparison.OrdinalIgnoreCase);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => Hash.Of(System.Text.Json.JsonSerializer.Serialize(new { Mode, Exclude }));
}
