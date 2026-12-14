# ADR-002 · Roslyn

**Accepted.** C# overloads and project references need semantic binding. Build Roslyn compilations in memory and read existing package metadata. Avoid running inspected MSBuild targets. The tradeoff is partial support for custom builds, conditional references, runtime dispatch and source generation. Keep unresolved calls visible.
