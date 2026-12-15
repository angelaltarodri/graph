# Analysis pipeline

See [implementation and snapshot lifecycle](../technical-guide.md#snapshot-lifecycle) for the detailed algorithm.

1. Select a registered repository and revision. Apply the profile to source candidates before reading or storing their contents.
2. Read project configuration, available restore metadata and source text. Use the source fingerprint for matching evidence and a separate snapshot key for analysis reuse.
3. Resolve declarations, method calls, test methods and dependencies. Collect [EF Core mapping and access evidence](graph-model.md#database-evidence). Do not invent a destination when static binding fails.
4. Persist a versioned graph. Merge notes and report metadata for display. The browser renders a focused neighborhood, with details available for individual calls.

The static graph cannot establish actual execution order or frequency. A matching request and handler can support an inferred connection while runtime registration remains unknown. See [framework dispatch](../work/GRAPH-005.md).

## Incremental analysis

The API serializes scans and retains one local analysis session. A repository or profile switch replaces that session. Git reads and historical views use separate snapshots. An exact cache hit can restore the local analysis from SQLite after restart. The next eligible edit recreates the in-memory Roslyn compilations if necessary.

The reader still acquires and fingerprints every included file. The analyzer uses Roslyn top-level syntax equivalence to identify changes local to a file. It can also accept a new isolated type inside an existing file when the original declarations are preserved, existing sources do not name it and the type cannot add extension methods. Linked source owners are revisited to rebuild aliases. A changed signature, file set, project input, restore signature or uncertain change takes the full path.

During reuse, the compiler replaces changed syntax trees and updates project references. Unchanged file nodes, outgoing calls, per-file unresolved lines and request observations come from the prior graph. The pass regenerates project dependencies, rebuilds the method lookup, binds edited code and matches requests across the combined graph. Full snapshots are still retained. Compiler memory is process-local.

The request matcher checks the declared MediatR send method and the static type of its first argument. It looks up the implementation of the corresponding handler interface. The map distinguishes one candidate from multiple candidates. It does not evaluate the container. The guard reader parses only the selected snapshot file on demand, matches the declaration by line and content hash and skips nested functions.

Project hosting facts are rebuilt from the included project files. [Hosting facts](graph-model.md#system-architecture) from unchanged source files are reused by their owning node ID. Each snapshot view regroups registrations and declarations across projects. Removing a registration can move an unchanged worker declaration back to its library. [Hosting checks](../experiments/EXP-010.md) cover edits and restored sessions.

Unchanged files also retain database observations keyed by method. The API resolves these observations against the complete set of mappings in the requested snapshot. A mapping edit can change which table appears for an unchanged query.

See [incremental tests](../../server/Graph.Tests/IncrementalTests.cs), [the comparison study](../experiments/EXP-003.md) and [lineage validation](../experiments/EXP-004.md).
