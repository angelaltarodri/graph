using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Graph.Domain;
using Graph.Infrastructure.Repositories;

namespace Graph.Infrastructure.Storage;

public record Repo(string Id, string Workspace, string Name, string Root);
public record Snapshot(string Id, string Fingerprint, string? Commit, string? Branch, DateTimeOffset At,
    CodeGraph Graph, Dictionary<string, string> Files, AnalysisProfile? Profile = null);
public record Note(string Id, string Label, string Text, string Hash);

public sealed class Catalog
{
    readonly string connection;
    public Catalog(string directory, string self)
    {
        Directory.CreateDirectory(directory);
        connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "graph.db"), Pooling = false }.ToString();
        Execute("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS spaces(id TEXT PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS repos(id TEXT PRIMARY KEY, space TEXT, name TEXT, root TEXT, UNIQUE(space, root));
            CREATE TABLE IF NOT EXISTS profiles(repo TEXT PRIMARY KEY, data BLOB);
            CREATE TABLE IF NOT EXISTS snapshots(repo TEXT, id TEXT, label TEXT, data BLOB, PRIMARY KEY(repo,id));
            CREATE TABLE IF NOT EXISTS notes(repo TEXT, id TEXT, data BLOB, PRIMARY KEY(repo,id));
            CREATE TABLE IF NOT EXISTS runs(repo TEXT, id TEXT, data BLOB, PRIMARY KEY(repo,id));
            INSERT OR IGNORE INTO spaces VALUES ('self','Graph');
            INSERT OR IGNORE INTO repos VALUES ('self','self','Graph',$p0);
            """, self);
    }

    SqliteCommand Open(SqliteConnection db, string sql, object[] args)
    {
        db.Open();
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; ++i) cmd.Parameters.AddWithValue("$p" + i, args[i]);
        return cmd;
    }
    void Execute(string sql, params object[] args)
    {
        using var db = new SqliteConnection(connection);
        using var cmd = Open(db, sql, args);
        cmd.ExecuteNonQuery();
    }
    List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params object[] args)
    {
        using var db = new SqliteConnection(connection);
        using var cmd = Open(db, sql, args);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(map(reader));
        return list;
    }
    static byte[] Pack<T>(T value)
    {
        using var buffer = new MemoryStream();
        using (var zip = new BrotliStream(buffer, CompressionLevel.Fastest)) JsonSerializer.Serialize(zip, value);
        return buffer.ToArray();
    }
    static T Unpack<T>(SqliteDataReader r)
    {
        using var zip = new BrotliStream(r.GetStream(0), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(zip)!;
    }

    public object Spaces() => Query("SELECT id,name FROM spaces ORDER BY rowid", r => new { id = r.GetString(0), name = r.GetString(1) });
    public List<Repo> Repos() => Query("SELECT * FROM repos ORDER BY rowid",
        r => new Repo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
    public Repo Find(string id) => Repos().SingleOrDefault(r => r.Id == id) ?? throw new ArgumentException("Repository not found.");
    public string AddSpace(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80) throw new ArgumentException("Enter a name with up to 80 characters.");
        var id = Guid.NewGuid().ToString("N");
        Execute("INSERT INTO spaces VALUES($p0,$p1)", id, name.Trim());
        return id;
    }
    public string AddRepo(string space, string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) throw new ArgumentException("Enter the absolute path to an existing local folder.");
        var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(path));
        if (dir.Parent == null || dir.LinkTarget != null) throw new ArgumentException("Select the project folder.");
        if (!Query("SELECT id FROM spaces WHERE id=$p0", r => r.GetString(0), space).Any()) throw new ArgumentException("Workspace not found.");
        var existing = Repos().FirstOrDefault(r => r.Workspace == space && r.Root == dir.FullName);
        if (existing != null) return existing.Id;
        var id = Guid.NewGuid().ToString("N");
        Execute("INSERT INTO repos VALUES($p0,$p1,$p2,$p3)", id, space, dir.Name, dir.FullName);
        return id;
    }

    public AnalysisProfile Profile(string repo) =>
        Query("SELECT data FROM profiles WHERE repo=$p0", Unpack<AnalysisProfile>, repo).FirstOrDefault() ?? AnalysisProfile.Default;

    public void SetProfile(string repo, AnalysisProfile profile) =>
        Execute("INSERT OR REPLACE INTO profiles VALUES($p0,$p1)", repo, Pack(profile.Validate()));

    public long StoredBytes(string repo, string id) =>
        Query("SELECT length(data) FROM snapshots WHERE repo=$p0 AND id=$p1", r => r.GetInt64(0), repo, id).Single();

    public void Save(string repo, Snapshot s) =>
        Execute("INSERT OR IGNORE INTO snapshots VALUES($p0,$p1,$p2,$p3)", repo, s.Id,
            $"{s.Branch ?? s.Commit?[..8] ?? "Local"} · {s.At.LocalDateTime:dd/MM HH:mm:ss} · {s.Fingerprint[..Math.Min(7, s.Fingerprint.Length)]}", Pack(s));
    public Snapshot? Load(string repo, string id) =>
        Query("SELECT data FROM snapshots WHERE repo=$p0 AND id=$p1", Unpack<Snapshot>, repo, id).FirstOrDefault();
    public List<Revision> History(string repo) => Query("SELECT id,label FROM snapshots WHERE repo=$p0 ORDER BY rowid DESC LIMIT 60",
        r => new Revision("s:" + r.GetString(0), r.GetString(1), "snapshot"), repo);
    public void Annotate(string repo, Note note) =>
        Execute("INSERT OR REPLACE INTO notes VALUES($p0,$p1,$p2)", repo, note.Id, Pack(note));
    public List<Note> Notes(string repo) => Query("SELECT data FROM notes WHERE repo=$p0", Unpack<Note>, repo);
    public void Record(string repo, TestRun run) =>
        Execute("INSERT OR REPLACE INTO runs VALUES($p0,$p1,$p2)", repo, run.Id, Pack(run));
    public List<TestRun> Runs(string repo) => Query("SELECT data FROM runs WHERE repo=$p0 ORDER BY rowid DESC LIMIT 100",
        Unpack<TestRun>, repo).OrderByDescending(r => r.At).ToList();
}
