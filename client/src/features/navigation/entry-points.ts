import type { Edge, Vertex } from '../../model';

export type EntryGroup = { id: string; title: string; endpoints: Vertex[] };

export function indexEntryPoints(nodes: Vertex[], links: Edge[]) {
  const groups = new Map<string, EntryGroup>();
  const entries = new Set<string>();
  for (const v of nodes) {
    if (!v.endpoint) continue;
    entries.add(v.id);
    const id = v.parent || v.path;
    if (!groups.has(id)) {
      const title = v.parent === v.path ? v.path.split('/').slice(-2).join('/') : v.detail.replace(/Controller$/i, '');
      groups.set(id, { id, title, endpoints: [] });
    }
    groups.get(id)!.endpoints.push(v);
  }
  const byHandler = new Map<string, string>();
  const connected = new Set<string>();
  const callers = new Set<string>();
  for (const e of links) {
    if (e.kind === 'calls') callers.add(e.from);
    if (e.kind === 'dispatch' && entries.has(e.from)) {
      connected.add(e.from);
      if (!byHandler.has(e.to)) byHandler.set(e.to, e.from);
    }
  }
  const sorted = [...groups.values()].sort((a, b) => a.title.localeCompare(b.title));
  const endpoints = sorted.flatMap((g) => g.endpoints);
  const first =
    endpoints.find((v) => connected.has(v.id)) ??
    endpoints.find((v) => callers.has(v.id)) ??
    endpoints[0] ??
    nodes.find((v) => v.kind === 'method' && callers.has(v.id) && v.name !== v.detail) ??
    nodes.find((v) => v.kind === 'method');
  return { groups: sorted, byHandler, first };
}
