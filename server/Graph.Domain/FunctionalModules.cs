namespace Graph.Domain;

public record ModuleEntry(string Node, string Reason, string[] Evidence);
public record FunctionalModule(string Id, string Name, string Kind, ModuleEntry[] Entries, string[] Tests);
public record ModuleConnection(string From, string To, Link[] Sites);
public record ModuleMap(FunctionalModule[] Modules, ModuleConnection[] Connections, int UnresolvedWorkers);

// Module membership is a hypothesis over a single host. Never turn it into a
// call edge or assume code is deployed because it belongs to a named folder.
public static class FunctionalModules
{
    private sealed record Group(string Id, string Name, string Kind);
    private static readonly Group Unassigned = new("unknown", "Unassigned", "unknown");

    public static ModuleMap Read(CodeGraph graph, string project)
    {
        var projects = SystemArchitecture.Read(graph) ?? [];
        var host = projects.SingleOrDefault(p => p.Id == project && p.Role != "tests")
            ?? throw new ArgumentException("Application unavailable in this snapshot.");
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        var eligible = projects.Where(p => p.Role != "tests").Select(p => p.Id).ToHashSet();
        var references = graph.Links.Where(e => e.Kind == "depends" && eligible.Contains(e.To)).ToLookup(e => e.From);
        var scope = new HashSet<string> { project };
        var queue = new Queue<string>(scope);
        while (queue.TryDequeue(out var id))
            foreach (var edge in references[id])
                if (scope.Add(edge.To)) queue.Enqueue(edge.To);
        bool InScope(Node n)
        {
            while (n.Parent != null && nodes.TryGetValue(n.Parent, out var parent)) n = parent;
            return scope.Contains(n.Id);
        }
        var methods = graph.Nodes.Where(n => n.Kind == "method" && InScope(n)).ToDictionary(n => n.Id);
        var calls = graph.Links.Where(e => e.Kind is "calls" or "dispatch" or "candidate" &&
            methods.ContainsKey(e.From) && methods.ContainsKey(e.To)).ToLookup(e => e.From);
        var hints = methods.Values.ToDictionary(n => n.Id, Hint);
        var entries = new Dictionary<string, List<ModuleEntry>>();
        var groups = new Dictionary<string, Group>();
        var owners = new Dictionary<string, string>();
        var unresolved = 0;
        foreach (var route in host.Routes) AddEntry(route);
        foreach (var worker in host.Workers.Where(w => w.Registrations.Length > 0))
        {
            if (worker.Declarations is [{ Method: { } method }] && methods.ContainsKey(method)) AddEntry(method);
            else unresolved++;
        }

        void AddEntry(string id)
        {
            if (!methods.TryGetValue(id, out var node) || owners.ContainsKey(id)) return;
            var (group, reason, evidence) = Classify(node, calls[id].ToArray(), hints);
            groups.TryAdd(group.Id, group);
            if (!entries.TryGetValue(group.Id, out var list)) entries[group.Id] = list = [];
            list.Add(new(id, reason, evidence));
            owners[id] = group.Id;
            queue.Enqueue(id);
        }

        // Visit a named method only if its area also owns an entry. Stop at
        // shared helpers, ambiguity and unowned code instead of guessing a caller's scope.
        var sites = new List<(string From, string To, Link Site)>();
        var visited = new HashSet<string>();
        while (queue.TryDequeue(out var id))
        {
            if (!visited.Add(id) || owners[id] == Unassigned.Id) continue;
            foreach (var edge in calls[id])
            {
                if (edge.Kind == "candidate") continue;
                if (!owners.TryGetValue(edge.To, out var target))
                {
                    if (hints[edge.To] is not { } hint || !groups.ContainsKey(hint.Id)) continue;
                    owners[edge.To] = target = hint.Id;
                }
                if (target == Unassigned.Id) continue;
                if (owners[id] != target) sites.Add((owners[id], target, edge));
                queue.Enqueue(edge.To);
            }
        }
        var tests = graph.Links.Where(l => l.Kind == "tests" && owners.ContainsKey(l.To))
            .ToLookup(l => owners[l.To], l => l.From);
        var modules = groups.Values.Select(g => new FunctionalModule(g.Id, g.Name, g.Kind,
            entries[g.Id].ToArray(), tests[g.Id].Distinct().Order(StringComparer.Ordinal).ToArray()))
            .OrderBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var connections = sites.GroupBy(x => (x.From, x.To))
            .Select(g => new ModuleConnection(g.Key.From, g.Key.To, g.Select(s => s.Site).ToArray()))
            .OrderBy(c => c.From, StringComparer.Ordinal).ThenBy(c => c.To, StringComparer.Ordinal).ToArray();
        return new(modules, connections, unresolved);
    }

    private static (Group Group, string Reason, string[] Evidence) Classify(Node node, Link[] links,
        Dictionary<string, Group?> hints)
    {
        if (hints[node.Id] is { } own) return (own, "location", [node.Id]);
        var dispatch = links.Where(e => e.Kind is "dispatch" or "candidate").ToArray();
        var targets = (dispatch.Length > 0 ? dispatch : links)
            .Select(e => e.To).Distinct().ToArray();
        var named = targets.Where(id => hints[id] != null).ToArray();
        var choices = named.Select(id => hints[id]!).DistinctBy(g => g.Id).ToArray();
        if (dispatch.Any(e => e.Kind == "candidate") || choices.Length > 1 ||
            dispatch.Length > 0 && choices.Length == 1 && targets.Length != named.Length)
            return (Unassigned, "ambiguous", dispatch.Length > 0 ? targets : named);
        if (choices.Length == 1) return (choices[0], dispatch.Length > 0 ? "handler" : "call", named);

        // Flat projects still have navigable entry groups. These are weaker
        // than implementation evidence and stay separate even if names match.
        if (node.Endpoint != null)
        {
            if (node.Detail.EndsWith("Controller", StringComparison.OrdinalIgnoreCase) && node.Detail.Length > 10)
                return (new("controller:" + node.Parent, node.Detail[..^10], "route"), "controller", targets);
            var part = node.Endpoint.Split(' ', 2).Last().Split('/', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(s => !s.Equals("api", StringComparison.OrdinalIgnoreCase) &&
                    !s.Contains('{') && !(s.StartsWith('v') && int.TryParse(s.AsSpan(1), out _)));
            if (part != null) return (new("route:" + part.ToLowerInvariant(), part, "route"), "route", targets);
        }
        return (Unassigned, "unknown", targets);
    }

    private static Group? Hint(Node n)
    {
        // Prefer a feature or module boundary over a surrounding technical layer.
        static string? Area(string[] parts)
        {
            string? layer = null;
            for (int i = 0; i + 1 < parts.Length; i++)
            {
                var name = parts[i + 1];
                var lower = name.ToLowerInvariant();
                if (lower is "common" or "shared" or "abstractions" or "infrastructure" or "services"
                    or "commands" or "queries" or "controllers" or "handlers" or "features" or "modules"
                    or "contracts" or "application" or "domain" or "persistence" or "api" or "core") continue;
                switch (parts[i].ToLowerInvariant())
                {
                    case "features" or "modules" or "capabilities": return name;
                    case "application" or "domain": layer ??= name; break;
                }
            }
            return layer;
        }
        var qualified = n.Qualified?.Split('.') ?? [];
        var name = (qualified.Length > 2 && n.Detail != "Minimal API" ? Area(qualified[..^2]) : null)
            ?? Area(n.Path.Split('/')[..^1]);
        return name == null ? null : new("module:" + name.ToLowerInvariant(), name, "module");
    }
}
