import type { Vertex, Edge } from '../../model';

export const labels = {
  endpoint: 'API endpoint',
  application: 'Application',
  infrastructure: 'Infrastructure',
  test: 'Test',
  helper: 'Test helper',
  unknown: 'Unknown',
};
export type Purpose = keyof typeof labels;
export function classify(nodes: Vertex[], links: Edge[]) {
  const classes = new Set(nodes.filter((n) => n.kind === 'test' && n.parent).map((n) => n.parent));
  const projects = new Set(
    links
      .filter((e) => e.kind === 'depends' && /^pkg:Microsoft\.NET\.Test\.Sdk@/i.test(e.to))
      .map((e) => e.from),
  );
  const roles = new Map<string, Purpose>();
  for (const n of nodes) {
    const testContext =
      classes.has(n.parent) ||
      projects.has(n.id.split('#')[0]) ||
      /(^|\/)(tests?|[^/]+\.tests?)(\/|$)/i.test(n.path);
    const role: Purpose =
      n.kind === 'test'
        ? 'test'
        : testContext
          ? 'helper'
          : n.endpoint
            ? 'endpoint'
            : /(^|[./])infrastructure([./]|$)/i.test(n.qualified || '') ||
                /(^|\/)infrastructure\//i.test(n.path)
              ? 'infrastructure'
              : n.kind === 'method' || n.handles
                ? 'application'
                : 'unknown';
    roles.set(n.id, role);
  }
  return roles;
}
export const testing = (role?: Purpose) => role === 'test' || role === 'helper';
export function searchResults(
  nodes: Iterable<Vertex>,
  roles: Map<string, Purpose>,
  match: (n: Vertex) => boolean,
) {
  const app: Vertex[] = [],
    tests: Vertex[] = [];
  for (const v of nodes) {
    const group = testing(roles.get(v.id)) ? tests : app;
    if (group.length < 150 && match(v)) group.push(v);
    if (app.length === 150 && tests.length === 150) break;
  }
  const rank = (v: Vertex) => (v.endpoint ? 0 : v.kind === 'method' ? 1 : 2);
  const order = (a: Vertex, b: Vertex) => rank(a) - rank(b);
  return [...app.sort(order), ...tests.sort(order)];
}
