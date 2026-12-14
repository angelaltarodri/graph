using Graph.Core.Repositories;

namespace Graph.Api;

// One watcher per open root. A version counter lets the browser coalesce bursts of editor events.
public sealed class RepositoryMonitor : IDisposable
{
    readonly Dictionary<string, FileSystemWatcher> watchers = [];
    long clock;
    public long Version => Interlocked.Read(ref clock);
    public void Changed() => Interlocked.Increment(ref clock);

    public void Watch(string root)
    {
        lock (watchers)
        {
            if (watchers.ContainsKey(root)) return;
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
            };
            void OnChange(string? path)
            {
                if (path == null) return;
                path = path.Replace('\\', '/');
                if (path.EndsWith("obj/project.assets.json") || path is ".git/HEAD" or ".git/packed-refs" || path.StartsWith(".git/refs/") ||
                    (path.StartsWith("TestResults/") && path.EndsWith(".sha256")) ||
                    (!SourceReader.Excluded(path) && (SourceReader.Relevant(path) || !Path.HasExtension(path)))) Changed();
            }
            watcher.Created += (_, e) => OnChange(e.Name);
            watcher.Deleted += (_, e) => OnChange(e.Name);
            watcher.Changed += (_, e) => OnChange(e.Name);
            watcher.Renamed += (_, e) => { OnChange(e.OldName); OnChange(e.Name); };
            watcher.Error += (_, _) => Changed();
            watcher.EnableRaisingEvents = true;
            watchers.Add(root, watcher);
        }
    }
    public void Dispose()
    {
        foreach (var watcher in watchers.Values) watcher.Dispose();
    }
}
