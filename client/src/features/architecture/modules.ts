import { Component, ElementRef, EventEmitter, Input, Output, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { api } from '../../api';
import { Edge, Snapshot, Vertex, words } from '../../model';
import { key, ViewState } from '../navigation/view-link';
import { ScrollViewport } from '../viewport/scroll-viewport';

type Entry = { node: string; reason: string; evidence: string[] };
type Area = { id: string; name: string; kind: string; entries: Entry[]; tests: string[] };
type Connection = { from: string; to: string; sites: Edge[] };
type MapData = { modules: Area[]; connections: Connection[]; unresolvedWorkers: number };
type Row = { node: Vertex; entry?: Entry; text: string };
type Card = Area & { title: string; rows: Row[]; testRows: Row[]; links: number; text: string };
type Path = { from: Card; to: Card; sites: Edge[] };
type Peer = { id: string; card: Card; incoming: boolean; sites: Edge[] };

const sections = [
  ['module', 'Inferred modules', 'Grouped by feature location or a call to a named area.'],
  ['route', 'Route groups', 'Only a controller or URL identifies these groups.'],
  ['unknown', 'Needs review', 'The available evidence is missing or points to more than one area.'],
];

const normalize = (s: string) => s.toLowerCase().replace(/[\s._/-]/g, '');

@Component({
  selector: 'graph-modules',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, ScrollViewport],
  templateUrl: 'modules.html',
  styleUrl: 'modules.css',
})
export class ModuleView {
  @Input({ required: true }) snapshot!: Snapshot;
  @Input({ required: true }) repo!: string;
  @Input() project?: string;
  @Output() projects = new EventEmitter<string>();
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openFlow = new EventEmitter<Vertex>();
  @ViewChild(ScrollViewport) viewport?: ScrollViewport;
  @ViewChild('details') details?: ElementRef<HTMLElement>;
  nodes = new Map<string, Vertex>();
  host?: Vertex;
  ready?: Promise<void>;
  busy = false;
  error = '';
  private ticket = 0;
  paths: Path[] = [];
  showPaths = false;
  cards: Card[] = [];
  groups: { title: string; description: string; cards: Card[] }[] = [];
  selected?: Card;
  sides: { title: string; peers: Peer[] }[] = [];
  peer?: Peer;
  query = '';
  filter = '';
  expanded = '';
  tests = false;
  rows: Row[] = [];
  limit = 30;
  offset = 0;
  summary = '';
  unresolved = 0;
  readonly reasons: Record<string, string> = {
    location: 'The entry is declared in a named feature or layer.',
    handler: 'The request resolves to a handler in this area.',
    call: 'The entry calls code in one identified area.',
    controller: 'Grouped by controller. Implementation ownership is unclear.',
    route: 'Grouped by URL segment. Implementation ownership is unclear.',
    ambiguous: 'Several targets or areas match. No owner was chosen.',
    unknown: 'No named area was identified for this entry.',
  };

  ngOnChanges() {
    this.nodes = new Map(this.snapshot.nodes.map((n) => [n.id, n]));
    const candidates = (this.snapshot.architecture ?? []).filter(
      (p) => p.role !== 'tests' && (p.routes.length || p.workers.some((w) => w.registrations.length)),
    );
    const host = this.project
      ? candidates.find((p) => key(p.id) === this.project)
      : (candidates.find((p) => p.role === 'api') ?? candidates[0]);
    this.host = host && this.nodes.get(host.id);
    this.busy = true;
    this.error = '';
    this.paths = [];
    this.cards = [];
    this.query = '';
    this.choose();
    this.ready = this.load(++this.ticket);
  }

