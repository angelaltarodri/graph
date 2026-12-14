---
{"id":"GRAPH-010","status":"active","parent":null,"depends_on":[],"branch":"main","delivery":"integrated","updated":"2026-12-13"}
---
# GRAPH-010 · Dependency explorer

## Scope and acceptance

Distinguish declarations, resolved uses and transitive dependencies. Keep package ownership explicit.

## Evidence and boundaries

Direct declarations and method usage from local restore metadata are available. [Reference tests](../../server/Graph.Tests/ReferenceTests.cs) cover inherited metadata.

## Next step

Show version differences and transitive relationships across workspaces.
