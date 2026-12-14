using Graph.Domain;
using System.Diagnostics;
using System.Text;

namespace Graph.Infrastructure.Repositories;

// Reading a project never evaluates MSBuild targets, loads its assemblies or changes the Git checkout.
public static class SourceReader
{
    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
        { "obj", "bin", "node_modules", "dist", "packages", "TestResults", "artifacts", "coverage", "vendor" };
    public static bool Relevant(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".cs" or ".csproj" or ".props" or ".targets" or ".sln" or ".slnx"
        || Path.GetFileName(name) is "global.json" or "packages.lock.json";
    public static bool Excluded(string relative) =>
        relative.Split('/').Any(p => p.StartsWith('.') || Ignored.Contains(p));

    public static SourceSet Local(string root, AnalysisProfile? profile = null)
    {
        profile ??= AnalysisProfile.Default;
        var files = new Dictionary<string, string>();
        var scan = new Stack<DirectoryInfo>();
        scan.Push(new DirectoryInfo(root));
        while (scan.TryPop(out var folder))
        {
            foreach (var file in folder.EnumerateFileSystemInfos())
            {
                if (Excluded(file.Name) || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var relative = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
                if (!profile.Includes(relative)) continue;
                if (file is DirectoryInfo child) scan.Push(child);
                else if (Relevant(file.Name))
                    files[relative] = File.ReadAllText(file.FullName);
            }
        }
        return new(files, Git(root, "rev-parse", "--verify", "HEAD"), Git(root, "branch", "--show-current"));
    }

    public static List<Revision> Versions(string root)
    {
        var branches = Git(root, "for-each-ref", "--format=%(objectname) %(refname:short)", "refs/heads", "refs/remotes");
        var commits = Git(root, "log", "-40", "--format=%H %h %s");
        return Parse(branches, "branch").Concat(Parse(commits, "commit")).ToList();

        static IEnumerable<Revision> Parse(string? rows, string kind) =>
            (rows ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(r => r.Split(' ', 2)).Where(p => p.Length == 2).Select(p => new Revision(p[0], p[1], kind));
    }

    public static string? GitHub(string root)
    {
        var url = Git(root, "remote", "get-url", "origin")?.Replace("git@github.com:", "https://github.com/");
        if (url == null || !System.Text.RegularExpressions.Regex.IsMatch(url, @"^https://github\.com/[\w.-]+/[\w.-]+$")) return null;
        return url.EndsWith(".git") ? url[..^4] : url;
    }

    public static SourceSet AtCommit(string root, string revision, AnalysisProfile? profile = null)
    {
        profile ??= AnalysisProfile.Default;
        if (revision.Length is not (40 or 64) || !revision.All(Uri.IsHexDigit))
            throw new ArgumentException("Invalid Git revision.");
        var tree = Git(root, "ls-tree", "-rz", revision, "--", ".") ?? throw new ArgumentException("Commit not found.");
        var files = new Dictionary<string, string>();
        using var cat = Start(root, "cat-file", "--batch");
        var output = cat.StandardOutput.BaseStream;
        foreach (var entry in tree.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\t', 2);
            if (parts.Length != 2 || !parts[0].StartsWith("100") || Excluded(parts[1]) || !Relevant(parts[1]) || !profile.Includes(parts[1])) continue;
            cat.StandardInput.WriteLine(parts[0].Split(' ')[2]);
            cat.StandardInput.Flush();
            var header = new StringBuilder();
            int b;
            while ((b = output.ReadByte()) >= 0 && b != '\n') header.Append((char)b);
            if (!int.TryParse(header.ToString().Split(' ')[^1], out var size)) throw new IOException("Git object unavailable.");
            var buffer = new byte[size];
            output.ReadExactly(buffer);
            output.ReadByte();
            using var reader = new StreamReader(new MemoryStream(buffer));
            files[parts[1]] = reader.ReadToEnd();
        }
        cat.StandardInput.Close();
        cat.WaitForExit();
        return new(files, revision, null);
    }

    static Process Start(string root, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var proc = Process.Start(info)!;
        proc.BeginErrorReadLine();
        return proc;
    }

    static string? Git(string root, params string[] args)
    {
        if (!Directory.Exists(Path.Combine(root, ".git")) && !File.Exists(Path.Combine(root, ".git"))) return null;
        using var proc = Start(root, args);
        var value = proc.StandardOutput.ReadToEnd().TrimEnd('\n', '\r');
        proc.WaitForExit();
        return proc.ExitCode == 0 ? value : null;
    }
}
