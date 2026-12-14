import { Component, HostListener } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DomSanitizer } from '@angular/platform-browser';
import { LucideAngularModule } from 'lucide-angular';
import { Canvas } from './canvas';
import { LineageView } from './lineage';
import { api } from './api';
import {
  Vertex,
  Catalog,
  Repo,
  Snapshot,
  Mode,
  Note,
  Edge,
  Layout,
  Wire,
  changes,
  icons,
  kinds,
  inferred,
  label,
  context,
  words,
  statuses,
  history,
  status,
  layout,
  edgesFor,
  compare,
} from './model';

type Page = 'map' | 'tests' | 'diff';
type Dialog =
  | 'profile'
  | 'manage'
  | 'repo'
  | 'space'
  | 'code'
  | 'report'
  | 'info'
  | 'history'
  | 'edge'
  | 'shortcuts'
  | '';
type Item = { v: Vertex; depth: number };
type Relation = { v: Vertex; e: Edge; inbound: boolean; lines: number[]; role: string };
type Guard = { line: number; condition: string; action: string; field?: string };
type Controller = { id: string; title: string; endpoints: Vertex[] };
const q = encodeURIComponent;
@Component({
  selector: 'graph-root',
  standalone: true,
  imports: [FormsModule, DatePipe, LucideAngularModule, Canvas, LineageView],
  templateUrl: 'app.html',
})
export class App {
  constructor(public sanitizer: DomSanitizer) {}
  catalog: Catalog = { spaces: [], repos: [] };
  space = 'self';
  repo?: Repo;
  s?: Snapshot;
  base?: Snapshot;
  rev = 'local';
  against = '';
  page: Page = 'map';
  mode: Mode = 'calls';
  dialogs: Dialog = '';
  draft = '';
  notes = new Map<string, Note>();
  annotation = '';
  alias = '';
  status = new Map<string, string>();
  changes = new Map<string, string>();
  search = '';
  testQuery = '';
  testFilter = '';
  changeFilter = '';
  changeQuery = '';
  focus?: Vertex;
  diagram?: Layout;
  selection?: Vertex;
  selectionVersion?: Snapshot;
  wire?: Wire;
  nodes = new Map<string, Vertex>();
  children = new Map<string, Vertex[]>();
  expanded = new Set<string>();
  tree: Item[] = [];
  types = kinds;
  icons = icons;
  statuses = statuses;
  changeNames = changes;
  history = history;
  relationships: Relation[] = [];
  relationQuery = '';
  guards: Guard[] = [];
  guardQuery = '';
  get filteredGuards() {
    const key = this.guardQuery.trim().toLowerCase().replace(/\s/g, '');
    return !key
      ? this.guards
      : this.guards.filter((g) =>
          [g.field, g.action, g.condition].join('').toLowerCase().replace(/\s/g, '').includes(key),
        );
  }
  relationGroups: { name: string; items: Relation[] }[] = [];
  controllers: Controller[] = [];
  entries = false;
  openController = '';
  activeEndpoint = '';
  context = context;
  inferred = inferred;
  private byHandler = new Map<string, string>();
  private callFocus?: Vertex;
  private checking = false;
  showTests = true;
  wide = false;
  showOld = false;
  sidebar = innerWidth > 800;
  state = '';
  busy = false;
  error = '';
  toast = '';
  testFile?: File;
  verified = false;
  code?: { lines: string[]; v: Vertex; version: Snapshot; target: number };
  baseStatus = new Map<string, string>();
  pendingRefresh = false;
  private pulse = -1;
  private timer = 0;
  private timeout = 0;
  private ticket = 0;
  private backStack: Vertex[] = [];
  get repos() {
    return this.catalog.repos.filter((r) => r.workspace === this.space);
  }
  get workspace() {
    return this.catalog.spaces.find((w) => w.id === this.space)?.name;
  }
  tests: Vertex[] = [];
  changedNodes: Vertex[] = [];
  counts = new Map<string, number>();
  testLimit = 100;
  changeLimit = 100;
  profileMode = 'application-tests';
  excludes = '';
  profileNames: Record<string, string> = {
    'application-tests': 'Application & tests',
    application: 'Application',
    custom: 'Custom',
  };
  size(bytes: number) {
    return bytes < 1000000 ? (bytes / 1000).toFixed(1) + ' kB' : (bytes / 1000000).toFixed(2) + ' MB';
  }
  async saveProfile() {
    if (!this.repo) return;
    try {
      await api(this.repo.id + '/profile', { mode: this.profileMode, exclude: this.excludes.split('\n') });
      this.rev = 'local';
      this.against = '';
      this.dialog('');
      await this.reload();
    } catch (e) {
      this.fail(e);
    }
  }
  get filteredTests() {
    if (!this.testFilter && !this.testQuery) return this.tests;
    return this.tests.filter(
      (n) => (!this.testFilter || this.status.get(n.id) === this.testFilter) && this.match(n, this.testQuery),
    );
  }
  get compared() {
    return this.changedNodes.filter(
      (n) =>
        (!this.changeFilter || this.changes.get(n.id) === this.changeFilter) &&
        this.match(n, this.changeQuery),
    );
  }
  get revName() {
    return this.rev === 'local'
      ? this.s?.branch || 'Local'
      : this.s?.revisions.find((r) => r.value === this.rev)?.label || this.rev.slice(0, 8);
  }
  get canBack() {
    return this.backStack.length > 0;
  }
  get graphSource() {
    return this.showOld ? this.base : this.s;
  }
  count(kind: string) {
    return this.counts.get(kind) || 0;
  }
  tally(value: string) {
    return [...this.status.values()].filter((s) => s === value).length;
  }
  delta(value: string) {
    return [...this.changes.values()].filter((s) => s === value).length;
  }
  title(v: Vertex) {
    return this.notes.get(v.id)?.label || label(v);
  }
  match(v: Vertex, str: string) {
    if (!str) return true;
    return [v.path, v.name, v.detail, v.qualified, v.endpoint, label(v), words(v.detail), this.title(v)]
      .join(' ')
      .toLowerCase()
      .includes(str.trim().toLowerCase());
  }

