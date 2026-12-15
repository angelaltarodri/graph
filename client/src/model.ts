export interface Repo {
  id: string;
  workspace: string;
  name: string;
  root: string;
}
export interface Catalog {
  spaces: { id: string; name: string }[];
  repos: Repo[];
}
export type Kind = 'folder' | 'project' | 'package' | 'file' | 'type' | 'method' | 'test';
export interface Vertex {
  id: string;
  kind: Kind;
  name: string;
  detail: string;
  parent: string | null;
  path: string;
  line: number;
  end: number;
  hash: string;
  qualified: string | null;
  scenario: string | null;
  checks?: string[];
  endpoint?: string;
  handles?: string;
}
export interface Edge {
  from: string;
  to: string;
  kind: string;
  line: number;
}
export interface Note {
  id: string;
  label: string;
  text: string;
  hash: string;
}
export interface CaseResult {
  nodeId: string;
  name: string;
  outcome: string;
  milliseconds: number;
  error: string | null;
}
export interface Run {
  at: string;
  fingerprint: string | null;
  origin: string;
  results: CaseResult[];
  unmatched: number;
}
export interface Revision {
  value: string;
  label: string;
  kind: string;
}
export interface Profile {
  mode: string;
  exclude: string[];
}
export type HostingSite = { owner: string; line: number; kind: string; method?: string };
export interface HostedWorker {
  name: string;
  identity: string;
  declarations: HostingSite[];
  registrations: HostingSite[];
}
export interface ArchitectureProject {
  id: string;
  role: string;
  routes: string[];
  tests: number;
  evidence: HostingSite[];
  workers: HostedWorker[];
}
export interface Snapshot {
  architecture?: ArchitectureProject[] | null;
  profile: Profile;
  activeProfile: Profile;
  metrics: {
    sourceBytes: number;
    storedBytes: number;
    workingSetBytes: number;
    elapsedMs: number;
    analysisMs: number;
    sourceFiles: number;
    cached: boolean;
    scanKind: 'full' | 'cached' | 'incremental';
    reusedFiles: number;
    analyzedFiles: number;
  };
  id: string;
  fingerprint: string;
  branch: string | null;
  commit: string | null;
  at: string;
  nodes: Vertex[];
  links: Edge[];
  warnings: string[];
  revisions: Revision[];
  notes: Note[];
  runs: Run[];
  github: string | null;
  matchesCommit: boolean;
}
export const icons: Record<Kind, string> = {
  folder: 'folder',
  project: 'box',
  package: 'package',
  file: 'file-code-2',
  type: 'braces',
  method: 'square-function',
  test: 'flask-conical',
};
export const kinds: Record<Kind, string> = {
  folder: 'Folder',
  project: 'Project',
  package: 'Package',
  file: 'File',
  type: 'Type',
  method: 'Method',
  test: 'Test',
};
export const statuses: Record<string, string> = {
  passed: 'Passed',
  failed: 'Failed',
  skipped: 'Skipped',
  unknown: 'Unverified',
  stale: 'Outdated',
  pending: 'Not run',
};
export const changes: Record<string, string> = { added: 'Added', removed: 'Removed', modified: 'Modified' };
export type Change = keyof typeof changes;
export type Mode =
  | 'architecture'
  | 'modules'
  | 'business'
  | 'flow'
  | 'calls'
  | 'dependencies'
  | 'structure'
  | 'lineage';
export interface Point {
  x: number;
  y: number;
}
export interface Card extends Point {
  v: Vertex;
  extra: number;
}
export interface Wire {
  from: Card;
  to: Card;
  edge: Edge;
  path: string;
  x: number;
  y: number;
}
export interface Layout {
  cards: Card[];
  wires: Wire[];
  width: number;
  height: number;
  hidden: number;
  lanes?: Array<{ x: number; title: string; count?: string }>;
}

