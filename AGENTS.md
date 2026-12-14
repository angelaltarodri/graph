# Working on Graph

Start at [the documentation index](docs/README.md). Follow only the relevant work item, decision, and experiment. Keep code, tests, UI text, and repository documentation in English. Use the user's preferred language in chat.

- Preserve the local, read-only boundary for inspected repositories. Graph must never run target builds, tests, migrations or hooks during analysis. The explicit test launcher is a separate action for trusted code.
- Respect [product scope](docs/product/vision.md) and [evidence rules](docs/architecture/graph-model.md). Historical database schema analysis is out of scope.
- Keep raw host paths, target source, test reports, database files and customer identifiers out of Git. Use ignored local records for private experiment details.
- Update the relevant canonical work item, manual or decision with the behavior change. Capture real evidence once. Run `node scripts/check-docs.mjs` and the [relevant checks](docs/technical-guide.md#verification) before reporting the result.