  async ngOnInit() {
    try {
      this.pulse = await api<number>('pulse');
      this.catalog = await api<Catalog>('catalog');
      const last = this.catalog.repos.find((r) => r.id === localStorage.getItem('graph.repo'));
      if (last) this.space = last.workspace;
      await this.chooseRepo(last || this.repos[0]);
    } catch (e) {
      this.fail(e);
    }
    this.timer = window.setInterval(() => this.sync(), 400);
  }
  ngOnDestroy() {
    window.clearInterval(this.timer);
  }
  async sync() {
    if (!this.repo || !this.s || this.busy || this.dialogs || document.hidden || this.checking) return;
    this.checking = true;
    const ticket = this.ticket;
    try {
      const stamp = await api<number>('pulse');
      if (ticket !== this.ticket || this.dialogs) return;
      if (stamp !== this.pulse) {
        if (this.selection) {
          this.pendingRefresh = true;
          return;
        }
        this.pulse = stamp;
        await this.load(true);
      } else this.state = '';
    } catch {
      this.state = 'Offline';
    } finally {
      this.checking = false;
    }
  }
  fail(e: unknown) {
    this.error = e instanceof Error ? e.message : 'Could not complete this request.';
  }
  notice(msg: string) {
    this.toast = msg;
    window.clearTimeout(this.timeout);
    this.timeout = window.setTimeout(() => (this.toast = ''), 3600);
  }
  dialog(name: Dialog) {
    this.dialogs = name;
    if (name === 'profile' && this.s) {
      this.profileMode = this.s.activeProfile.mode;
      this.excludes = this.s.activeProfile.exclude.join('\n');
    }
    this.draft = '';
    this.testFile = undefined;
    this.verified = false;
    this.error = '';
    setTimeout(() => document.querySelector<HTMLInputElement>('.modal input[type=text]')?.focus());
  }
  async chooseSpace(id: string) {
    this.space = id;
    await this.chooseRepo(this.repos[0]);
  }
  async chooseRepo(r?: Repo) {
    ++this.ticket;
    this.busy = false;
    this.pendingRefresh = false;
    this.testFilter = '';
    this.changeFilter = '';
    this.testQuery = '';
    this.changeQuery = '';
    this.repo = r;
    this.callFocus = undefined;
    this.controllers = [];
    this.entries = false;
    this.openController = '';
    this.activeEndpoint = '';
    this.rev = 'local';
    this.against = '';
    this.mode = 'calls';
    this.page = 'map';
    this.search = '';
    this.selection = undefined;
    this.focus = undefined;
    this.expanded.clear();
    this.dialog('');
    this.s = undefined;
    this.counts.clear();
    this.tests = [];
    this.changedNodes = [];
    this.base = undefined;
    this.changes.clear();
    this.tree = [];
    this.nodes.clear();
    this.status.clear();
    if (!r) {
      this.dialog('repo');
      return;
    }
    localStorage.setItem('graph.repo', r.id);
    await this.load();
  }
  async create() {
    if (!this.draft.trim()) return;
    try {
      const isSpace = this.dialogs === 'space';
      const { id } = await api<{ id: string }>(
        isSpace ? 'spaces' : 'repos',
        isSpace ? { name: this.draft } : { workspace: this.space, path: this.draft.trim() },
      );
      this.catalog = await api<Catalog>('catalog');
      if (isSpace) await this.chooseSpace(id);
      else await this.chooseRepo(this.repos.find((r) => r.id === id));
    } catch (e) {
      this.fail(e);
    }
  }