export function history(v: Vertex, s: Snapshot) {
  return s.runs
    .map((run) => ({ run, cases: run.results.filter((r) => r.nodeId === v.id) }))
    .filter((h) => h.cases.length);
}
export function status(v: Vertex, s: Snapshot) {
  const rows = history(v, s);
  const match = rows.find((h) => h.run.fingerprint === s.fingerprint);
  if (!match) return !rows.length ? 'pending' : rows[0].run.fingerprint ? 'stale' : 'unknown';
  return match.cases.some((c) => c.outcome === 'failed')
    ? 'failed'
    : match.cases.some((c) => c.outcome !== 'passed')
      ? 'skipped'
      : 'passed';
}

export function compare(base: Snapshot, head: Snapshot) {
  const prior = new Map(base.nodes.map((n) => [n.id, n]));
  const result = new Map<string, string>();
  const edges = (s: Snapshot) => {
    const m = new Map<string, string[]>();
    for (const e of s.links) {
      if (!m.has(e.from)) m.set(e.from, []);
      m.get(e.from)!.push(e.kind + ' ' + e.to);
    }
    return m;
  };
  const a = edges(base),
    b = edges(head);
  for (const n of head.nodes) {
    const prev = prior.get(n.id);
    if (!prev) result.set(n.id, 'added');
    else if (
      prev.hash !== n.hash ||
      prev.path !== n.path ||
      JSON.stringify(a.get(n.id)?.sort()) !== JSON.stringify(b.get(n.id)?.sort())
    )
      result.set(n.id, 'modified');
    prior.delete(n.id);
  }
  prior.forEach((n) => result.set(n.id, 'removed'));
  return result;
}

export function edgesFor(s: Snapshot, mode: Mode, tests: boolean): Edge[] {
  if (mode === 'structure')
    return s.nodes
      .filter((v) => v.parent && (tests || v.kind !== 'test'))
      .map((v) => ({ from: v.parent!, to: v.id, kind: 'contains', line: v.line }));
  return s.links.filter((l) =>
    mode === 'dependencies'
      ? l.kind === 'depends' || l.kind === 'uses'
      : ['calls', 'dispatch', 'candidate'].includes(l.kind) || (tests && l.kind === 'tests'),
  );
}

