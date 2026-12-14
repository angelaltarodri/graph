using Graph.Domain;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace Graph.Core.Analysis;

// Use only existing restore metadata. No MSBuild evaluation, restore, or assembly execution.
public sealed class PackageMetadata
{
    readonly Dictionary<string, string> manifests = [];
    public string Signature => Hash.Of(string.Join("|", manifests.OrderBy(m => m.Key, StringComparer.Ordinal)
        .Select(m => Hash.Of(m.Key) + Hash.Of(m.Value))));

    public static PackageMetadata Discover(string root, IEnumerable<string> paths)
    {
        var metadata = new PackageMetadata();
        foreach (var project in paths.Where(p => p.EndsWith(".csproj")))
        {
            var file = SafeFile(root, Path.GetDirectoryName(project), "obj", "project.assets.json");
            if (file == null || new FileInfo(file).Length > 32_000_000) continue;
            try { metadata.manifests[project] = File.ReadAllText(file); }
            catch (IOException) { /* A restore may be replacing the file. */ }
            catch (UnauthorizedAccessException) { }
        }
        return metadata;
    }

    static string? SafeFile(string root, params string?[] paths)
    {
        var path = root;
        foreach (var segment in paths.OfType<string>().SelectMany(p => p.Replace('\\', '/').Split('/')))
        {
            if (segment == "") continue;
            if (segment is "." or ".." || segment.Contains(':')) return null;
            path = Path.Combine(path, segment);
            if (!Path.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
        }
        return File.Exists(path) ? path : null;
    }

    internal Dictionary<string, string> References(Project project, CodeGraph graph,
        Dictionary<string, MetadataReference> assemblies)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!manifests.TryGetValue(project.Id, out var json)) return owners;
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var direct = graph.Links.Where(l => l.From == project.Id && l.Kind == "depends" && l.To.StartsWith("pkg:"))
            .Select(l => l.To).Distinct().ToList();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var target = doc.RootElement.GetProperty("targets").EnumerateObject().First().Value;
            var packages = target.EnumerateObject().Where(p => p.Value.TryGetProperty("type", out var t) && t.GetString() == "package")
                .ToDictionary(p => p.Name.Split('/')[0], StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>();
            foreach (var id in direct)
            {
                var name = id[4..].Split('@')[0];
                if (packages.TryGetValue(name, out var item) && id.EndsWith("@" + item.Name.Split('/')[1]))
                    pending.Enqueue(name);
            }
            // Restore metadata also records compile dependencies inherited through project references.
            if (doc.RootElement.TryGetProperty("libraries", out var libraries))
            {
                foreach (var dep in target.EnumerateObject())
                {
                    if (!dep.Value.TryGetProperty("type", out var kind) || kind.GetString() != "project"
                        || !libraries.TryGetProperty(dep.Name, out var library)
                        || !library.TryGetProperty("msbuildProject", out var source)
                        || source.GetString() is not string linkedPath
                        || !project.References.Contains(ProjectReader.ResolveReference(project.Id, linkedPath))
                        || !dep.Value.TryGetProperty("dependencies", out var inherited)) continue;
                    foreach (var package in inherited.EnumerateObject())
                        pending.Enqueue(package.Name);
                }
            }
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.TryDequeue(out var name))
            {
                if (!visited.Add(name) || !packages.TryGetValue(name, out var pkg)) continue;
                if (pkg.Value.TryGetProperty("dependencies", out var deps))
                    foreach (var dep in deps.EnumerateObject()) pending.Enqueue(dep.Name);
                if (!pkg.Value.TryGetProperty("compile", out var refs)) continue;
                foreach (var entry in refs.EnumerateObject().Where(e => e.Name.EndsWith(".dll")))
                {
                    var path = SafeFile(cache, pkg.Name.ToLowerInvariant(), entry.Name);
                    if (path == null) continue;
                    var assembly = Path.GetFileNameWithoutExtension(path);
                    if (!assemblies.ContainsKey(assembly))
                        assemblies[assembly] = MetadataReference.CreateFromFile(path);
                    var owner = direct.FirstOrDefault(id => id.Equals("pkg:" + pkg.Name.Replace('/', '@'), StringComparison.OrdinalIgnoreCase));
                    if (owner != null) owners[assembly] = owner;
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException
            or IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or IndexOutOfRangeException)
        {
            graph.Warnings.Add($"Partial package metadata for {project.Name}");
        }
        return owners;
    }
}