  private async load(ticket: number) {
    try {
      if (!this.host)
        throw new Error(
          this.project
            ? 'This project has no available entry points in this snapshot.'
            : 'No application routes or registered workers in this snapshot.',
        );
      const map = await api<MapData>(
        this.repo +
          '/modules?snapshot=' +
          encodeURIComponent(this.snapshot.id) +
          '&project=' +
          encodeURIComponent(this.host.id),
      );
      if (ticket !== this.ticket) return;
      this.unresolved = map.unresolvedWorkers;
      this.cards = map.modules
        .map((area) => {
          const title = words(area.name);
          const rows = area.entries.map((entry) => {
            const node = this.nodes.get(entry.node)!;
            const text = normalize(
              [
                node.endpoint,
                node.name,
                node.qualified,
                ...entry.evidence.map((id) => this.nodes.get(id)?.qualified),
              ].join(' '),
            );
            return { entry, node, text };
          });
          const testRows = area.tests.map((id) => {
            const node = this.nodes.get(id)!;
            return { node, text: normalize([node.name, node.qualified, node.scenario].join(' ')) };
          });
          const links = map.connections.filter((c) => c.from === area.id || c.to === area.id).length;
          return { ...area, title, rows, testRows, links, text: normalize(title) };
        })
        .sort((a, b) => b.rows.length - a.rows.length || a.title.localeCompare(b.title));
      const index = new Map(this.cards.map((c) => [c.id, c]));
      this.paths = map.connections
        .map((c) => ({ from: index.get(c.from)!, to: index.get(c.to)!, sites: c.sites }))
        .sort((a, b) => b.sites.length - a.sites.length);
      this.showPaths = this.paths.length <= 6;
      this.summary = [
        this.qty(this.cards.filter((c) => c.kind === 'module').length, 'module'),
        this.qty(
          this.cards.reduce((t, c) => t + c.rows.length, 0),
          'entry point',
        ),
        this.qty(map.connections.length, 'connection'),
      ].join(' · ');
      this.search();
    } catch (e) {
      if (ticket === this.ticket) this.error = e instanceof Error ? e.message : 'Could not load modules.';
    } finally {
      if (ticket === this.ticket) this.busy = false;
    }
  }
  qty(n: number, label: string) {
    return n.toLocaleString('en-US') + ' ' + label + (n === 1 ? '' : 's');
  }
  search() {
    const q = normalize(this.query);
    this.groups = sections
      .map(([kind, title, description]) => ({
        title,
        description,
        cards: this.cards.filter(
          (c) => c.kind === kind && (!q || c.text.includes(q) || c.rows.some((r) => r.text.includes(q))),
        ),
      }))
      .filter((g) => g.cards.length);
  }
  choose(card?: Card) {
    this.selected = card;
    this.sides = [];
    if (card) {
      this.sides = [true, false].map((incoming) => ({
        title: incoming ? 'Used by' : 'Uses',
        peers: this.paths
          .filter((c) => (incoming ? c.to : c.from) === card)
          .map((c) => ({
            id: key(JSON.stringify([c.from.id, c.to.id])),
            card: incoming ? c.from : c.to,
            incoming,
            sites: c.sites,
          }))
          .sort((a, b) => b.sites.length - a.sites.length || a.card.title.localeCompare(b.card.title)),
      }));
    }
    this.show();
    if (
      card &&
      !card.text.includes(normalize(this.query)) &&
      card.rows.some((r) => r.text.includes(normalize(this.query)))
    ) {
      this.filter = this.query;
      this.filterRows();
    }
  }
  inspect(path: Path) {
    this.open(path.from);
    this.show(this.sides[1].peers.find((p) => p.card === path.to));
  }
  open(card?: Card) {
    this.choose(card);
    requestAnimationFrame(() => {
      const v = this.viewport;
      if (v) v.restore({ zoom: 1, x: v.frame.nativeElement.clientWidth / 2, y: 0 });
    });
  }
  show(peer?: Peer, tests = false) {
    this.peer = peer;
    this.tests = tests;
    this.filter = '';
    this.filterRows();
  }
  filterRows() {
    this.expanded = '';
    this.limit = 30;
    this.offset = 0;
    this.details?.nativeElement.scrollTo(0, 0);
    const q = normalize(this.filter);
    const rows = this.tests ? this.selected?.testRows : this.selected?.rows;
    this.rows = (rows ?? []).filter((r) => !q || r.text.includes(q));
  }
  source(id: string, line?: number) {
    const node = this.nodes.get(id);
    if (node) this.openSource.emit({ node, line: line ?? node.line });
  }
  method(id: string) {
    const n = this.nodes.get(id);
    return n?.endpoint || (n ? n.detail + '.' + n.name : 'Unavailable method');
  }
  capture(): Partial<ViewState> {
    return {
      ...this.viewport?.position(),
      unit: this.host ? key(this.host.id) : this.project,
      module: this.selected ? key(this.selected.id) : undefined,
      peer: this.peer?.id,
      panel: this.tests ? 'tests' : !this.selected ? (this.showPaths ? 'paths' : 'groups') : undefined,
      access: this.expanded ? key(this.expanded) : undefined,
      query: this.query,
      filter: this.filter,
      scroll: this.offset || undefined,
      limit: this.limit > 30 ? this.limit : undefined,
    };
  }
  restore(v: ViewState) {
    this.query = v.query ?? '';
    this.search();
    const card = this.cards.find((c) => key(c.id) === v.module);
    this.choose(card);
    if (!card) {
      this.showPaths = v.panel === 'paths' || (!v.panel && this.paths.length <= 6);
      return !v.module;
    }
    const peer = this.sides.flatMap((s) => s.peers).find((p) => p.id === v.peer);
    this.show(peer, v.panel === 'tests');
    this.filter = v.filter ?? '';
    this.filterRows();
    this.limit = Math.max(30, v.limit ?? 0);
    this.expanded = this.rows.find((r) => key(r.node.id) === v.access)?.node.id ?? '';
    return (!v.peer || !!peer) && (!v.access || !!this.expanded);
  }
  restorePosition(v: ViewState) {
    this.viewport?.restore(v);
    this.details?.nativeElement.scrollTo(0, v.scroll ?? 0);
  }
}
