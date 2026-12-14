# Vision and boundaries

Graph helps a developer enter an unfamiliar codebase, locate the implementation of a change, and inspect test evidence before accepting it. Existing code may have inconsistent folders and mixed responsibilities. A repository is a source of files. It may contain many applications, libraries or workers.

## In scope

- Navigate from an operation, method, package or test to the corresponding version of the source.
- Follow implementation changes across working copies, Git revisions and local snapshots.
- Trace operations to explicit mappings in the **current** EF Core model and explore a table's readers and potential writers. See [Database lineage](../work/GRAPH-006.md).
- Over time, connect processes to events and recovery paths. Keep inferred descriptions separate from compiler evidence and observed outcomes.

## Explicit exclusions

The product owner excluded **historical database schema evolution** and **exact reconstruction or replay of historical migrations**. Keep migration history out of routine source analysis. The excluded history is distinct from comparing Git revisions of application code.

## Deferred research

Formula equivalence, semantic duplicate detection and general failure simulation require more evidence. See [research](../research/README.md) for the criteria for revisiting them.
