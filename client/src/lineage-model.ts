import type { Edge, Vertex } from './model';

export type Evidence = { owner: string; line: number; site?: number | null };
export interface Table extends Evidence {
  id: string;
  name: string;
  entity: string;
}
export interface Access extends Evidence {
  table: string;
  kind: 'read' | 'insert' | 'related' | 'tracked' | 'update' | 'delete';
  via: string;
  condition?: string;
}
export interface Key extends Evidence {
  child: string;
  parent: string;
  property: string;
}
export interface Save extends Evidence {
  via: string;
  condition?: string;
}
export interface Lineage {
  tables: Table[];
  accesses: Access[];
  keys: Key[];
  saves: Save[];
  unmapped: number;
}
export const actionLabels: Record<Access['kind'], string> = {
  read: 'Read',
  insert: 'Insert',
  related: 'Related insert',
  tracked: 'Possible update',
  update: 'Update',
  delete: 'Delete',
};
export type Group = { id: string; items: Access[]; operations: string; conditional: boolean };

// Each method has one shortest evidence path. Cycles, ambiguous handlers and tests
// must never turn into presumed business effects.
export function reachable(root: string, edges: Edge[], follow: boolean) {
  const routes = new Map<string, Edge[]>([[root, []]]);
  if (!follow) return routes;
  const outbound = new Map<string, Edge[]>();
  for (const edge of edges) {
    if (edge.kind !== 'calls' && edge.kind !== 'dispatch') continue;
    if (!outbound.has(edge.from)) outbound.set(edge.from, []);
    outbound.get(edge.from)!.push(edge);
  }
  for (const [owner, steps] of routes) {
    if (steps.length >= 4) continue;
    for (const link of outbound.get(owner) ?? []) {
      if (!routes.has(link.to)) routes.set(link.to, [...steps, link]);
    }
  }
  return routes;
}

export function groups(items: Access[], by: 'table' | 'owner') {
  const result = new Map<string, Access[]>();
  for (const item of items) {
    const key = item[by];
    if (!result.has(key)) result.set(key, []);
    result.get(key)!.push(item);
  }
  return Array.from(result, ([id, items]) => ({
    id,
    items,
    operations: [...new Set(items.map((x) => actionLabels[x.kind]))].join(' · '),
    conditional: items.every((x) => !!x.condition),
  })).sort((a, b) => Number(a.conditional) - Number(b.conditional));
}

export function project(
  data: Lineage,
  edges: Edge[],
  focus: Vertex,
  table?: Table,
  follow = true,
  omitTests?: Map<string, Vertex>,
) {
  const routes = reachable(focus.id, edges, follow && !table);
  const all = data.accesses.filter((x) =>
    table ? x.table === table.id && omitTests?.get(x.owner)?.kind !== 'test' : routes.has(x.owner),
  );
  const groupKey = table ? 'owner' : 'table';
  const reads = groups(
    all.filter((x) => x.kind === 'read'),
    groupKey,
  );
  const writes = groups(
    all.filter((x) => x.kind !== 'read'),
    groupKey,
  );
  const saves = table ? [] : data.saves.filter((x) => routes.has(x.owner));
  const tables = new Set(all.map((a) => a.table));
  const keys = data.keys.filter((k) =>
    table ? k.child === table.id || k.parent === table.id : tables.has(k.child) && tables.has(k.parent),
  );
  return { routes, reads, writes, saves, keys, all };
}
