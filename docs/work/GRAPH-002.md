---
{"id":"GRAPH-002","status":"validated","parent":null,"depends_on":["GRAPH-001","GRAPH-003"],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-002 · Large backend validation

## Scope and acceptance

Measure first scan, repeated reads, memory, search, navigation and branch comparison on an existing enterprise repository. Record missing connections and source integrity.

## Evidence and boundaries

[Large backend study](../experiments/EXP-002.md). The study measures Graph. It does not execute the target application or its tests. The initial experiment missed the edit-to-refresh goal. The [incremental study](../experiments/EXP-003.md) met it for isolated edits and compared each result to a full rebuild.

## Next step

Measure a wider set of edits, including restored sessions and public signatures. Preserve comparability with clean scans.
