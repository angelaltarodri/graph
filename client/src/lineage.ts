import { Component, Input, Output, EventEmitter, SimpleChanges, ViewChild, ElementRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { key, ViewState } from './features/navigation/view-link';
import { ScrollViewport } from './features/viewport/scroll-viewport';
import { api } from './api';
import { Snapshot, Vertex, label, context } from './model';
import { Access, Table, Group, Lineage, Evidence, project, actionLabels } from './lineage-model';

@Component({
  selector: 'graph-lineage',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, ScrollViewport],
  templateUrl: 'lineage.html',
  styleUrl: 'lineage.css',
})
export class LineageView {
  @Input({ required: true }) snapshot!: Snapshot;
  @Input({ required: true }) repo!: string;
  @Input({ required: true }) focus!: Vertex;
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openMethod = new EventEmitter<Vertex>();
  @ViewChild('scroll') scroll?: ElementRef<HTMLElement>;
  @ViewChild('proof') proof?: ElementRef<HTMLElement>;
  data?: Lineage;
  scope?: ReturnType<typeof project>;
  tables = new Map<string, Table>();
  nodes = new Map<string, Vertex>();
  selected?: Table;
  follow = true;
  includeTests = false;
  picker = false;
  query = '';
  filter = '';
  error = '';
  busy = false;
  active?: Group;
  labels = actionLabels;
  label = label;
  context = context;
  choices: Table[] = [];
  rows: Access[] = [];
  showKeys = false;
  keyLimit = 10;
  rowLimit = 15;
  lanes: { title: string; groups: Group[]; write: boolean; limit: number }[] = [];
  @ViewChild(ScrollViewport) viewport?: ScrollViewport;
  scrollTop = 0;
  ready: Promise<void> = Promise.resolve();
  capture(): Partial<ViewState> {
    return {
      ...this.viewport?.position(),
      table: this.selected?.id,
      picker: this.picker,
      lookup: this.picker ? this.query : undefined,
      access: this.active ? key(this.active.id) : undefined,
      writes: !!this.active && this.lanes.some((l) => l.write && l.groups.includes(this.active!)),
      query: this.filter,
      direct: !this.follow,
      include: this.includeTests,
      keys: this.showKeys,
      scroll: this.scrollTop,
    };
  }
  restore(v: ViewState) {
    this.follow = !v.direct;
    this.includeTests = !!v.include;
    this.choose(v.table ? this.tables.get(v.table) : undefined);
    const lane = this.lanes.find((l) => l.write === !!v.writes);
    const group = lane?.groups.find((g) => key(g.id) === v.access);
    if (group && lane) lane.limit = Math.max(lane.limit, lane.groups.indexOf(group) + 1);
    this.resetRows(group);
    this.filter = v.query ?? '';
    this.findRows();
    this.showKeys = !!v.keys;
    if (v.picker) {
      this.picker = true;
      this.query = v.lookup ?? '';
      this.findTables();
    }
    return !((v.table && !this.selected) || (v.access && !group));
  }
  restorePosition(v: ViewState) {
    this.viewport?.restore(v);
    this.scroll?.nativeElement.scrollTo(0, v.scroll ?? 0);
  }
  private ticket = 0;
  ngOnChanges(changes: SimpleChanges) {
    if (changes.repo || changes.snapshot) {
      this.nodes = new Map(this.snapshot.nodes.map((node) => [node.id, node]));
      this.ready = this.load();
    } else if (changes.focus) this.choose();
  }
  async load() {
    const request = ++this.ticket;
    this.error = '';
    this.busy = true;
    this.scope = undefined;
    this.data = undefined;
    this.picker = false;
    try {
      const data = await api<Lineage>(
        this.repo + '/lineage?snapshot=' + encodeURIComponent(this.snapshot.id),
      );
      if (request !== this.ticket) return;
      this.data = data;
      this.tables = new Map(data.tables.map((t) => [t.id, t]));
      this.choose(this.selected && this.tables.get(this.selected.id));
    } catch (e) {
      if (request === this.ticket)
        this.error = e instanceof Error ? e.message : 'Could not read database lineage.';
    } finally {
      if (request === this.ticket) this.busy = false;
    }
  }
  findTables() {
    const term = this.query.toLowerCase().replace(/[\s_-]/g, '');
    this.choices = (this.data?.tables ?? []).filter((t) =>
      (t.name + ' ' + t.entity)
        .toLowerCase()
        .replace(/[\s_-]/g, '')
        .includes(term),
    );
  }
  togglePicker() {
    this.picker = !this.picker;
    this.query = '';
    this.findTables();
    if (this.picker)
      setTimeout(() => document.querySelector<HTMLInputElement>('.table-picker input')?.focus());
  }
  choose(table?: Table) {
    this.selected = table;
    this.picker = false;
    this.showKeys = !!table;
    this.keyLimit = 10;
    if (!this.data) return;
    const s = (this.scope = project(
      this.data,
      this.snapshot.links,
      this.focus,
      table,
      this.follow,
      this.includeTests ? undefined : this.nodes,
    ));
    const reads = { title: table ? 'Readers' : 'Reads', groups: s.reads, write: false, limit: 6 };
    const writes = { title: table ? 'Writers' : 'Writes', groups: s.writes, write: true, limit: 6 };
    this.lanes = table ? [writes, reads] : [reads, writes];
    this.resetRows();
    this.scroll?.nativeElement.scrollTo(0, 0);
  }
  resetRows(group?: Group) {
    this.active = group;
    this.rowLimit = 15;
    this.filter = '';
    this.findRows();
  }
  select(group: Group) {
    this.resetRows(group);
    this.showKeys = false;
    requestAnimationFrame(() => this.proof?.nativeElement.scrollIntoView({ block: 'nearest' }));
  }
  findRows() {
    const term = this.filter.toLowerCase().replace(/[\s_-]/g, '');
    const records = this.active?.items ?? this.scope?.all ?? [];
    this.rows = records.filter((row) => {
      if (!term) return true;
      const node = this.nodes.get(row.owner);
      return [
        this.tables.get(row.table)?.name,
        node?.qualified,
        row.condition,
        row.via,
        this.labels[row.kind],
      ]
        .join(' ')
        .toLowerCase()
        .replace(/[\s_-]/g, '')
        .includes(term);
    });
  }
  source(site: Evidence) {
    const node = this.nodes.get(site.owner);
    if (node) this.openSource.emit({ node, line: site.line });
  }
  name(id: string) {
    const v = this.nodes.get(id);
    return v ? label(v) : 'Unknown method';
  }
  method(id: string) {
    const node = this.nodes.get(id);
    if (node) this.openMethod.emit(node);
  }
  tableName(id: string) {
    return this.tables.get(id)?.name || 'Unknown table';
  }
}
