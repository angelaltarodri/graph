# Graph model and invariants

[Domain records](../../server/Graph.Domain/Model.cs) · [Storage records](../../server/Graph.Infrastructure/Storage/Catalog.cs) · [Projection](../../client/src/model.ts)

- A workspace groups registered repository roots. The same folder registered in two workspaces has distinct note and snapshot namespaces.
- A node has a kind and identifier. Project, folder, file, type, method, test and package nodes form overlapping views. Parent IDs carry containment. Links preserve their source line and kind. See [the relationship legend](../reading-the-map.md).
- A test definition represents a method. A run can carry multiple case outcomes. A test calling a method is evidence of an invocation, not of the business rule asserted. Only matching source fingerprints can produce a current pass.
- A missing edge expresses a limit of the observations. Framework dispatch, runtime ordering and read/write guarantees require their own evidence. MediatR edges preserve the send line, distinguish a single candidate from competing matches, and never claim observed execution.
- A note is a local overlay. It can change the label in the UI without changing the source or compiler identity.

## Control flow

The [flow model](../../server/Graph.Domain/ControlFlow.cs) is local to a selected method and snapshot. The first step and labeled successor IDs encode control flow. IDs are opaque and source line order can differ from traversal order. Several edges can share a target. Loops retain their return edges. Each step has a source range and may have calls to other graph nodes. The client navigates those calls separately to avoid assuming a runtime stack.

Snapshot revision 15 records source offsets for calls and dispatch sites so distinct statements on the same line can link to their own targets. Legacy edges with no offsets remain available on the call graph. The flow reader warns instead of guessing when precise links are unavailable.

## Database evidence

The snapshot stores [mapping and access observations](../../server/Graph.Domain/DatabaseLineage.cs) by owning method, source line and entity identity. The identity combines the declaring assembly name with the qualified CLR type. Each entity must have one distinct explicit table name to enter the projection. Two types can map to the same physical table. Counts describe mapped entities, and each has its own evidence.

Read sites, direct mutations, inferred changes to related or tracked objects and save calls are independent observations. Enclosing conditions describe source context. A save call alone establishes neither a transaction boundary nor a successful write. A foreign key requires explicit model configuration and mapped endpoints. Sharing a call path adds no schema relationship.
