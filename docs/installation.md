# Installation

[Graph](../README.md) / Installation

## Requirements

The development build was verified on Apple Silicon macOS with .NET SDK 9.0.305, Node.js 22.16, npm 10.9, and Git. The launcher uses Bash. Git enables branch and commit selection. A folder containing C# files works without Git.

```bash
dotnet --list-sdks
node --version
npm --version
git --version
```

## Start the app

From Graph's root folder, run `./graph test` to generate the first local test report. Then run `./graph start`. The first build downloads NuGet and npm dependencies. The launcher builds Angular and the .NET solution and starts one server for the client and API.

Visit [http://127.0.0.1:5178](http://127.0.0.1:5178). The initial map should focus on `GraphAnalyzer.Analyze`. Use **Tests** to review the report. On a fresh clone, test results appear only after you generate or import them.

Leave the process running. Press **Ctrl+C** in its terminal to stop. Run `./graph start` again after editing Graph itself to rebuild the app. Edits in an analyzed C# project are detected while the UI is open.

| Command | Effect |
| --- | --- |
| `./graph build` | Build without starting the server |
| `./graph start` | Build and start the local server |
| `./graph test` | Execute Graph's .NET tests and stamp TRX reports |
| `./graph test /absolute/path/to/repo` | Run a trusted project's .NET tests from its root |
| `GRAPH_PORT=5190 ./graph start` | Use a different loopback port |
| `GRAPH_DATA="$HOME/GraphData" ./graph start` | Use a separate catalog and snapshot database |

## Local data and permissions

Adding a folder starts an **Application & tests** scan. Graph reads source, project configuration and local metadata. It saves a compressed copy of analyzed files, including uncommitted changes, in SQLite. Hidden directories, common output directories, symbolic links, migration folders and EF model snapshots are skipped. A Git ignore rule alone does not exclude files from a working-directory scan. Choose the repository root carefully. Later [profile changes](user-guide.md#choose-what-graph-analyzes) leave existing snapshots in place.

Use the launcher only for trusted test targets. Running tests invokes the project's build and test code. To inspect other repositories without executing them, add the folder in Graph and import an existing report.

Keep the server on loopback. Graph is a single-user development tool. Before backing up, stop the server and copy the entire data directory, including any SQLite journal files. The database retains snapshots. Use a new data directory for an independent catalog.

## Troubleshooting

| Symptom | Action |
| --- | --- |
| Port is busy | Choose a different `GRAPH_PORT` and use that port in the browser. |
| The browser returns a 404 | Start from the launcher so Angular is compiled into `client/dist/browser`. |
| No projects appear | Check the absolute path and filesystem access. The MVP scans C# and SDK-style projects. |
| A package call is missing | Check the project's existing restore output and NuGet cache. For trusted projects, restore the intended revision with your usual tooling and refresh. |
| The status is Outdated | Run the tests against the selected revision or switch to the tested snapshot. |
| No TRX report is produced | Check the runner's TRX support and that the supplied directory has one discoverable solution or project. You can also import an existing TRX file. |
| A rename has not appeared | Close open dialogs, save pending notes, and click the circular refresh icon. |

Continue with the [user guide](user-guide.md).
