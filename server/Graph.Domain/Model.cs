using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Graph.Domain;

public static class Hash
{
    public static string Of(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

public record Node(string Id, string Kind, string Name, string Detail, string? Parent, string Path,
    int Line, int End, string Hash, string? Qualified = null, string? Scenario = null, string[]? Checks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Endpoint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Handles = null);
public record Link(string From, string To, string Kind, int Line,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Site = null);
public record DispatchSite(string From, string Request, int Line, int? Site = null);
public record ServiceBinding(string Owner, int Line, string Contract, string Implementation);
public record CallHint(string Owner, int Site, FlowHint Description);
public record CodeGraph(List<Node> Nodes, List<Link> Links, List<string> Warnings)
{
    // Snapshot-only evidence lets a restarted server reuse per-file analysis.
    public Dictionary<string, List<int>> Unresolved { get; init; } = [];
    public List<DispatchSite> Dispatches { get; init; } = [];
    public List<ServiceBinding> Bindings { get; init; } = [];
    public List<CallHint> Hints { get; init; } = [];
    public List<HostingFact> Hosting { get; init; } = [];
    public List<StoreFact> Store { get; init; } = [];
}
public record Revision(string Value, string Label, string Kind);
public record SourceSet(Dictionary<string, string> Files, string? Commit, string? Branch)
{
    public string Fingerprint => Hash.Of(string.Join("\n", Files.OrderBy(f => f.Key, StringComparer.Ordinal)
        .Select(f => Hash.Of(f.Key) + Hash.Of(f.Value))));
}
public record Result(string NodeId, string Name, string Outcome, double Milliseconds, string? Error);
public record TestRun(string Id, DateTimeOffset At, string? Fingerprint, string Origin, List<Result> Results, int Unmatched);
