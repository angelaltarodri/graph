using Graph.Domain;
using System.Xml.Linq;

namespace Graph.Core.Analysis;

internal record Project(string Id, string Name, List<string> Sources, List<string> References, bool ImplicitUsings, bool Web)
{
    public bool Worker { get; init; }
    public HashSet<string> Linked { get; } = new(StringComparer.Ordinal);
    public string[] Friends { get; init; } = [];
    public string[] Imports { get; init; } = [];
    public HashSet<string> Removed { get; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static class ProjectReader
{
    public static List<Project> ReadProjects(Dictionary<string, string> files, CodeGraph graph)
    {
        var projects = new List<Project>();
        var versions = files.Where(f => f.Key.EndsWith("Directory.Packages.props")).SelectMany(f =>
            ParseXml(f.Key, f.Value, graph).Descendants("PackageVersion")).ToLookup(
                e => (string?)e.Attribute("Include"), e => (string?)e.Attribute("Version"));
        foreach (var (path, text) in files.Where(f => f.Key.EndsWith(".csproj")).OrderBy(f => f.Key))
        {
            var xml = ParseXml(path, text, graph);
            var attribute = xml.Root?.Attribute("Sdk");
            var sdk = attribute?.Value.Split('/')[0].Trim();
            var web = sdk == "Microsoft.NET.Sdk.Web";
            var worker = sdk == "Microsoft.NET.Sdk.Worker";
            var sdkKind = web ? "webSdk" : worker ? "workerSdk" : sdk == "Microsoft.NET.Sdk" ? "sdk" : "other";
            graph.Hosting.Add(new(path, sdkKind, attribute != null ? Line(attribute) : 1));
            static bool Direct(XElement node) => !node.AncestorsAndSelf().Any(a => a.Attribute("Condition") != null);
            static int Line(XObject node) => ((System.Xml.IXmlLineInfo)node).LineNumber;
            var output = xml.Descendants("OutputType").LastOrDefault();
            if (output != null)
            {
                var kind = !Direct(output) ? "unknown" : output.Value.Trim().ToLowerInvariant() switch
                {
                    "exe" or "winexe" => "executable",
                    "library" => "library",
                    _ => "unknown"
                };
                graph.Hosting.Add(new(path, kind, Line(output)));
            }
            var test = xml.Descendants("IsTestProject").LastOrDefault(Direct);
            var testSdk = xml.Descendants("PackageReference").FirstOrDefault(p => Direct(p) &&
                string.Equals((string?)p.Attribute("Include"), "Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase));
            if (test != null ? test.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) : testSdk != null)
                graph.Hosting.Add(new(path, "testProject", Line(test ?? testSdk!)));
            var project = new Project(path, xml.Descendants("AssemblyName").FirstOrDefault()?.Value
                ?? Path.GetFileNameWithoutExtension(path), [], [],
                xml.Descendants("ImplicitUsings").FirstOrDefault()?.Value != "disable", web)
            {
                Worker = worker,
                Friends = xml.Descendants("InternalsVisibleTo").Where(e => !e.AncestorsAndSelf().Any(a => a.Attribute("Condition") != null))
                    .Select(e => (string?)e.Attribute("Include")).OfType<string>().ToArray(),
                Imports = xml.Descendants("Using").Select(e => (string?)e.Attribute("Include"))
                    .OfType<string>().Where(s => System.Text.RegularExpressions.Regex.IsMatch(s, @"^[a-zA-Z_][a-zA-Z_0-9.]*$")).ToArray()
            };
            foreach (var remove in xml.Descendants("Compile").Where(x => !x.AncestorsAndSelf().Any(e => e.Attribute("Condition") != null))
                .Select(x => (string?)x.Attribute("Remove")).OfType<string>().SelectMany(v => v.Split(';')))
                project.Removed.Add(ResolveReference(path, remove.Trim()));
            // Linked compile items share a physical source node. Resolve only paths already in this profile.
            foreach (var include in xml.Descendants("Compile").Where(x => !x.AncestorsAndSelf().Any(a => a.Attribute("Condition") != null))
                .Select(e => (string?)e.Attribute("Include")).OfType<string>())
            {
                var linked = ResolveReference(path, include);
                if (linked.EndsWith("/*.cs", StringComparison.Ordinal))
                    project.Linked.UnionWith(files.Keys.Where(f => f.EndsWith(".cs") && Folder(f) == Folder(linked)));
                else if (linked.EndsWith(".cs") && files.ContainsKey(linked)) project.Linked.Add(linked);
            }
            projects.Add(project);
            graph.Nodes.Add(new(path, "project", project.Name, web ? "ASP.NET Core" : ".NET", null, path, 1,
                text.Split('\n').Length, Hash.Of(text)));
            foreach (var item in xml.Descendants().Where(x => x.Name.LocalName is "ProjectReference" or "PackageReference"))
            {
                if (item.Attribute("Include")?.Value is not string name) continue;
                int line = ((System.Xml.IXmlLineInfo)item).LineNumber;
                if (item.Name.LocalName == "ProjectReference")
                {
                    if (string.Equals((string?)item.Attribute("ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var target = ResolveReference(path, name);
                    if (files.ContainsKey(target))
                    {
                        project.References.Add(target);
                        graph.Links.Add(new(path, target, "depends", line));
                    }
                    else if (!target.Split('/').Any(p => p.Equals("Migrations", StringComparison.OrdinalIgnoreCase)))
                        graph.Warnings.Add($"Excluded or unresolved reference in {path} · {name}");
                    continue;
                }
                string version = (string?)item.Attribute("Version") ?? item.Element("Version")?.Value
                    ?? versions[name].FirstOrDefault() ?? "Unresolved version";
                var key = $"pkg:{name}@{version}";
                if (!graph.Nodes.Any(n => n.Id == key))
                    graph.Nodes.Add(new(key, "package", name, version, null, path, line, line, Hash.Of(key)));
                graph.Links.Add(new(path, key, "depends", line));
            }
        }
        foreach (var path in files.Keys.Where(p => p.EndsWith(".cs")).Order())
        {
            var parent = projects.Where(p => p.Id != "loose" && path.StartsWith(Folder(p.Id), StringComparison.Ordinal))
                .MaxBy(p => Folder(p.Id).Length);
            if (parent == null)
            {
                parent = projects.FirstOrDefault(p => p.Id == "loose");
                if (parent == null)
                {
                    parent = new Project("loose", "Loose files", [], [], true, false);
                    projects.Add(parent);
                    graph.Hosting.Add(new(parent.Id, "loose", 0));
                    graph.Nodes.Add(new("loose", "project", parent.Name, "C#", null, "", 0, 0, ""));
                }
            }
            if (!parent.Removed.Contains(path) && !parent.Removed.Any(pattern => pattern.EndsWith("/**/*.cs") &&
                path.StartsWith(pattern[..^7], StringComparison.OrdinalIgnoreCase)))
                parent.Sources.Add(path);
        }
        foreach (var project in projects) project.Linked.ExceptWith(project.Sources);
        return projects;
    }

    public static string FileParent(Project project, string path, CodeGraph graph, HashSet<string> folders)
    {
        var relative = Folder(path)[Folder(project.Id).Length..];
        var parent = project.Id;
        foreach (var name in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var id = parent + "/" + name;
            if (folders.Add(id))
                graph.Nodes.Add(new(id, "folder", name, project.Name, parent, "", 0, 0, Hash.Of(id)));
            parent = id;
        }
        return parent;
    }

    static string Folder(string path) => path[..(path.LastIndexOf('/') + 1)];

    internal static string ResolveReference(string from, string to)
    {
        var parts = new List<string>();
        foreach (var part in (Folder(from) + to.Replace('\\', '/')).Split('/'))
        {
            if (part == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            else if (part != "." && part != "") parts.Add(part);
        }
        return string.Join('/', parts);
    }

    static XDocument ParseXml(string path, string text, CodeGraph graph)
    {
        try { return XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (System.Xml.XmlException) { graph.Warnings.Add($"Invalid XML in {path}"); return new(); }
    }
}
