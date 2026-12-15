# Graph

[Map applications and background workers](docs/user-guide.md#explore-system-architecture) in a C# codebase, [explore functional modules](docs/user-guide.md#explore-functional-modules), [read an operation as a business flow](docs/user-guide.md#read-a-business-flow), [try a scenario](docs/user-guide.md#explore-a-scenario), [follow decisions and exits](docs/user-guide.md#follow-control-flow), trace an API operation to its [EF Core tables](docs/user-guide.md#explore-database-lineage), follow a method back to its tests, and compare changes before committing. Graph runs on your machine. The initial workspace points at this checkout.

![Graph inspecting the analyzer that built this map](docs/images/map.png)

## First run

Use Bash with .NET SDK 9, Node.js 22.16 and npm. From the project root, run the following commands.

```bash
./graph test
./graph start
```

Open [Graph on this computer](http://127.0.0.1:5178). Search for `GraphAnalyzer.Analyze`, select the method and follow **Tested by** to **Links calls across Graph projects**. Choose **View source** to inspect the actual assertions. The Tests tab includes the results of the first command. Use **Copy view link** to [bookmark a live view or a saved snapshot](docs/user-guide.md#reopen-a-view).

## Manuals

[Documentation index](docs/README.md) · [Work items](docs/work/README.md) · [Experiments](docs/experiments/README.md)

| Guide | Use it to |
| --- | --- |
| [Installation](docs/installation.md) | Set up, start, stop, and troubleshoot Graph |
| [User guide](docs/user-guide.md) | Explore Graph, add repositories, import tests, and compare branches |
| [Reading the map](docs/reading-the-map.md) | Interpret connections, test evidence, and change markers |
| [Technical guide](docs/technical-guide.md) | Understand the analyzer, data model, and automated checks |

The MVP analyzes one local C# repository at a time. Workspaces group multiple repositories. Versioned source, annotations, and imported results live under `.graph/`. Treat this directory as a private copy of your analyzed projects.
