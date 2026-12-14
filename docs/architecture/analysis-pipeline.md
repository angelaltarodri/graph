# Analysis pipeline

See [implementation and snapshot lifecycle](../technical-guide.md#snapshot-lifecycle) for the detailed algorithm.

1. Select a registered repository and revision. Apply the profile to source candidates before reading or storing their contents.
2. Read project configuration, available restore metadata and source text. Use the source fingerprint for matching evidence and a separate snapshot key for analysis reuse.
3. Resolve declarations, method calls, test methods and dependencies. Do not invent a destination when static binding fails.
4. Persist a versioned graph. Merge notes and report metadata for display. The browser renders a focused neighborhood, with details available for individual calls.

The static graph cannot establish actual execution order or frequency. An endpoint dispatching through a mediator is a useful counterexample. See [framework dispatch](../work/GRAPH-005.md).
