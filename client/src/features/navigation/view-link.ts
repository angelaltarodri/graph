import type { Mode, Vertex } from '../../model';
export type Page = 'map' | 'tests' | 'diff';
export type Camera = { width: number; zoom: number; x: number; y: number };
export interface ViewState {
  page: Page;
  mode: Mode;
  repo: string;
  space: string;
  rev: string;
  base?: string;
  old?: boolean;
  focus?: string;
  selection?: string;
  before?: boolean;
  source?: string;
  content?: string;
  collapsed?: boolean;
  guardList?: boolean;
  tree?: number;
  limit?: number;
  picker?: boolean;
  lookup?: string;
  prior?: boolean;
  line?: number;
  entries?: boolean;
  controller?: string;
  files?: string;
  wide?: boolean;
  hideTests?: boolean;
  search?: string;
  filter?: string;
  unit?: string;
  host?: string;
  module?: string;
  peer?: string;
  query?: string;
  relations?: string;
  guards?: string;
  level?: string;
  panel?: string;
  scenario?: string;
  step?: number;
  signature?: string;
  groups?: string;
  find?: string;
  match?: number;
  related?: boolean;
  table?: string;
  keys?: boolean;
  direct?: boolean;
  include?: boolean;
  access?: string;
  writes?: boolean;
  width?: number;
  zoom?: number;
  x?: number;
  y?: number;
  scroll?: number;
}
const modes = [
  'architecture',
  'modules',
  'business',
  'flow',
  'lineage',
  'structure',
  'calls',
  'dependencies',
];
const flags = [
  'collapsed',
  'guardList',
  'picker',
  'old',
  'before',
  'prior',
  'entries',
  'wide',
  'hideTests',
  'related',
  'keys',
  'direct',
  'include',
  'writes',
] as const;
const numbers = ['tree', 'limit', 'line', 'step', 'match', 'width', 'zoom', 'x', 'y', 'scroll'] as const;
const fields = [
  'content',
  'lookup',
  'base',
  'focus',
  'selection',
  'source',
  'controller',
  'files',
  'search',
  'filter',
  'unit',
  'host',
  'module',
  'peer',
  'query',
  'relations',
  'guards',
  'level',
  'panel',
  'scenario',
  'signature',
  'groups',
  'find',
  'table',
  'access',
] as const;
const validRev = (s: string) => /^(local|b:[^\s]+|[0-9a-f]{40}|(?:s:)?[0-9a-f]{64})$/i.test(s);

// Compact identifiers retain overloads and project identity without putting
// full signatures or source paths in the browser's history.
export function key(id: string) {
  let a = 2166136261,
    b = 5381;
  for (let i = 0; i < id.length; i++) {
    const c = id.charCodeAt(i);
    a = Math.imul(a ^ c, 16777619);
    b = Math.imul(b, 33) ^ c;
  }
  return (a >>> 0).toString(36) + '-' + (b >>> 0).toString(36);
}
export function references(nodes: Vertex[]) {
  const refs = new Map<string, Vertex | undefined>();
  for (const n of nodes) {
    const id = key(n.id);
    refs.set(id, refs.has(id) ? undefined : n);
  }
  return refs;
}
export function readView(hash: string): ViewState | undefined {
  const path = hash.match(/^#(map|tests|diff)\/([a-z]+)\?(.+)$/);
  if (!path || !modes.includes(path[2])) return;
  const p = new URLSearchParams(path[3]);
  const repo = p.get('repo'),
    space = p.get('space'),
    rev = p.get('rev');
  if (!repo || !space || !rev || !validRev(rev)) return;
  const v: ViewState = { page: path[1] as Page, mode: path[2] as Mode, repo, space, rev };
  for (const field of fields) if (p.get(field)) v[field] = p.get(field)!;
  if (v.base && !validRev(v.base)) return;
  for (const field of flags) if (p.get(field) === '1') v[field] = true;
  for (const field of numbers) {
    const n = Number(p.get(field));
    if (p.has(field) && Number.isFinite(n) && Math.abs(n) < 1e8) v[field] = n;
  }
  if (v.zoom != null && (v.zoom <= 0 || v.zoom > 3)) delete v.zoom;
  return v;
}
export function link(v: ViewState) {
  const p = new URLSearchParams({ space: v.space, repo: v.repo, rev: v.rev });
  for (const field of fields) if (v[field]) p.set(field, v[field]!);
  for (const field of flags) if (v[field]) p.set(field, '1');
  for (const field of numbers)
    if (v[field] != null && Number.isFinite(v[field])) p.set(field, String(+v[field]!.toFixed(5)));
  return '#' + v.page + '/' + v.mode + '?' + p;
}
export function locationKey(v: ViewState) {
  return JSON.stringify([
    v.space,
    v.repo,
    v.rev,
    v.base,
    v.page,
    v.mode,
    v.focus,
    v.selection,
    v.source,
    v.line,
    v.old,
    v.table,
    v.unit,
    v.host,
    v.module,
    v.peer,
    v.mode === 'modules' ? v.access : undefined,
    v.level,
    !!v.scenario,
  ]);
}

export class ViewHistory {
  private last = '';
  private mark = '';
  private written = 0;
  private timer = 0;
  flush() {
    window.clearTimeout(this.timer);
    if (this.last && location.hash !== this.last) history.replaceState(null, '', this.last);
  }
  cancel() {
    window.clearTimeout(this.timer);
    this.last = '';
    this.mark = '';
  }
  update(v: ViewState) {
    const next = link(v);
    if (next === this.last) return;
    const mark = locationKey(v);
    const push = !!this.mark && this.mark !== mark;
    if (push) this.flush();
    this.last = next;
    this.mark = mark;
    window.clearTimeout(this.timer);
    if (location.hash === next) return;
    const write = () => {
      if (this.last !== next) return;
      if (push) history.pushState(null, '', next);
      else history.replaceState(null, '', next);
      this.written = performance.now();
    };
    // Keep drag and typing out of the back stack and below browser rate limits.
    if (push || performance.now() - this.written > 90) write();
    else this.timer = window.setTimeout(write, 95);
  }
}
