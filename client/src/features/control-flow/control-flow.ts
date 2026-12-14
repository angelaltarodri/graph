import { Component, ElementRef, EventEmitter, Input, Output, SimpleChanges, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { api } from '../../api';
import { Snapshot, Vertex, label, statuses } from '../../model';
import { businessFlow, relatedTests, Story, Block } from '../business-flow/business-model';
import { Lineage, actionLabels } from '../../lineage-model';
import { ScrollViewport } from '../viewport/scroll-viewport';
import { Flow, Step, Wire, kinds, layoutFlow, matches, typeOf } from './flow-model';

interface ReturnPoint {
  owner: string;
  step: number;
  query: string;
  index: number;
  history: number[];
  expanded: Set<number>;
  zoom: number;
}

@Component({
  selector: 'graph-control-flow',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, ScrollViewport],
  templateUrl: 'control-flow.html',
  styleUrl: 'control-flow.css',
})
export class ControlFlowView {
  @Input({ required: true }) repo!: string;
  @Input({ required: true }) snapshot!: Snapshot;
  @Input({ required: true }) focus!: Vertex;
  @Input() previous?: Vertex;
  @Input() business = false;
  @Input() testStatus = new Map<string, string>();
  @Output() switchFlow = new EventEmitter<boolean>();
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openMethod = new EventEmitter<Vertex>();
  @Output() callGraph = new EventEmitter<Vertex>();
  @Output() back = new EventEmitter<void>();
  @ViewChild(ScrollViewport) viewport?: ScrollViewport;
  @ViewChild('inspector') inspector?: ElementRef<HTMLElement>;
  @ViewChild('testList') testList?: ElementRef<HTMLDetailsElement>;
  raw?: Flow;
  story?: Story;
  tests: Vertex[] = [];
  statuses = statuses;
  effects: Record<string, string> = {
    ...actionLabels,
    related: 'Possible related insert',
    save: 'Save call',
  };
  expanded = new Set<number>();
  hover?: Wire;
  hovered?: number;
  private lineage?: Promise<Lineage | undefined>;
  private observations?: Lineage;
  data?: Flow;
  diagram?: ReturnType<typeof layoutFlow>;
  nodes = new Map<string, Vertex>();
  selected?: Step;
  query = '';
  found: Step[] = [];
  matchedParts = new Set<number>();
  index = 0;
  decisions = 0;
  exits = 0;
  error = '';
  history: number[] = [];
  private ticket = 0;
  private trail: ReturnPoint[] = [];
  private restore?: ReturnPoint;
  label = label;
  types = kinds;
  typeOf = typeOf;
  get block() {
    return this.selected && this.story?.blocks.get(this.selected.id);
  }
  collapsed(step: Step) {
    const b = this.story?.blocks.get(step.id);
    return b && !this.expanded.has(b.id) && b.members.length > 1 ? b : undefined;
  }
  active(w: Wire) {
    if (this.hover) return this.hover === w;
    const id = this.hovered ?? this.selected?.id;
    return w.from === id || w.to === id;
  }
  tip(w: Wire) {
    return w.failure ? 3 : this.active(w) ? 1 : w.back ? 2 : 0;
  }
  showTests() {
    const el = this.testList?.nativeElement;
    if (el) {
      el.open = true;
      el.scrollIntoView({ block: 'nearest' });
    }
  }
  ngOnChanges(changes: SimpleChanges) {
    if (changes.snapshot || changes.repo) {
      this.lineage = undefined;
      this.nodes = new Map(this.snapshot.nodes.map((n) => [n.id, n]));
      this.trail = [];
      this.restore = undefined;
    }
    if (changes.business && !changes.focus && !changes.snapshot && !changes.repo && this.selected)
      this.restore = this.location(this.selected.id);
    if (changes.snapshot || changes.focus || changes.repo || changes.business) this.load();
  }
  async load() {
    const ticket = ++this.ticket;
    const restore = this.restore?.owner === this.focus.id ? this.restore : undefined;
    this.restore = undefined;
    this.raw = undefined;
    this.data = undefined;
    this.story = undefined;
    this.expanded = restore?.expanded ?? new Set();
    this.index = 0;
    this.hover = undefined;
    this.hovered = undefined;
    this.diagram = undefined;
    this.selected = undefined;
    this.error = '';
    this.query = '';
    this.found = [];
    this.matchedParts.clear();
    this.history = [];
    try {
      const version = '?snapshot=' + encodeURIComponent(this.snapshot.id);
      const request = api<Flow>(
        this.repo + '/control-flow' + version + '&id=' + encodeURIComponent(this.focus.id),
      );
      if (this.business && !this.lineage)
        this.lineage = api<Lineage>(this.repo + '/lineage' + version).catch(() => undefined);
      const [response, lineage] = await Promise.all([request, this.business ? this.lineage : undefined]);
      if (ticket !== this.ticket) return;
      this.raw = response;
      if (this.business && !lineage) {
        this.lineage = undefined;
        response.warnings.push('Database evidence unavailable.');
      }
      this.tests = this.business ? relatedTests(this.focus.id, this.snapshot.links, this.nodes) : [];
      this.observations = lineage;
      this.project();
      if (restore) {
        this.history = restore.history;
        this.query = restore.query;
        this.index = restore.index;
        this.updateMatches();
        this.select(restore.step, false, false);
      } else if (response.first != null) this.select(response.first, false, false);
      requestAnimationFrame(() => {
        if (ticket !== this.ticket) return;
        if (restore) {
          if (this.viewport) this.viewport.scale({ amount: restore.zoom / this.viewport.zoom });
          this.select(restore.step, true, false);
        } else if (this.selected) this.viewport?.reveal(this.selected.id, false);
      });
    } catch (e) {
      if (ticket === this.ticket) this.error = e instanceof Error ? e.message : 'Could not read this flow.';
    }
  }
  private project() {
    this.story = this.business ? businessFlow(this.raw!, this.observations, this.expanded) : undefined;
    this.data = this.story?.flow ?? this.raw!;
    for (const step of this.story?.flow.steps ?? []) {
      const targets = step.calls.filter((c) => c.kind === 'dispatch' || c.kind === 'candidate');
      if (targets.length === 1 && targets[0].kind === 'dispatch' && step.kind === 'action') {
        const node = this.nodes.get(targets[0].target);
        if (node) {
          step.kind = 'dispatch';
          step.label = label(node);
        }
      }
    }
    this.diagram = layoutFlow(this.data);
    this.decisions = this.data.steps.filter((s) => typeOf(s) === 'decision' || s.kind === 'loop').length;
    this.exits = this.raw!.steps.filter((s) => !s.branches.length && s.kind !== 'unknown').length;
  }
  toggle(block: Block, id = block.id) {
    if (this.expanded.has(block.id)) this.expanded.delete(block.id);
    else this.expanded.add(block.id);
    this.hover = undefined;
    this.hovered = undefined;
    this.project();
    this.updateMatches();
    const next = this.story!.visible.get(id)!;
    this.select(next, false, false);
    requestAnimationFrame(() => {
      if (this.selected?.id === next) this.viewport?.reveal(next);
    });
  }
  private updateMatches() {
    const ids = new Set(matches(this.data?.steps || [], this.query).map((s) => s.id));
    this.matchedParts.clear();
    if (this.story)
      for (const s of matches(this.raw!.steps, this.query)) {
        ids.add(this.story.visible.get(s.id)!);
        this.matchedParts.add(s.id);
      }
    this.found = this.data?.steps.filter((s) => ids.has(s.id)) ?? [];
    if (this.index >= this.found.length) this.index = 0;
  }
  private location(step: number): ReturnPoint {
    return {
      owner: this.focus.id,
      step,
      query: this.query,
      index: this.index,
      history: this.history,
      expanded: this.expanded,
      zoom: this.viewport?.zoom ?? 1,
    };
  }
  follow(dest: Vertex) {
    if (dest.id === this.focus.id || !this.selected) return;
    this.trail.push(this.location(this.selected.id));
    this.openMethod.emit(dest);
  }
  returnToCaller() {
    if (this.previous?.id === this.trail.at(-1)?.owner) this.restore = this.trail.pop();
    this.back.emit();
  }
  select(id: number, scroll = true, remember = true) {
    id = this.story?.visible.get(id) ?? id;
    const card = this.diagram?.nodes.get(id);
    if (!card) return;
    if (remember && this.selected && this.selected.id !== id) this.history.push(this.selected.id);
    this.selected = card.step;
    this.inspector?.nativeElement.scrollTo(0, 0);
    if (scroll) this.viewport?.reveal(id);
  }
  undo() {
    const last = this.history.pop();
    if (last != null) this.select(last, true, false);
  }
  search() {
    this.updateMatches();
    this.index = 0;
    if (this.found.length) this.select(this.found[0].id, true, false);
  }
  cycle(delta: number) {
    if (!this.found.length) return;
    this.index = (this.index + delta + this.found.length) % this.found.length;
    this.select(this.found[this.index].id, true, false);
  }
  step(id: number) {
    return this.diagram!.nodes.get(id)!.step;
  }
  source(line: number) {
    this.openSource.emit({ node: this.focus, line });
  }
}
