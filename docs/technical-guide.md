# Technical guide

[Graph](../README.md) / Technical guide

## Components

| Component | Entry point | Responsibility |
| --- | --- | --- |
| Angular client | [app.ts](../client/src/app.ts) | Repository state, navigation, comparison, notes, and source viewer |
| Graph projection | [model.ts](../client/src/model.ts) and [canvas.ts](../client/src/canvas.ts) | Visible nodes, SVG paths, zoom, test states, and differences |
| System architecture | [HostingReader.cs](../server/Graph.Core/Analysis/AspNetCore/HostingReader.cs), [SystemArchitecture.cs](../server/Graph.Domain/SystemArchitecture.cs) and [view](../client/src/features/architecture/architecture.ts) | Project roles, entry methods, worker declarations and registration sites |
| Functional modules | [Grouping and links](../server/Graph.Domain/FunctionalModules.cs) and [module view](../client/src/features/architecture/modules.ts) | Inferred boundaries, entry evidence, directional dependencies and test callers |
| Entry point navigation | [entry-points.ts](../client/src/features/navigation/entry-points.ts) | Route grouping, reverse handler lookup and initial focus |
| Business flow | [Step descriptions](../server/Graph.Core/Analysis/StepDescription.cs) and [projection](../client/src/features/business-flow/business-model.ts) | Grouped paths, source references, method tests and local effects |
| Diagram interaction | [Gestures](../client/src/features/viewport/gestures.ts) and [scrollable diagrams](../client/src/features/viewport/scroll-viewport.ts) | Wheel, keyboard, pinch, drag and zoom |
| Control flow | [ControlFlowReader.cs](../server/Graph.Core/Analysis/ControlFlowReader.cs), [layout](../client/src/features/control-flow/flow-model.ts) and [view](../client/src/features/control-flow/control-flow.ts) | Per-method branches, exits, loops, source locations and calls |
| ASP.NET Core | [Program.cs](../server/Graph.Api/Program.cs) and [features](../server/Graph.Api/Features) | Loopback HTTP API, static Angular files, and fingerprint command |
| Domain | [Model.cs](../server/Graph.Domain/Model.cs) | Portable declarations, evidence, source identities and test records |
| Scan lifecycle | [ScanService.cs](../server/Graph.Api/Features/Analysis/ScanService.cs) and [RepositoryMonitor.cs](../server/Graph.Infrastructure/Repositories/RepositoryMonitor.cs) | Snapshot reuse, file notifications, and stamped reports |
| Storage | [Catalog.cs](../server/Graph.Infrastructure/Storage/Catalog.cs) | SQLite workspaces, repositories, snapshots, notes, and runs |
| Source acquisition | [SourceReader.cs](../server/Graph.Infrastructure/Repositories/SourceReader.cs) | Local files, branches, commit trees, and blobs |
| Roslyn | [GraphAnalyzer.cs](../server/Graph.Core/Analysis/GraphAnalyzer.cs) | Declaration and invocation resolution |
| Incremental updates | [AnalysisSession.cs](../server/Graph.Core/Analysis/AnalysisSession.cs) | Change classification, compilation reuse and invalidation |
| Request flow | [HttpRoutes.cs](../server/Graph.Core/Analysis/AspNetCore/HttpRoutes.cs), [MediatorDispatch.cs](../server/Graph.Core/Analysis/MediatR/MediatorDispatch.cs) and [GuardReader.cs](../server/Graph.Core/Analysis/GuardReader.cs) | Controller actions, inline routes, inferred dispatch and source-backed branch checks |
| Database lineage | [DatabaseLineage.cs](../server/Graph.Domain/DatabaseLineage.cs), [projection](../client/src/lineage-model.ts) and [view](../client/src/lineage.ts) | Explicit EF Core mappings, foreign keys, access sites, local conditions and save calls |
| Project metadata | [ProjectReader.cs](../server/Graph.Core/Analysis/ProjectReader.cs) and [PackageMetadata.cs](../server/Graph.Core/Analysis/PackageMetadata.cs) | Project references and optional NuGet compile assets |
| Test analysis | [TestDiscovery.cs](../server/Graph.Core/Testing/TestDiscovery.cs) and [TrxReader.cs](../server/Graph.Core/Testing/TrxReader.cs) | Test labels, assertion patterns and evidence |

## Dependency boundaries

