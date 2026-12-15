namespace Graph.Domain;

// A declaration, a registration site and a deployment are distinct. The map
// groups evidence by its source project and makes no deployment claims.
public record HostingFact(string Owner, string Kind, int Line, string? Identity = null, string? Name = null,
    string? Method = null);
public record HostedWorker(string Identity, string Name, HostingFact[] Registrations, HostingFact[] Declarations);
public record ArchitectureProject(string Id, string Role, HostingFact[] Evidence, HostedWorker[] Workers,
    string[] Routes, int Tests);

public static class SystemArchitecture
{
    public static ArchitectureProject[]? Read(CodeGraph graph)
    {
        if (graph.Hosting.Count == 0) return null; // Snapshot predates discovery.
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        string? Project(string id)
        {
            while (nodes.TryGetValue(id, out var node))
            {
                if (node.Kind == "project") return node.Id;
                if (node.Parent == null) break;
                id = node.Parent;
            }
            return null;
        }

        var facts = graph.Hosting.ToLookup(f => Project(f.Owner));
        var routes = graph.Nodes.Where(n => n.Endpoint != null).ToLookup(n => Project(n.Id));
        var tests = graph.Nodes.Where(n => n.Kind == "test").ToLookup(n => Project(n.Id));
        var declared = graph.Hosting.Where(f => f.Kind == "worker").ToLookup(f => f.Identity);
        var registered = graph.Hosting.Where(f => f.Kind == "registration").ToLookup(f => f.Identity);
        return graph.Nodes.Where(n => n.Kind == "project").Select(project =>
        {
            var id = project.Id;
            var evidence = facts[id].Where(f => f.Kind is not ("worker" or "registration")).ToArray();
            bool Has(string kind) => evidence.Any(f => f.Kind == kind);
            var endpoints = routes[id].Select(n => n.Id).ToArray();
            var workers = facts[id].Where(f => f.Kind == "registration" ||
                f.Kind == "worker" && !registered.Contains(f.Identity))
                .GroupBy(f => f.Identity!)
                .Select(g => new HostedWorker(g.Key, g.First().Name!, g.Where(f => f.Kind == "registration").Distinct().ToArray(),
                    declared[g.Key].Distinct().ToArray()))
                .OrderBy(w => w.Name, StringComparer.Ordinal).ToArray();
            var role = Has("testProject") ? "tests" :
                Has("loose") || Has("unknown") ? "unknown" :
                Has("library") ? "library" :
                Has("webSdk") || Has("webHost") ? endpoints.Length > 0 ? "api" : "web" :
                Has("workerSdk") ? "workerHost" :
                Has("executable") || Has("entry") || Has("topLevel") ? "executable" :
                Has("sdk") ? "library" : "unknown";
            return new ArchitectureProject(id, role, evidence, workers, endpoints, tests[id].Count());
        }).ToArray();
    }
}