  async load(quiet = false) {
    if (!this.repo) return;
    const ticket = ++this.ticket;
    this.busy = true;
    this.error = '';
    try {
      const s = await api<Snapshot>(this.repo.id + '/view?rev=' + q(this.rev));
      if (ticket !== this.ticket) return;
      this.pendingRefresh = false;
      this.s = s;
      this.testLimit = 100;
      this.changeLimit = 100;
      this.tests = s.nodes.filter((v) => v.kind === 'test');
      this.counts.clear();
      for (const v of s.nodes) this.counts.set(v.kind, this.count(v.kind) + 1);
      this.nodes = new Map(s.nodes.map((n) => [n.id, n]));
      this.notes = new Map(s.notes.map((n) => [n.id, n]));
      this.status = new Map(this.tests.map((n) => [n.id, status(n, s)]));
      this.children.clear();
      for (const n of s.nodes) {
        const key = n.parent || 'root';
        if (!this.children.has(key)) this.children.set(key, []);
        this.children.get(key)!.push(n);
      }
      this.indexEndpoints(s);
      this.focus = this.nodes.get(this.focus?.id || '') || this.bestFocus();
      if (this.focus) this.reveal(this.focus);
      this.showOld = false;
      this.backStack = quiet ? this.backStack.flatMap((v) => this.nodes.get(v.id) ?? []) : [];
      this.selection = undefined;
      this.populate();
      this.render();
      this.against =
        this.against ||
        s.revisions.find((r) => r.kind === 'branch' && r.label === 'main' && r.value !== this.rev)?.value ||
        s.revisions.find((r) => r.kind !== 'snapshot' && r.value !== this.rev)?.value ||
        s.revisions.find((r) => r.kind === 'snapshot' && r.value !== 's:' + s.id)?.value ||
        '';
      this.changes.clear();
      this.base = undefined;
      if (this.page === 'diff' && this.against) await this.compareVersions();
      if (!quiet) this.state = '';
    } catch (e) {
      this.fail(e);
    } finally {
      if (ticket === this.ticket) this.busy = false;
    }
  }
  indexEndpoints(s: Snapshot) {
    const groups = new Map<string, Controller>();
    for (const v of s.nodes) {
      if (!v.endpoint) continue;
      const id = v.parent || v.path;
      if (!groups.has(id))
        groups.set(id, { id, title: words(v.detail.replace(/Controller$/, '')), endpoints: [] });
      groups.get(id)!.endpoints.push(v);
    }
    this.controllers = [...groups.values()].sort((a, b) => a.title.localeCompare(b.title));
    this.byHandler.clear();
    for (const e of s.links)
      if (e.kind === 'dispatch' && this.nodes.get(e.from)?.endpoint && !this.byHandler.has(e.to))
        this.byHandler.set(e.to, e.from);
    if (!this.focus) this.entries = this.controllers.length > 0;
    if (!groups.size) this.entries = false;
  }
  bestFocus() {
    const s = this.s!;
    if (this.callFocus && this.nodes.has(this.callFocus.id)) return this.nodes.get(this.callFocus.id);
    const preferred = s.nodes.find((v) => v.name === 'Analyze' && v.detail === 'GraphAnalyzer');
    if (preferred) return preferred;
    const endpoints = this.controllers.flatMap((c) => c.endpoints);
    const connected = new Set(this.byHandler.values());
    const entry = endpoints.find((v) => connected.has(v.id)) || endpoints[0];
    if (entry) return entry;
    const sources = new Set(s.links.filter((e) => e.kind === 'calls').map((e) => e.from));
    const first =
      s.nodes.find((v) => v.kind === 'method' && sources.has(v.id) && v.name !== v.detail) ||
      s.nodes.find((v) => v.kind === 'method');
    if (first) return first;
    this.mode = 'structure';
    return s.nodes[0];
  }
  toggleController(id: string) {
    this.openController = this.openController === id ? '' : id;
  }
  async reload() {
    this.pulse = await api<number>('pulse').catch(() => this.pulse);
    await this.load();
    if (!this.error) this.notice('Analysis up to date');
  }
  async setRev(value: string) {
    this.rev = value;
    this.against = '';
    await this.load();
  }
  async compareVersions() {
    if (!this.repo || !this.s || !this.against) return;
    this.selection = undefined;
    this.showOld = false;
    const request = this.repo.id + '/view?rev=' + q(this.against);
    this.error = '';
    this.busy = true;
    try {
      const baseline = await api<Snapshot>(request);
      if (request !== this.repo?.id + '/view?rev=' + q(this.against)) return;
      this.base = baseline;
      this.baseStatus = new Map(
        baseline.nodes.filter((n) => n.kind === 'test').map((n) => [n.id, status(n, baseline)]),
      );
      this.changes = compare(baseline, this.s);
      const old = new Map(baseline.nodes.map((n) => [n.id, n]));
      this.changeLimit = 100;
      this.changedNodes = [...this.changes.keys()].map((id) => this.nodes.get(id) ?? old.get(id)!);
    } catch (e) {
      this.fail(e);
    } finally {
      this.busy = false;
    }
  }
  async navigate(page: Page) {
    if (this.showOld && page !== 'map') {
      this.showOld = false;
      this.focus = this.bestFocus();
      this.mode = this.focus?.kind === 'method' ? 'calls' : 'structure';
      this.render();
    }
    this.page = page;
    this.selection = undefined;
    if (innerWidth < 801) this.sidebar = false;
    if (page === 'diff' && !this.base) await this.compareVersions();
  }

