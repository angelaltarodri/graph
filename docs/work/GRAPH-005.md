---
{"id":"GRAPH-005","status":"active","parent":null,"depends_on":["GRAPH-001"],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-005 · Execution flow and framework dispatch

## Scope and acceptance

Trace a request through a mediator to the matching handler and its calls. Label inferred dispatch, show evidence and preserve ambiguous candidates.

## Evidence and boundaries

The [navigation study](../experiments/EXP-003.md) followed an attributed endpoint to a candidate handler. [Framework evidence](../../server/Graph.Core/Analysis/FrameworkEvidence.cs) resolves request types, including overloaded handlers, and represents ambiguous targets separately. The [guard reader](../../server/Graph.Core/Analysis/GuardReader.cs) exposes selected local conditions with source links. See the [walkthrough](../user-guide.md#start-with-an-api-operation) for the inspector and [evidence rules](../reading-the-map.md).

## Next step

Investigate registration evidence, enclosing branch conditions and ordering. Keep runtime behavior separate from static candidates.
