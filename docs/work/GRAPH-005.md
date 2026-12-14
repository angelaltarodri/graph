---
{"id":"GRAPH-005","status":"active","parent":null,"depends_on":["GRAPH-001"],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-005 · Execution flow and framework dispatch

## Scope and acceptance

Trace a request through a mediator to the matching handler and its calls. Label inferred dispatch, show evidence and preserve ambiguous candidates.

## Evidence and boundaries

The [portability study](../experiments/EXP-005.md) adds controller attribute aliases, suppression checks and direct inline Minimal API routes. [HttpRoutes](../../server/Graph.Core/Analysis/AspNetCore/HttpRoutes.cs) identifies each supported lambda as the owner of its own evidence. See the [Business Flow milestones](GRAPH-019.md) for the summary view and planned scenario selection.

The [navigation study](../experiments/EXP-003.md) followed an attributed endpoint to a candidate handler. [Framework evidence](../../server/Graph.Core/Analysis/MediatR/MediatorDispatch.cs) resolves request types, including overloaded handlers, and represents ambiguous targets separately. The [guard reader](../../server/Graph.Core/Analysis/GuardReader.cs) exposes selected local conditions with source links. See the [walkthrough](../user-guide.md#start-with-an-api-operation) for the inspector and [evidence rules](../reading-the-map.md).

[Operation context](../experiments/EXP-008.md) covers a unique bound interface member mapped through a supported generic service registration. The inspector links to the registration and retains competing implementations separately. See the [evidence model](../architecture/graph-model.md#business-flow).

## Next step

See [control flow validation](../experiments/EXP-006.md) for local branch order. Investigate factory registrations and framework pipelines. Keep runtime behavior separate from static candidates.
