# Graph model and invariants

[Domain records](../../server/Graph.Domain/Model.cs) · [Storage records](../../server/Graph.Infrastructure/Storage/Catalog.cs) · [Projection](../../client/src/model.ts)

- A workspace groups registered repository roots. The same folder registered in two workspaces has distinct note and snapshot namespaces.
- A node has a kind and identifier. Project, folder, file, type, method, test and package nodes form overlapping views. Parent IDs carry containment. Links preserve their source line and kind. See [the relationship legend](../reading-the-map.md).
- A test definition represents a method. A run can carry multiple case outcomes. A test calling a method is evidence of an invocation, not of the business rule asserted. Only matching source fingerprints can produce a current pass.
- A missing edge expresses a limit of the observations. Framework dispatch, runtime ordering and read/write guarantees require their own evidence. MediatR edges preserve the send line, distinguish a single candidate from competing matches, and never claim observed execution.
- A note is a local overlay. It can change the label in the UI without changing the source or compiler identity.

## System architecture

Snapshot revision 18 records hosting observations with the owning project, type or method ID and a source line. [SystemArchitecture](../../server/Graph.Domain/SystemArchitecture.cs) resolves ownership through the containment tree. It projects each project once. Routes belong to their declaring project. Test counts describe discovered methods, including a single method for a parameterized test.

Explicit test configuration takes precedence over executable output. Loose files and unresolved output settings remain unclassified. Explicit library output takes precedence over a web SDK. Web evidence plus at least one recognized route suggests a Web API. A Worker SDK suggests a worker host. An executable declaration, a supported static Main or top-level statements can suggest an executable. An ordinary SDK project without such evidence defaults to a library.

The projection groups registrations by project and implementation identity. The key includes assembly and qualified type definition. Multiple registration sites for the same worker remain available. Declarations can live in another project. Unmatched declarations stay visible under their own project. A registration in a shared library stays there until a caller can be established. The diagram has no deployment, activation or process-count semantics.

## Functional modules

[FunctionalModules](../../server/Graph.Domain/FunctionalModules.cs) uses the selected project's HTTP handlers and uniquely resolved registered worker methods as entries. Only methods in this project and transitively referenced non-test projects participate in classification. Test callers are linked separately. The projection leaves the source graph intact.

1. Prefer a named boundary on the entry itself. Look for a name after a feature, module or capability marker, or an application or domain layer. Prefer qualified namespaces to folders. Ignore common technical folders such as handlers and contracts.
2. Otherwise examine dispatch targets, or direct method calls when there is no dispatch. One identified area can suggest ownership. Keep conflicting areas and competing handlers unassigned. A controller or literal route segment can supply a separate, weaker route group. Unnamed workers remain available for review.
3. Walk calls and unique dispatch from assigned entries. Continue through named methods belonging to represented areas. Stop at unassigned, shared and unnamed targets. Visit each source method once and collect every cross-group call site by ordered pair. A dependency can exist in both directions. Test counts are distinct methods with direct test edges to mapped code.

A module identifier folds the area name within this project view. Different responsibilities with the same name can merge. Wrappers, missing references, dynamic routing and interfaces can hide dependencies. Source conventions alone cannot establish runtime ownership, activation, coverage or business intent. See [the experiment](../experiments/EXP-011.md).

## Control flow

The [flow model](../../server/Graph.Domain/ControlFlow.cs) is local to a selected method and snapshot. The first step and labeled successor IDs encode control flow. IDs are opaque and source line order can differ from traversal order. Several edges can share a target. Loops retain their return edges. Each step has a source range and may have calls to other graph nodes. Control flow navigates those calls separately. A supported callback has its own local step IDs and entry.

Snapshot revision 15 records source offsets for calls and dispatch sites so distinct statements on the same line can link to their own targets. Legacy edges with no offsets remain available on the call graph. The flow reader warns instead of guessing when precise links are unavailable.

## Business flow

[Business flow](../../client/src/features/business-flow/business-model.ts) projects the selected control flow. Each original step maps to a visible card. An expanded group restores the original successor IDs, labels and call sites. A terminal error can be folded into a guard only if it has a single incoming branch. A hidden exit still counts toward the operation total. The inspector shows which answer leads to it. Independent joins, loops, early returns and unknown boundaries stay explicit.

