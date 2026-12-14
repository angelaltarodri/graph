---
{"id":"GRAPH-005","status":"planned","parent":null,"depends_on":["GRAPH-001"],"branch":"main","delivery":"none","updated":"2026-12-13"}
---
# GRAPH-005 · Execution flow and framework dispatch

## Scope and acceptance

Trace a request through a mediator to the matching handler and its calls. Label inferred dispatch, show evidence and preserve ambiguous candidates.

## Evidence and boundaries

Direct calls and test invocations exist. The [large study](../experiments/EXP-002.md) identifies a gap between request dispatch and implementations.

## Next step

Start with overloaded handlers for several request types, then exercise DI mappings and branch order.
