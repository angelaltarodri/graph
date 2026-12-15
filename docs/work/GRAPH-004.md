---
{"id":"GRAPH-004","status":"active","parent":null,"depends_on":[],"branch":"main","delivery":"integrated","updated":"2026-12-14"}
---
# GRAPH-004 · System architecture

## Scope and acceptance

Identify application entry points separately from repositories and projects. A repository can contain multiple applications. A single application can register several hosted services. Each inferred role must have inspectable evidence or remain unclassified.

## Delivered

**6.1 · Applications and hosted workers** opens [System architecture](../user-guide.md#explore-system-architecture) on the first visit. It groups projects by role, distinguishes worker registrations from declarations, and connects the selection to source, routes, structure and operation views. [EXP-010](../experiments/EXP-010.md) records the portability, navigation and incremental checks.

**6.2 · Functional modules** groups HTTP routes and registered worker entry methods inside the selected project. The [walkthrough](../user-guide.md#explore-functional-modules) covers search, call sites, tests and opening an operation. The [validation study](../experiments/EXP-011.md) checks competing handlers, independent layouts and equivalence after edits.

## Evidence and boundaries

The [model](../architecture/graph-model.md#system-architecture) describes a single repository snapshot. It cannot establish which registrations were executed, how many processes run, where a service is deployed or which other applications it contacts. Source in a library can configure a host elsewhere.

## Next steps

1. **6.3 · Infrastructure**. Connect applications to data stores, external clients and messaging using verifiable access or configuration sites. Keep unresolved destinations visible.
2. **6.4 · Navigation across levels**. Follow an application through its modules to a business operation and back. Preserve scope, evidence and selection at each level.