[Source captions](../../server/Graph.Core/Analysis/StepDescription.cs) use syntax and names from the selected snapshot. A caption is a reading aid. Its phrasing is independent of how calls, writes, saves and exceptions are resolved. Tests belong to the method they invoke. A group must not inherit an assertion or pass result from a method link.

Snapshot revision 16 adds source offsets to EF Core sites. Match each access or save to a unique step of the same method using its half-open source span. For older snapshots, use the line only if it identifies one step. Ambiguous sites remain available in database lineage without a step attribution.

Snapshot revision 17 records [framework hints and service bindings](../../server/Graph.Core/Analysis/AspNetCore/FrameworkCalls.cs). Hints are scoped by owner and call offset. A binding records the declaring registration, line, interface member and implementation member. The reader matches the bound overload and returns every observed candidate. It never chooses between multiple registrations. Missing binding evidence on older snapshots requires a new scan.

Revision 19 adds [LINQ captions](../../server/Graph.Core/Analysis/LinqCalls.cs) for selected outer calls bound to `Enumerable`, `Queryable` and EF Core's asynchronous query extensions. These cover lookups, collection creation, predicates, aggregates, filtering, projection, grouping and sorting. Unresolved calls, unrelated methods and snapshots without these hints keep the generic descriptions. An immediate null check on a local declared by an implicit-default lookup can read as a failed search. This interpretation cannot distinguish a missing match from a matching null element. Captions supply no database or scenario evidence.

The [operation view](../../client/src/features/business-flow/operation.ts) preserves root IDs and assigns separate display IDs to nested occurrences. A step retains its method, local ID, source offset and context. Only normal exits resume the caller. A supplied callback has its own terminal paths. Its execution and timing remain unknown. Evidence matching excludes the enclosing callback call from attribution of its body. Folding never crosses an ownership or callback boundary.

[Conditional values](../../server/Graph.Core/Analysis/ExpressionFlow.cs) are read from the saved source on demand. Selected local initializations, assignments, returns and direct initializer fields can split at `?:` or `?? throw`. Each modeled test and arm has a separate source span. An arm that throws has no continuation. Other arms rejoin the following initializer or statement when one exists. A recognized HTTP result wrapping one awaited dispatch can expose the handler before the response. These projections reuse revision 19 snapshots.

The overview can inspect a validation body in the root or its first delegated layer. Closing a validation card only changes the presentation. Scenario reachability uses its expanded decisions. Repeated visits retain separate display IDs and input bindings. Only supported direct argument paths are forwarded. A mediator dispatch alone supplies no field mapping. The number of modeled throws counts occurrences and cannot establish complete exception coverage.

## Scenario evidence

[Scenario terms](../../server/Graph.Domain/ScenarioRule.cs) describe a bounded predicate on a decision in a saved method. Leaves distinguish literals, parameter paths, assumed state and unknown expressions. A call result is an assumption unless a supported expression and its source evidence supply the operation. The reader never invokes a target. UI values remain independent of the stored graph, annotations and test results.

A [scenario](../../client/src/features/scenario/scenario.ts) uses three-valued logic. False can resolve a conjunction with an unknown operand. True can resolve a disjunction. A missing value remains unknown even when an explicit null would activate a default. Reachability starts at the projected entry and follows the displayed successors. Only a resolved binary choice can exclude an alternative. A join remains possible if any retained edge reaches it. Each skipped step points back to a blocked edge and the source decision that removed it.

## Database evidence

The snapshot stores [mapping and access observations](../../server/Graph.Domain/DatabaseLineage.cs) by owning method, source line and entity identity. The identity combines the declaring assembly name with the qualified CLR type. Each entity must have one distinct explicit table name to enter the projection. Two types can map to the same physical table. Counts describe mapped entities, and each has its own evidence.

Read sites, direct mutations, inferred changes to related or tracked objects and save calls are independent observations. Enclosing conditions describe source context. A save call alone establishes neither a transaction boundary nor a successful write. A foreign key requires explicit model configuration and mapped endpoints. Sharing a call path adds no schema relationship.
