# Local data lifecycle

[Storage](../../server/Graph.Infrastructure/Storage/Catalog.cs) · [Configuration](../installation.md) · [Test evidence](../technical-guide.md#test-evidence)

The SQLite catalog holds compressed source copies and graph records, workspaces, repositories, notes and test reports. The browser fetches individual source text on demand. The database is private local material, even if the Graph repository is public.

A note is keyed by registered repository ID and node ID. Saving replaces the prior note across versions that share that identity. A content hash warns when code changed. Renames can detach notes. There is no per-user authentication or note edit history. Anyone with access to the local instance or database can access the data.

The version menu and report history limit displayed records. They do not purge old data. Changing a filter affects subsequent scans. It does not remove source copies from past snapshots. Treat backups like the original source. Use the ignored local data directory for detailed benchmark artifacts.