// A bounded projection keeps a high-degree method readable. Every omitted call is accessible in the inspector.
export function layout(
  nodes: Vertex[],
  links: Edge[],
  focus: Vertex,
  expanded: boolean,
  portrait = false,
): Layout {
  const catalog = new Map(nodes.map((n) => [n.id, n]));
  const placed = new Set([focus.id]);
  const shown: Edge[] = [];
  const out = new Map<string, Edge[]>(),
    into = new Map<string, Edge[]>();
  for (const edge of links) {
    if (!catalog.has(edge.from) || !catalog.has(edge.to)) continue;
    if (!out.has(edge.from)) out.set(edge.from, []);
    if (!into.has(edge.to)) into.set(edge.to, []);
    out.get(edge.from)!.push(edge);
    into.get(edge.to)!.push(edge);
  }
  let hidden = 0;
  function next(row: Vertex[], up: boolean, limit: number) {
    const children: Vertex[] = [];
    for (const v of row) {
      const neighbors = up ? into.get(v.id) : out.get(v.id);
      const distinct = new Set<string>();
      for (const edge of neighbors ?? []) {
        const key = up ? edge.from : edge.to;
        if (distinct.has(key) || placed.has(key)) continue;
        distinct.add(key);
        if (!expanded && distinct.size > limit) {
          hidden++;
          continue;
        }
        children.push(catalog.get(key)!);
        placed.add(key);
        shown.push(edge);
      }
    }
    return children;
  }
  const methods = focus.kind === 'method' || focus.kind === 'test';
  const lanes = expanded || (methods && !portrait);
  const rank = (edge: Edge) => {
    // Give callers priority over tests. Keep all call sites in the source inspector.
    if (inferred(edge)) return 0;
    if (edge.kind === 'tests') return 5;
    const target = catalog.get(edge.to)!;
    if (target.name === target.detail || target.name === 'Throw') return 4;
    if (/^(Ensure|Validate|Check|Can|Is|Uses|Require|Verify)[A-Z]/.test(target.name)) return 1;
    return 2;
  };
  if (methods) {
    into.get(focus.id)?.sort((a, b) => rank(a) - rank(b));
    out.get(focus.id)?.sort((a, b) => rank(a) - rank(b));
  }
  const parents = next([focus], true, portrait ? 1 : 3);
  const moreIncoming = hidden;
  const children = next([focus], false, portrait ? 1 : 4);
  const moreOutgoing = hidden - moreIncoming;
  if (methods) for (const child of children) out.get(child.id)?.sort((a, b) => rank(a) - rank(b));
  const bottom =
    lanes && !expanded && parents.length
      ? []
      : next(children, false, portrait || children.length > 2 ? 1 : methods && children.length === 1 ? 4 : 2);
  if (lanes)
    return columns(
      focus,
      parents,
      children,
      bottom,
      shown,
      out,
      placed,
      hidden,
      methods,
      moreIncoming,
      moreOutgoing,
    );
  const rows = [parents, [focus], children, bottom].filter((r) => r.length);
  const max = Math.max(...rows.map((r) => r.length));
  const width = Math.max(portrait ? 260 : 760, max * 262 + (max < 4 ? 32 : 0));
  const height = (rows.length - 1) * 155 + 86;
  const positions = new Map<string, Card>();
  rows.forEach((row, j) => {
    const step = Math.min(294, width / row.length);
    row.forEach((v, i) => {
      const extra = new Set((out.get(v.id) ?? []).map((e) => e.to).filter((id) => !placed.has(id))).size;
      positions.set(v.id, {
        v,
        x: (width - step * (row.length - 1)) / 2 + i * step - 114,
        y: j * 155,
        extra,
      });
    });
  });
  const wires = shown.map((edge) => {
    const from = positions.get(edge.from)!,
      to = positions.get(edge.to)!;
    const a = from.x + 114,
      b = to.x + 114,
      c = from.y + 84,
      d = to.y;
    const mid = (c + d) / 2;
    return {
      from,
      to,
      edge,
      path:
        'M ' +
        a +
        ' ' +
        c +
        ' C ' +
        a +
        ' ' +
        (mid + 12) +
        ', ' +
        b +
        ' ' +
        (mid - 12) +
        ', ' +
        b +
        ' ' +
        (d - 4),
      x: (a + b) / 2,
      y: mid,
    };
  });
  return { cards: [...positions.values()], wires, width, height, hidden };
}

export const inferred = (edge: Edge) => edge.kind === 'dispatch' || edge.kind === 'candidate';

export function words(name: string) {
  const text = name
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .replace(/_/g, ' ');
  return text.replace(/ [A-Z](?=[a-z])/g, (part) => part.toLowerCase());
}

export function label(v: Vertex) {
  if (v.endpoint) return v.name.startsWith('/') ? v.name : words(v.name);
  if (v.handles && v.name === 'Handle') {
    const request = v.handles
      .split(/[.:]/)
      .at(-1)!
      .replace(/(Command|Query|Request)$/, '');
    if (request && !request.includes('<')) return words(request);
  }
  if (v.kind === 'method' && /^(Handle|HandleAsync|ExecuteAsync|Consume)$/.test(v.name) && v.detail)
    return words(v.detail.replace(/(Command|Query)?Handler$/, '') || v.detail);
  if (v.kind === 'method' && v.name.length > 23) return words(v.name);
  return v.scenario || v.name;
}

export function context(v: Vertex) {
  if (v.endpoint) return v.endpoint;
  if (v.kind === 'method' && /^(Handle|HandleAsync|ExecuteAsync|Consume)$/.test(v.name))
    return v.detail + '.' + v.name;
  if (v.kind === 'method' || v.kind === 'test') return v.detail;
  return v.kind === 'type' ? v.path.split('/').pop()! : v.detail;
}

