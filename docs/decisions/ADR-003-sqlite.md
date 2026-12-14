# ADR-003 · SQLite

**Accepted.** A local installation needs durable snapshots, notes and report histories without a database service. Store compressed analysis records in SQLite. This keeps deployment small but incurs decompression and storage costs for large repositories. Measure those costs before introducing a separate graph store.
