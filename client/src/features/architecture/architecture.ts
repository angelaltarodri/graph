import { Component, ElementRef, EventEmitter, Input, Output, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import type { ArchitectureProject, HostedWorker, HostingSite, Snapshot, Vertex } from '../../model';
import { key, ViewState } from '../navigation/view-link';
import { ScrollViewport } from '../viewport/scroll-viewport';

const roles: Record<string, string> = {
  api: 'Web API',
  web: 'Web app',
  workerHost: 'Worker host',
  executable: 'Executable',
  library: 'Library',
  tests: 'Test project',
  unknown: 'Unclassified',
};
const headings = ['Applications', 'Libraries', 'Test projects', 'Unclassified'];
const priority = ['api', 'web', 'workerHost', 'executable', 'library', 'tests', 'unknown'];
const icons: Record<string, string> = {
  api: 'network',
  web: 'globe',
  workerHost: 'cpu',
  executable: 'terminal',
  library: 'box',
  tests: 'flask-conical',
  unknown: 'circle-help',
};
type Item = {
  id: string;
  title: string;
  parts: string[];
  subtitle: string;
  kind: string;
  icon: string;
  project: ArchitectureProject;
  worker?: HostedWorker;
};
type Lane = { name: string; items: Item[] };

@Component({
  selector: 'graph-architecture',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, ScrollViewport],
  templateUrl: 'architecture.html',
  styleUrl: 'architecture.css',
})
export class ArchitectureView {
  @Input({ required: true }) snapshot!: Snapshot;
  @Input({ required: true }) repository!: string;
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openNode = new EventEmitter<Vertex>();
  @Output() openModules = new EventEmitter<string>();
  canExplore(p: ArchitectureProject) {
    return p.role !== 'tests' && !!(p.routes.length || p.workers.some((w) => w.registrations.length));
  }
  @Output() openFlow = new EventEmitter<Vertex>();
  @ViewChild(ScrollViewport) viewport?: ScrollViewport;
  @ViewChild('details') details?: ElementRef<HTMLElement>;
  nodes = new Map<string, Vertex>();
  projects: Item[] = [];
  workers: Item[] = [];
  lanes: Lane[] = [];
  selected?: Item;
  host?: ArchitectureProject;
  query = '';
  routeFilter = '';
  detailOffset = 0;
  routes: Vertex[] = [];
  count = 0;
  workerCount = 0;
  readonly labels: Record<string, string> = {
    entry: 'Main method',
    topLevel: 'Top-level statements',
    webSdk: 'Web SDK',
    workerSdk: 'Worker SDK',
    sdk: '.NET SDK',
    other: 'Project file',
    executable: 'Executable output',
    library: 'Library output',
    testProject: 'Test configuration',
    webHost: 'Web application builder',
    registration: 'Service registration',
    worker: 'Service declaration',
    unknown: 'Unresolved output type',
  };
  private titleParts(name: string) {
    return name.split(/(?<=\.)|(?<=[a-z0-9])(?=[A-Z])/);
  }
  ngOnChanges() {
    const last = this.capture();
    this.nodes = new Map(this.snapshot.nodes.map((n) => [n.id, n]));
    this.projects = (this.snapshot.architecture ?? [])
      .map((p) => {
        const stats = [
          p.routes.length ? this.quantity(p.routes.length, 'route') : null,
          p.tests ? this.quantity(p.tests, 'test') : null,
        ].filter(Boolean);
        return {
          id: key(p.id),
          project: p,
          title: this.name(p),
          parts: this.titleParts(this.name(p)),
          kind: roles[p.role],
          icon: icons[p.role],
          subtitle: stats.join(' · ') || roles[p.role],
        };
      })
      .sort(
        (a, b) =>
          priority.indexOf(a.project.role) - priority.indexOf(b.project.role) ||
          a.title.localeCompare(b.title),
      );
    this.workers = this.projects.flatMap(({ project }) =>
      project.workers.map((worker) => ({
        id: key(project.id + '#' + worker.identity),
        title: worker.name,
        parts: this.titleParts(worker.name),
        kind: worker.registrations.length ? 'Registered' : 'Declaration only',
        icon: 'cpu',
        project,
        worker,
        subtitle: this.name(project),
      })),
    );
    this.workerCount = this.workers.filter((w) => w.worker!.registrations.length > 0).length;
    this.restore(last);
  }
  name(p: ArchitectureProject) {
    return this.nodes.get(p.id)?.name ?? p.id;
  }
  quantity(n: number, s: string) {
    return n + ' ' + s + (n === 1 ? '' : 's');
  }
  capture(): Partial<ViewState> {
    return {
      ...this.viewport?.position(),
      unit: this.selected?.id,
      host: this.host ? key(this.host.id) : undefined,
      query: this.query,
      filter: this.routeFilter,
      scroll: this.detailOffset || undefined,
    };
  }
  restore(v: Partial<ViewState>) {
    this.host = this.projects.find((i) => i.id === v.host)?.project;
    this.query = v.query ?? '';
    this.filter();
    const found = this.lanes.flatMap((g) => g.items).find((i) => i.id === v.unit);
    this.select(found ?? this.lanes[0]?.items[0]);
    this.routeFilter = v.filter ?? '';
    this.filterRoutes();
    return !v.unit || !!found;
  }
  restorePosition(v: ViewState) {
    this.viewport?.restore(v);
    this.details?.nativeElement.scrollTo(0, v.scroll ?? 0);
  }
  filter() {
    const term = this.query.trim().toLowerCase();
    const lanes = new Map<string, Item[]>();
    const add = (group: string, item: Item) => {
      if (!lanes.has(group)) lanes.set(group, []);
      lanes.get(group)!.push(item);
    };
    if (!this.host) {
      for (const item of this.projects) {
        if (term && !(item.title + ' ' + item.kind + ' ' + item.project.id).toLowerCase().includes(term))
          continue;
        const cat = priority.indexOf(item.project.role);
        add(headings[cat < 4 ? 0 : cat - 3], item);
      }
    }
    if (this.host || term) {
      for (const item of this.workers) {
        if (this.host && item.project !== this.host) continue;
        if (!item.title.toLowerCase().includes(term)) continue;
        add(item.worker!.registrations.length ? 'Hosted workers' : 'Declaration only', item);
      }
    }
    this.lanes = [...lanes.entries()].map(([name, items]) => ({ name, items }));
    this.count = this.lanes.reduce((sum, g) => sum + g.items.length, 0);
    if (!this.lanes.some((l) => l.items.includes(this.selected!))) this.select(this.lanes[0]?.items[0]);
  }
  search() {
    this.filter();
    this.resetCamera();
  }
  resetCamera() {
    requestAnimationFrame(() => {
      const viewport = this.viewport;
      if (viewport) viewport.restore({ zoom: 1, x: viewport.frame.nativeElement.clientWidth / 2, y: 0 });
    });
  }
  select(item?: Item) {
    this.selected = item;
    this.detailOffset = 0;
    this.routeFilter = '';
    this.filterRoutes();
    this.details?.nativeElement.scrollTo(0, 0);
  }
  showWorkers(p?: ArchitectureProject) {
    const prior = this.host;
    this.host = p;
    this.query = '';
    this.filter();
    if (!p && prior) this.select(this.projects.find((i) => i.project === prior));
    this.resetCamera();
  }
  filterRoutes() {
    const term = this.routeFilter.trim().toLowerCase();
    this.routes = [];
    if (!this.selected || this.selected.worker) return;
    for (const id of this.selected.project.routes) {
      const v = this.nodes.get(id);
      if (v && (!term || (v.endpoint + ' ' + v.qualified).toLowerCase().includes(term))) this.routes.push(v);
      if (this.routes.length === 20) break;
    }
  }
  source(site: HostingSite) {
    const node = this.nodes.get(site.owner);
    if (node && node.path) this.openSource.emit({ node, line: site.line });
  }
  method(item: Item) {
    const defs = item.worker?.declarations;
    const id = defs
      ? defs.length === 1
        ? defs[0].method
        : null
      : item.project.evidence.find((e) => e.kind === 'entry' || e.kind === 'topLevel')?.owner;
    return id ? this.nodes.get(id) : undefined;
  }
}
