# Experiments

| Study | Question |
| --- | --- |
| [EXP-001](EXP-001.md) | Can Graph explain and verify its own backend? |
| [EXP-002](EXP-002.md) | Can a large .NET backend be scanned and navigated on a developer laptop? |
| [EXP-003](EXP-003.md) | Can a small edit appear in under five seconds with identical results to a full analysis? |
| [EXP-004](EXP-004.md) | Can a developer trace conditional EF Core writes from an API action and navigate back from a mapped table? |
| [EXP-005](EXP-005.md) | Do equivalent operations survive changes to names, frameworks and repository structure? |
| [EXP-006](EXP-006.md) | Can a developer follow branches, loops and exits and verify them at their source? |
| [EXP-007](EXP-007.md) | Can a concise business flow preserve error paths and distinguish parallel decisions? |
| [EXP-008](EXP-008.md) | Can links restore a specific operation and distinguish application paths from test setup? |
| [EXP-009](EXP-009.md) | Which paths can be excluded by supplied inputs and assumptions without executing the application? |
| [EXP-010](EXP-010.md) | Can a repository map separate applications, hosted workers and tests while preserving navigation and scenario evidence? |
| [EXP-011](EXP-011.md) | Can an application map explain the source of a module grouping and the direction of its dependencies? |
| [EXP-012](EXP-012.md) | Can one operation show validation failures and conditional fields while preserving source and scenario evidence? |

## Protocol

Start with a built Angular client and Debug .NET API. Run the commands from Graph's root. The second command uses a trusted local repository with two existing branches. Replace the shell variables with the local sample, a known unique method name, and two branch names. Keep the raw output private.

```bash
./graph build
./graph test
mkdir -p docs/private
node client/tests/benchmark.mjs > docs/private/self.json
node client/tests/benchmark.mjs "$TARGET_ROOT" "$PROBE_METHOD" "$BASE" "$TARGET" > docs/private/large.json
```

[The measurement script](../../client/tests/benchmark.mjs) starts a fresh API process and temporary SQLite catalog on loopback port 5198. It reads the working directory first. It does not execute the target's code. The timer for the first HTTP view includes source acquisition, analysis, storage, serialization and JSON parsing after startup. The server reports analyzer time separately. The snapshot byte count is the compressed SQLite value. Input bytes count decoded C# text re-encoded as UTF-8. Disk sizes and metadata can differ.

Peak memory is the largest server RSS sampled with ps approximately every 200 ms through the first response. It excludes Chrome and may miss short spikes. The harness stops a scan exceeding 12 GB of sampled RSS or the HTTP timeout. A fresh catalog does not guarantee a cold operating system cache.

Reopening measures three repeated working-directory requests with the same fingerprint. The browser load includes initial navigation, a cached view and two animation frames. Each search and focus sample includes Playwright actions and two frames. The same method is selected three times. The large run also analyzes both branch tips and opens the comparison. Branch timings include prior compiler warm-up. Results are exploratory observations on one machine.

## Edit-to-refresh follow-up

The [workflow test](../../client/tests/workflow.mjs) exercises change detection in a small Git fixture. The timing follow-up uses an isolated copy of the analyzed inputs for each study. Never edit the original checkout for this measurement.

1. Recreate the filtered files in a fresh temporary folder. Include the corresponding existing project restore manifests. Leave out Git metadata and test results. Start a separate Graph process with an empty catalog.
2. Scan the copy. Check that its source fingerprint and total relationship count match the original. With the map visible, search for a unique class name that yields no results.
3. Start a timer and append an 82-byte declaration containing that class and one static method to an existing source file. Keep the page visible and allow the watcher and polling loop to refresh the view automatically.
4. Stop after the new result is visible and two animation frames have elapsed. Confirm the response was a fresh scan, the fingerprint changed and two nodes appeared. Record analyzer time separately. Remove the temporary files and catalog.

The original follow-up recorded one observation per sample with 2.5-second polling. The [incremental study](EXP-003.md) repeats the procedure with 400 ms polling and full graph comparisons. Git and report costs are absent from this setup. Never check in raw reports, snapshots, source excerpts from the private sample or screenshots of its UI.