  populate() {
    const term = this.search.trim().toLowerCase();
    if (term) {
      this.tree = [];
      for (const v of this.nodes.values()) {
        if (this.match(v, term)) this.tree.push({ v, depth: 0 });
        if (this.tree.length === 150) break;
      }
      return;
    }
    const list: Item[] = [];
    const add = (parent: string, depth: number) => {
      for (const v of this.children.get(parent) || []) {
        if (v.kind === 'package') continue;
        list.push({ v, depth });
        if (this.expanded.has(v.id)) add(v.id, depth + 1);
      }
    };
    add('root', 0);
    this.tree = list;
  }
  reveal(v: Vertex) {
    const endpoint = v.endpoint ? v : this.nodes.get(this.byHandler.get(v.id) || '');
    this.activeEndpoint = endpoint?.id || '';
    if (endpoint?.parent) this.openController = endpoint.parent;
    if (endpoint && this.entries)
      requestAnimationFrame(() =>
        document.querySelector('.endpoint.chosen')?.scrollIntoView({ block: 'nearest' }),
      );
    if ((this.mode === 'calls' || this.mode === 'lineage') && (v.kind === 'method' || v.kind === 'test'))
      this.callFocus = v;
    let key = v.parent;
    while (key) {
      this.expanded.add(key);
      key = this.nodes.get(key)?.parent || null;
    }
  }
  toggle(id: string) {
    if (this.expanded.has(id)) this.expanded.delete(id);
    else this.expanded.add(id);
    this.populate();
  }
  collapse() {
    this.expanded.clear();
    this.openController = '';
    this.populate();
  }
  selectTree(v: Vertex) {
    if (this.children.has(v.id) && !this.search) this.toggle(v.id);
    if (!['method', 'test'].includes(v.kind)) this.entries = false;
    if (v.kind === 'test') this.showTests = true;
    this.go(v);
    if (this.search) {
      this.search = '';
      this.populate();
    }
  }
  setMode(mode: Mode) {
    if (this.showOld) this.focus = this.bestFocus();
    this.mode = mode;
    this.entries = (mode === 'calls' || mode === 'lineage') && !!this.controllers.length;
    this.selection = undefined;
    this.showOld = false;
    this.wide = false;
    this.focus =
      mode === 'dependencies'
        ? this.s?.nodes.find((n) => n.kind === 'project')
        : mode === 'lineage'
          ? this.focus?.kind === 'method'
            ? this.focus
            : this.bestFocus() || this.focus
          : mode === 'calls'
            ? this.bestFocus()
            : this.focus;
    if (this.focus) {
      this.reveal(this.focus);
      this.populate();
    }
    this.render();
  }
  render() {
    const data = this.graphSource;
    if (!data || !this.focus || this.mode === 'lineage') {
      this.diagram = undefined;
      return;
    }
    const links = edgesFor(data, this.mode, this.showTests);
    this.diagram = layout(data.nodes, links, this.focus, this.wide, innerWidth < 560);
  }
  openLineage(v: Vertex, old = false) {
    this.mode = 'lineage';
    this.go(v, old);
  }
  openCall(v: Vertex) {
    this.mode = 'calls';
    this.go(v, this.showOld);
  }
  go(v: Vertex, old = false, remember = true) {
    if (remember && this.focus && !this.showOld && this.focus.id !== v.id) this.backStack.push(this.focus);
    this.focus = v;
    this.page = 'map';
    this.showOld = old;
    this.selection = undefined;
    this.wide = false;
    if (v.kind === 'test') this.showTests = true;
    this.mode =
      this.mode === 'lineage' && v.kind === 'method'
        ? 'lineage'
        : ['method', 'test'].includes(v.kind)
          ? 'calls'
          : v.kind === 'package' || (v.kind === 'project' && this.mode === 'dependencies')
            ? 'dependencies'
            : 'structure';
    if (!old) {
      this.reveal(v);
      this.populate();
    }
    this.render();
    if (innerWidth < 801) this.sidebar = false;
  }
  back() {
    const prev = this.backStack.pop();
    if (prev) this.go(prev, false, false);
  }
  inspect(v: Vertex, version = this.graphSource) {
    if (!version) return;
    this.selection = v;
    this.selectionVersion = version;
    this.alias = this.notes.get(v.id)?.label || '';
    this.annotation = this.notes.get(v.id)?.text || '';
    const neighbors = new Map<string, Relation>();
    const byId = new Map(version.nodes.map((n) => [n.id, n]));
    for (const e of version.links) {
      if (e.from !== v.id && e.to !== v.id) continue;
      const inbound = e.to === v.id;
      const n = byId.get(inbound ? e.from : e.to);
      if (!n) continue;
      const key = JSON.stringify([n.id, e.kind, inbound]);
      const role = inferred(e)
        ? e.kind === 'candidate'
          ? 'Possible dispatch'
          : 'Inferred dispatch'
        : e.kind === 'tests'
          ? inbound
            ? 'Tested by'
            : 'Tests'
          : e.kind === 'uses'
            ? inbound
              ? 'Called from'
              : 'Uses package'
            : e.kind === 'depends'
              ? inbound
                ? 'Used by'
                : 'Depends on'
              : inbound
                ? 'Called by'
                : 'Calls';
      if (!neighbors.has(key)) neighbors.set(key, { v: n, e, inbound, role, lines: [] });
      neighbors.get(key)!.lines.push(e.line);
    }
    this.guards = [];
    this.guardQuery = '';
    if (v.kind === 'method' && this.repo) {
      api<Guard[]>(this.repo.id + '/guards?snapshot=' + q(version.id) + '&id=' + q(v.id))
        .then((rows) => {
          if (this.selection === v && this.selectionVersion === version) this.guards = rows;
        })
        .catch(() => {
          if (this.selection === v && this.selectionVersion === version)
            this.notice('Guard conditions unavailable');
        });
    }
    this.relationships = [...neighbors.values()];
    this.relationQuery = '';
    this.filterRelations();
    document.querySelector('aside.detail')?.scrollTo(0, 0);
    if (innerWidth < 801) this.sidebar = false;
  }
  filterRelations() {
    const groups = new Map<string, Relation[]>();
    for (const r of this.relationships) {
      if (
        !this.match(r.v, this.relationQuery) &&
        !r.role.toLowerCase().includes(this.relationQuery.toLowerCase())
      )
        continue;
      if (!groups.has(r.role)) groups.set(r.role, []);
      groups.get(r.role)!.push(r);
    }
    this.relationGroups = [...groups]
      .map(([name, items]) => ({ name, items }))
      .sort((a, b) => Number(inferred(b.items[0].e)) - Number(inferred(a.items[0].e)));
  }
  async save() {
    if (!this.selection || !this.repo) return;
    const note = {
      id: this.selection.id,
      label: this.alias.trim(),
      text: this.annotation.trim(),
      hash: this.selection.hash,
    };
    try {
      await api(this.repo.id + '/notes', note);
      this.notes = new Map(this.notes).set(note.id, note);
      this.notice('Note saved');
    } catch (e) {
      this.fail(e);
    }
  }
  edge(w: Wire) {
    this.wire = w;
    this.dialog('edge');
  }
  previousSource(v: Vertex) {
    const previous = this.base?.nodes.find((n) => n.id === v.id);
    if (previous) this.source(previous, this.base);
  }
  async source(v: Vertex, version = this.selectionVersion || this.s, target = v.line) {
    if (!this.repo || !version) return;
    try {
      const result = await api<{ text: string }>(
        this.repo.id + '/source?snapshot=' + version.id + '&id=' + q(v.id),
      );
      this.code = { v, version, lines: result.text.split(/\r?\n/), target };
      this.dialog('code');
      setTimeout(() => document.getElementById('line-' + target)?.scrollIntoView({ block: 'center' }));
    } catch (e) {
      this.fail(e);
    }
  }
  editor(v: Vertex, line: number, editor: string) {
    const path = (this.repo!.root + '/' + v.path).split('/').map(encodeURIComponent).join('/');
    return this.sanitizer.bypassSecurityTrustUrl(
      editor === 'vscode'
        ? 'vscode://file' + path + ':' + line
        : 'jetbrains://rider/navigate/reference?path=' + path + ':' + line,
    );
  }
  github(v: Vertex, s: Snapshot, line: number) {
    return (
      s.github + '/blob/' + s.commit + '/' + v.path.split('/').map(encodeURIComponent).join('/') + '#L' + line
    );
  }
  async importReport() {
    if (!this.testFile || !this.repo || !this.s) return;
    try {
      const data = await api<{ matched: number; unmatched: number }>(this.repo.id + '/reports', {
        xml: await this.testFile.text(),
        snapshot: this.s.id,
        confirmed: this.verified,
      });
      this.dialog('');
      await this.load();
      this.notice(data.matched + ' linked results · ' + data.unmatched + ' unmatched');
    } catch (e) {
      this.fail(e);
    }
  }
  private portrait = innerWidth < 560;
  private narrow = innerWidth <= 800;
  @HostListener('window:resize')
  resized() {
    if (this.portrait !== innerWidth < 560) {
      this.portrait = innerWidth < 560;
      this.render();
    }
    if (this.narrow !== innerWidth <= 800) {
      this.narrow = innerWidth <= 800;
      this.sidebar = !this.narrow;
    }
  }
  @HostListener('window:keydown', ['$event'])
  key(e: KeyboardEvent) {
    if (e.key === 'Escape') {
      if (this.dialogs) this.dialog('');
      else if (this.selection) this.selection = undefined;
      else if (this.search) {
        this.search = '';
        this.populate();
      } else if (innerWidth < 801) this.sidebar = false;
    }
    if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      this.dialog('');
      this.sidebar = true;
      setTimeout(() => document.getElementById('search')?.focus());
    }
  }
}
