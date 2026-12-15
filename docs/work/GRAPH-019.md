---
{"id":"GRAPH-019","status":"active","parent":null,"depends_on":["GRAPH-005"],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-019 · Portability and Business Flow

## Outcome

A developer can select an operation in an unfamiliar application, follow a short explanation of its decisions and effects and open the exact source for each step. The default analysis must work without repository-specific configuration. Unresolved evidence stays visible.

## Delivery milestones

1. **Portability checks**. Verify equivalent semantics under renamed symbols and reorganized sources. Include unrelated code with misleading names and a real self-analysis. Apply the local backend and Graph development skills without making either a build dependency.
2. **Architecture**. Separate the portable evidence model from compiler, HTTP and storage dependencies. Keep framework recognition in adapters, separate snapshot reads from scan work, and test boundaries and UI navigation independently.
3. **Control flow**. Reconstruct order, conditions, joins, loops and early exits within selected operations. Exercise helpers and inferred dispatch. Retain incomplete paths and verify incremental parity.
4. **Business Flow**. Show a readable sequence with collapsible decisions, source links, effects and related test evidence. Verify the same view on independent operations. Avoid claiming a transaction outcome from save sites.
   - **4.1. Restorable views and operation context**. Distinguish application code from test setup, follow bounded delegations and reopen evidence at the selected step.
5. **Scenario selection**. Let a developer supply request values and assumptions about stored state. Highlight reachable paths, preserve unknown alternatives and explain each exclusion. Include explicit values, defaults and rejection cases.
   - **5.1. Scenario readability**. Retain step types on possible paths. Use a consistent line and arrowhead for each path state.
   - **5.2. Business Flow Intelligence**. Expose supported validation calls and conditional values in the same operation. Keep the caller, rejection sites, assumptions and source links available at both levels.

Runtime observations, complete [failure modeling](GRAPH-008.md) and [TypeScript support](GRAPH-018.md) have separate acceptance criteria.

## Evidence and next step

Milestones 1 and 2 are implemented and validated locally. See [the portability study](../experiments/EXP-005.md) and [dependency boundaries](../technical-guide.md#dependency-boundaries). The local skills are optional developer guidance. The checks run from the repository.

Milestone 3 provides [statement-level control flow](../user-guide.md#follow-control-flow), with [validation and limits](../experiments/EXP-006.md). The diagram exposes branch choices and call navigation. It does not yet propagate input values or combine multiple methods into a business narrative.

Milestone 4 provides [Business flow](../user-guide.md#read-a-business-flow). It summarizes a method and opens related calls individually. Captions are inferred from source. Expand checks, inspect exits and open evidence for local data access or tests. See the [diagram study](../experiments/EXP-007.md).

Milestone 4.1 adds [view links](../user-guide.md#reopen-a-view), test context, selected framework captions, registration evidence, a bounded operation overview and a detailed view of the owning method. See [validation and limits](../experiments/EXP-008.md).

The [LINQ checks](../../server/Graph.Tests/LinqCaptionTests.cs) cover renamed lookups, iteration, negated predicates, misleading names and restored snapshots. A separate local check used a temporary C# example and cached EF Core 9.0.9 reference metadata. Chrome showed the lookup, null check, list and loop captions in [Business flow](../user-guide.md#read-a-business-flow), retained the multiline query and opened the loop's source line from a scenario. The example files stayed unchanged and only Graph ran.

Milestone 5 adds [Scenario Explorer](../user-guide.md#explore-a-scenario) to Business flow. Supply parameters and explicit assumptions, review open decisions, inspect the cause of a skipped step and follow the source. [Scenario checks](../experiments/EXP-009.md) cover direct forwarding, renamed rules, an optional branch, a default and several rejection paths.

Milestone 5.1 simplifies the [scenario legend](../reading-the-map.md#reading-a-scenario). [Visual checks](../experiments/EXP-010.md) cover both branches of a decision, excluded steps, source locations and arrowheads.

Milestone 5.2 adds [validation checks](../user-guide.md#read-a-business-flow), conditional values, guard captions and navigation from a wrapped HTTP result into its handler. [EXP-012](../experiments/EXP-012.md) compares one saved operation across versions and checks independent fixtures.

Further work includes richer expression support, propagation through framework pipelines and calls beyond the supported delegation and validation layers. The framework work in [GRAPH-005](GRAPH-005.md) remains active. Recovery and observed execution stay separate.