export function wheelMotion(x: number, y: number, unit: number, page: number, shift: boolean, zoom: boolean) {
  const factor = unit === 1 ? 16 : unit === 2 ? page : 1;
  if (zoom)
    return { scale: Math.exp(Math.max(-0.22, Math.min(0.22, -(y || x) * factor * 0.0035))), x: 0, y: 0 };
  return { scale: 1, x: (shift ? x || y : x) * factor, y: shift ? 0 : y * factor };
}

// Keep direct neighbors in readable vertical lanes even for methods with hundreds of callers.
// The fourth lane reserves a contiguous block for each branch so siblings never cross.
function columns(
  focus: Vertex,
  parents: Vertex[],
  children: Vertex[],
  bottom: Vertex[],
  shown: Edge[],
  out: Map<string, Edge[]>,
  placed: Set<string>,
  hidden: number,
  methods: boolean,
  moreIncoming: number,
  moreOutgoing: number,
): Layout {
  const cards = new Map<string, Card>();
  const lanes: NonNullable<Layout['lanes']> = [];
  const step = 374,
    row = 116,
    w = 264,
    h = 94,
    first = 44;
  const column = (title: string, shown?: number, extra = 0) => {
    const count = shown ? (extra ? shown + ' of ' + (shown + extra) : String(shown)) : undefined;
    const x = 12 + lanes.length * step;
    lanes.push({ x, title, count });
    return x;
  };
  const place = (v: Vertex, x: number, y: number) => {
    const extra = new Set((out.get(v.id) ?? []).map((e) => e.to).filter((id) => !placed.has(id))).size;
    cards.set(v.id, { v, x, y, extra });
  };
  const focusRow =
    (Math.min(4, Math.max(parents.length, children.length, children.length === 1 ? bottom.length : 0, 1)) -
      1) /
    2;
  if (parents.length) {
    const x = column(methods ? 'Incoming' : 'From', parents.length, moreIncoming);
    const offset = Math.max(0, focusRow - (parents.length - 1) / 2);
    parents.forEach((v, i) => place(v, x, first + (i + offset) * row));
  }
  place(focus, column('In focus'), first + focusRow * row);
  if (children.length) {
    const x = column(methods ? 'Outgoing' : 'Connected', children.length, moreOutgoing);
    const branch = bottom.length ? column('Next level', bottom.length) : 0;
    const byParent = new Map<string, Vertex[]>(),
      targets = new Map(bottom.map((n) => [n.id, n]));
    for (const edge of shown) {
      const v = targets.get(edge.to);
      if (!v) continue;
      if (!byParent.has(edge.from)) byParent.set(edge.from, []);
      byParent.get(edge.from)!.push(v);
    }
    let cursor = 0;
    for (const v of children) {
      const group = byParent.get(v.id) ?? [];
      const start = cursor;
      place(v, x, first + (start + Math.min(1.5, Math.max(0, (group.length - 1) / 2))) * row);
      group.forEach((item, i) => place(item, branch, first + (start + i) * row));
      cursor += Math.max(1, group.length);
    }
  }
  const wires = shown.map((edge) => {
    const from = cards.get(edge.from)!,
      to = cards.get(edge.to)!;
    const a = from.x + w,
      b = from.y + h / 2,
      c = to.x,
      d = to.y + h / 2;
    const inbound = edge.to === focus.id;
    const bend = inbound ? c - 28 : a + 28;
    const r = Math.min(12, Math.abs(d - b) / 2),
      dir = Math.sign(d - b);
    const path =
      r === 0
        ? `M ${a} ${b} H ${c - 4}`
        : `M ${a} ${b} H ${bend - r} Q ${bend} ${b} ${bend} ${b + dir * r} ` +
          `V ${d - dir * r} Q ${bend} ${d} ${bend + r} ${d} H ${c - 4}`;
    return { from, to, edge, path, x: inbound ? a + 41 : c - 41, y: inbound ? b : d };
  });
  const list = [...cards.values()];
  const height = list.reduce((max, c) => Math.max(max, c.y + h + 22), 0);
  return { cards: list, wires, width: lanes.at(-1)!.x + w + 12, height, hidden, lanes };
}
