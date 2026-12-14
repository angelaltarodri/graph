# Vision and boundaries

Graph helps a developer enter an unfamiliar codebase, locate the implementation of a change, and inspect test evidence before accepting it. Existing code may have inconsistent folders and mixed responsibilities. A repository is a source of files. It may contain many applications, libraries or workers.

## In scope

- Navigate from an operation, method, package or test to the corresponding version of the source.
- Follow implementation changes across working copies, Git revisions and local snapshots.
- Over time, connect processes to the **current** data model, affected tables, events, and recovery paths. Keep inferred descriptions separate from compiler evidence and observed outcomes.

## Explicit exclusions

The product owner excluded **historical database schema evolution** and **exact reconstruction or replay of historical migrations**. Keep migration history out of routine source analysis. The excluded history is distinct from comparing Git revisions of application code. Current entity mappings and present-day reads and writes remain relevant to future data lineage.

## Deferred research

Formula equivalence, semantic duplicate detection and general failure simulation require more evidence. See [research](../research/README.md) for the criteria for revisiting them.
