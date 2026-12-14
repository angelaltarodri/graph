---
{"id":"GRAPH-003","status":"done","parent":null,"depends_on":["GRAPH-001"],"branch":"main","delivery":"integrated","updated":"2026-12-13"}
---
# GRAPH-003 · Analysis profiles and diagnostics

## Scope and acceptance

Apply exclusions before source reads for folders and Git revisions. Persist the profile per repository and surface time, input size and snapshot storage.

## Evidence and boundaries

[Profile tests](../../server/Graph.Tests/ProfileTests.cs), [workflow](../../client/tests/workflow.mjs) and [scope decision](../decisions/ADR-004-analysis-scope.md).

## Next step

Review additional SDK conventions using focused examples.