Graph.Domain owns the graph and resolves database observations without Roslyn, ASP.NET Core or SQLite. Graph.Core translates C# syntax and symbols into those records. Graph.Infrastructure reads local inputs, watches directories and stores snapshots. The two adapters depend on the domain independently. [Architecture checks](../server/Graph.Tests/ArchitectureTests.cs) inspect assembly references, exercise evidence without a compiler and load a saved version without a checkout.

Graph.Api wires the modules together. [OpenRepository](../server/Graph.Api/Features/Analysis/OpenRepository.cs) coordinates scans, cache reuse and [report import](../server/Graph.Api/Features/TestEvidence/ReportImporter.cs) behind the existing view route. Opening the working directory can still create a snapshot or import results. [SnapshotReader](../server/Graph.Api/Features/Navigation/SnapshotReader.cs) serves source, guards and lineage from an existing version without running a scan. The map opens in System architecture by default. For method views, the UI keeps the selected method when available and otherwise chooses a connected route, another route, a method or the project structure.

## Snapshot lifecycle

1. The default workspace points to the source tree two directories above the API content root. The app registers a filesystem watcher when a repository is opened. The client polls a change counter every 400 ms while visible. A dialog pauses refresh. Open details display a prompt so unsaved notes can be saved first.
2. The reader applies the [repository profile](../server/Graph.Infrastructure/Repositories/AnalysisProfile.cs) before reading file contents. Paths with a `Migrations` segment or a segment ending in `.Migrations` and files ending in `ModelSnapshot.cs` are excluded for every profile. Git snapshots use local objects through `ls-tree` and `cat-file`. The version menu lists local and remote-tracking branches, the latest 40 commits reachable from HEAD, and up to 60 saved snapshots. No fetch or checkout is required.
3. The source fingerprint uses SHA-256 over sorted relative file paths and decoded file contents. Snapshot IDs also include the profile key, analyzer revision, restore manifest signature, branch and commit. The scanner reuses exact snapshots. On changed input, [incremental analysis](architecture/analysis-pipeline.md#incremental-analysis) can reuse unchanged file evidence and working-tree compilations.
4. The analyzer builds a compilation per project, using in-memory project references. It assigns physical files to the nearest project directory, handles a subset of unconditional `Compile Include` and `Remove` items and recognizes SDK `InternalsVisibleTo` declarations. A linked source can contribute to several compilations while keeping one physical file node. Package metadata reads the first restore target in an existing local `obj/project.assets.json` and available compile assemblies from the NuGet cache. Binding can use dependencies inherited through project references. The package nodes represent direct references. Historical analysis can have incomplete package evidence when local metadata differs from that revision.
5. A snapshot stores source text and graph data together in a compressed SQLite record. The UI receives graph metadata first and requests source by repository, snapshot and node ID. Notes are keyed by repository and node ID. A stored source hash signals possible annotation drift. A changed identity can leave the old note attached only to historical nodes.
6. The client projects a bounded neighborhood, with the full set of recorded connections in details. Comparisons use stable IDs, text hashes, paths and sorted outgoing relationship targets. Structure edges are derived from node parents.

## View links

[View links](../client/src/features/navigation/view-link.ts) use a URL fragment with a page, mode, workspace, repository, revision and an allowlist of view fields. A working directory uses `local`, a branch uses `b:` and its local name, a commit uses its object ID and a saved snapshot uses `s:` and its ID. Branch selection resolves through the repository's enumerated local branches. Pinned comparisons resolve both snapshot IDs in the same catalog.

The client resolves compact symbol keys against the requested version and refuses ambiguous keys. Flow step IDs are local to a projection. A signature derived from the owning methods guards against a changed body. Relocated or changed source selections require a new line selection. Camera, search and step changes replace the current history entry. Navigation between major views creates an entry. Restore waits for the snapshot, diagram data and layout before positioning the viewport. The fragment only describes a view. User-entered searches and filters are visible in browser history.

## Control flow

`GET /api/{repo}/control-flow?snapshot={id}&id={node}` uses the saved declaration and its source hash. The C# reader constructs a statement-level graph on demand from Roslyn syntax. It walks each block backwards using its normal successor, passing the appropriate break and continue targets into loops and switches. It supports if/else, statement switches, foreach, for, while, do, local assignments, returns, explicit throws and selected expression bodies. It keeps compound expressions together. Explicit lock bodies retain their local sequence. It does not model synchronisation or exception unwinding. The result is a source-level projection with explicit unresolved boundaries.

The reader rechecks the bodies of eligible throwing helpers in the same snapshot. It excludes nested callback bodies from the enclosing sequence. The client ranks steps from the entry, setting aside back edges during layout and drawing them again as loop paths. See [the walkthrough](user-guide.md#follow-control-flow) and [EXP-006](experiments/EXP-006.md).

## Business flow

The same control-flow request returns optional syntax-derived captions and source spans. Business flow requests lineage in parallel and reuses it within the current snapshot. The [projection](../client/src/features/business-flow/business-model.ts) follows successors, grouping short sequences of preparations and guards. It retains every source step and stops at shared targets and dispatch boundaries. A recognized object creation following guards can share their card with its access evidence. The [model](architecture/graph-model.md#business-flow) describes old snapshots and ambiguity.

[Operation composition](../client/src/features/business-flow/operation.ts) loads at most six primary delegations one level deep and reuses repeated targets per projection. Candidates include a direct source call in an API entry point, a single inferred handler or a service mapped by a supported generic `AddScoped`, `AddTransient` or `AddSingleton` registration. Competing mappings stay separate. The [framework reader](../server/Graph.Core/Analysis/AspNetCore/FrameworkCalls.cs) also recognizes selected Identity, test assertion and HTTP result calls. Overview and Detailed expose one directly supplied block lambda at a time. See [EXP-008](experiments/EXP-008.md).

The overview also inspects up to eight validation call sites in the root and its primary delegations. It expands up to twelve occurrences, reusing the loaded body for repeated calls. A primary, resolved call with a supported verb such as `Validate` or `Ensure` is only a candidate. A body needs a decision, a throw, a normal continuation and at most 32 steps. Loops, callbacks, ambiguous targets and unknown steps prevent expansion. Summaries keep each rejection separate. More than three throws or a matched write keeps the checks open. See [EXP-012](experiments/EXP-012.md).

Both flow views align parallel branches by parent, reserve distinct ports and horizontal intervals and route long paths outside the rows they span. Hover or focus highlights individual alternatives. See [EXP-007](experiments/EXP-007.md) for checks and limits.

## System architecture

[ProjectReader](../server/Graph.Core/Analysis/ProjectReader.cs) reads SDK, output and test settings from project XML without evaluating MSBuild. The source adapter recognizes ASP.NET Core web builders, static entry points, top-level statements and concrete implementations of the hosting contract. It checks framework symbols for generic `AddHostedService<T>` (including inferred types) and `AddSingleton<IHostedService, T>`. Open types, custom registration loops, indirect factory returns and missing reference metadata can leave a binding unresolved.

Analyzer revision 18 stores these facts. The [snapshot view](../server/Graph.Api/Features/Analysis/SnapshotView.cs) returns the [architecture projection](architecture/graph-model.md#system-architecture) with node references. A saved snapshot without hosting facts has no architecture projection. A new working directory or Git analysis uses the new revision. See [EXP-010](experiments/EXP-010.md).

The module diagram loads on demand via `GET /api/{repo}/modules?snapshot={id}&project={projectId}`. [SnapshotReader](../server/Graph.Api/Features/Navigation/SnapshotReader.cs) reads the selected immutable snapshot and projects [module evidence](architecture/graph-model.md#functional-modules). Browser links use compact project, module, connection and entry identifiers. An unavailable project or selection is reported. This projection needs hosting facts and introduces no new persisted fields. The separate LINQ caption change uses analyzer revision 19.

## Scenario Explorer

[ScenarioReader](../server/Graph.Core/Analysis/ScenarioReader.cs) adds optional terms to the on-demand flow response. It reads the saved declaration, simple local aliases, null and type patterns, short-circuit expressions, selected string operations and direct assignments. It follows up to three levels of simple static expression-bodied helpers at matching call sites, retaining helper source locations. It limits expression work per decision. Scenario terms are derived on demand from saved source.

The [operation projection](../client/src/features/business-flow/operation.ts) scopes each delegation separately. A direct positional argument from a parameter can bind to the receiving parameter. The client makes no assumption about arbitrary object mappings, indirect dispatch payloads or callback timing. [Scenario evaluation](../client/src/features/scenario/scenario.ts) compares decimal strings using scaled integers, keeps unsupported cases open and walks reachable steps with a visited set. A second pass considers direct object creation at the incoming edges of a null check. This is a local inference, without general heap or alias analysis.

[Scenario storage](../client/src/features/scenario/scenario-store.ts) uses browser-local records scoped to the repository, projection, owning method hashes and rule evidence. A separately requested export embeds indexed values in the fragment. See [the walkthrough](user-guide.md#reopen-a-scenario) and [validation](experiments/EXP-009.md).

## Database lineage

During method analysis, [EfCoreReader](../server/Graph.Core/Analysis/EntityFrameworkCore/EfCoreReader.cs) inspects typed EF Core receivers, including `DbSet<T>`, `Set<T>()`, context calls and entity configuration builders. It recognizes constant table names with optional schemas, selected fluent relationships, query chains, simple navigation projections and writes. Inference for assignments to tracked or added entities is local to a method. It skips explicit no-tracking chains for tracked updates. It cannot evaluate global tracking options, follow arbitrary aliases or establish which entity state reaches a save.

The API resolves [stored observations](architecture/graph-model.md#database-evidence) on demand via `GET /api/{repo}/lineage?snapshot={id}`. The response contains `tables`, `accesses`, `keys`, `saves` and `unmapped`. The initial map response stays independent of this payload. The client groups evidence by operation or by mapped entity and uses the same snapshot for source navigation. The [walkthrough](user-guide.md#explore-database-lineage) explains the controls and [EXP-004](experiments/EXP-004.md) records the checks. No application database connection is required.

## Test evidence

`./graph test` fingerprints the selected source before and after VSTest runs. If both fingerprints match, the launcher writes a companion `.trx.sha256` file containing the source fingerprint and a digest of the decoded TRX. Graph checks those values in the root TestResults folder. These checks detect mismatches and are not signatures of origin.

The automatic importer inspects up to 20 recent stamped files and the client requests the latest 100 stored reports. The reader matches class and method names to unambiguous discovered tests. Ambiguous or unknown names count as unmatched. The manual importer can attach the selected fingerprint when explicitly confirmed. The UI never treats a generic build success as evidence for individual tests.

## Verification

From the Graph root, run the backend and client checks.

```bash
./graph build
./graph test
npm test --prefix client
node --test scripts/check-docs.test.mjs
node scripts/check-docs.mjs
node scripts/check-templates.mjs
```

The documentation check covers local links, headings, work IDs, dependency cycles and selected closure rules. It cannot establish that prose still describes the implementation, verify external links or detect private content in screenshots. The [template check](../scripts/check-templates.mjs) generates two disposable .NET 9 Web API examples with restore disabled, starts the built Graph API on loopback and verifies routes, source lines and unchanged fixture contents. See [EXP-005](experiments/EXP-005.md).

For browser checks, start Graph at its default address. In a second terminal run the following commands. The scripts use Playwright Core with a local Chrome installation. Set `CHROME_BIN` if Chrome is elsewhere.

```bash
node client/tests/browser.mjs
node client/tests/workflow.mjs
```

The first script expects the self-analysis and passing Graph reports. It verifies project role groups, module dependencies, test and entry-point links, selection after reload and Back, wheel gestures, source navigation and layout modes, then captures screenshots in the system temporary directory. The second creates a temporary Git fixture with two branches, starts another API on port 5197 with an isolated catalog, and checks worker registration links, endpoint navigation, handler inference, guard evidence, database lineage, comparison, source navigation, TRX import, change detection, notes, profile persistence and exclusions. It also checks live and snapshot links, opening a second tab, restoring a prior source line, switching levels and keeping the selected step after an unrelated edit. It removes its own temporary fixture on exit. See the [experiment protocol](experiments/README.md) for timings, sampling limits and the distinction between server and browser measurements.

## Extending the MVP

For a new relationship, retain the declaring node, target identity, relation kind and evidence line. Update [the model](../server/Graph.Domain/Model.cs), the appropriate extractor, the client projection and the explanation in the inspector. Increment the analyzer version when extraction semantics change. Add a small fixture and a regression assertion before relying on the new relationship.

The MVP deliberately avoids evaluating arbitrary build targets. Conditional compilation, linked files, custom SDK conventions, source generation, reflection, dynamic calls and runtime dependency injection can change real behavior. GitHub webhooks, multi-repository call resolution, runtime tracing, semantic formula matching, and failure simulation are outside this release.
