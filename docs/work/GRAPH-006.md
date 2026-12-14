---
{"id":"GRAPH-006","status":"active","parent":null,"depends_on":["GRAPH-005"],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-006 · Current database lineage

## Scope and acceptance

Connect an operation to the current tables it may read or write. Start from a table to identify direct readers and potential writers. Keep declared foreign keys distinct from shared use. Each observation must open the corresponding source line in the selected snapshot.

## Evidence and boundaries

The [walkthrough](../user-guide.md#explore-database-lineage) covers both directions. The [validation study](../experiments/EXP-004.md) checks conditional writes, source links, navigation and incremental parity. The first implementation recognizes explicit EF Core mappings and selected access patterns. See the [evidence limits](../reading-the-map.md#reading-database-lineage) and [scope decision](../decisions/ADR-004-analysis-scope.md).

## Next step

Evaluate unresolved access sites and mappings shared across contexts. Extend recognition with focused fixtures. Keep transaction outcomes and recovery paths in [GRAPH-008](GRAPH-008.md).
