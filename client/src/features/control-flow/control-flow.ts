import { Component, ElementRef, EventEmitter, Input, Output, SimpleChanges, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { api } from '../../api';
import { Snapshot, Vertex, label } from '../../model';
import { Flow, Step, kinds, layoutFlow, matches, typeOf } from './flow-model';

interface ReturnPoint {
  owner: string;
  step: number;
  query: string;
  index: number;
  history: number[];
}

@Component({
  selector: 'graph-control-flow',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: 'control-flow.html',
  styleUrl: 'control-flow.css',
})
export class ControlFlowView {
  @Input({ required: true }) repo!: string;
  @Input({ required: true }) snapshot!: Snapshot;
  @Input({ required: true }) focus!: Vertex;
  @Input() previous?: Vertex;
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openMethod = new EventEmitter<Vertex>();
  @Output() callGraph = new EventEmitter<Vertex>();
  @Output() back = new EventEmitter<void>();
  @ViewChild('viewport') viewport?: ElementRef<HTMLElement>;
  @ViewChild('inspector') inspector?: ElementRef<HTMLElement>;
  data?: Flow;
  diagram?: ReturnType<typeof layoutFlow>;
  nodes = new Map<string, Vertex>();
  selected?: Step;
  query = '';
  found: Step[] = [];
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

  ngOnChanges(changes: SimpleChanges) {
    if (changes.snapshot) {
      this.nodes = new Map(this.snapshot.nodes.map((n) => [n.id, n]));
      this.trail = [];
      this.restore = undefined;
    }
    if (changes.snapshot || changes.focus || changes.repo) this.load();
  }

  async load() {
    const ticket = ++this.ticket;
    const restore = this.restore?.owner === this.focus.id ? this.restore : undefined;
    this.restore = undefined;
    this.data = undefined;
    this.diagram = undefined;
    this.selected = undefined;
    this.error = '';
    this.query = '';
    this.found = [];
    this.history = [];
    try {
      const response = await api<Flow>(
        this.repo +
          '/control-flow?snapshot=' +
          encodeURIComponent(this.snapshot.id) +
          '&id=' +
          encodeURIComponent(this.focus.id),
      );
      if (ticket !== this.ticket) return;
      this.data = response;
      this.diagram = layoutFlow(response);
      this.decisions = response.steps.filter((s) => typeOf(s) === 'decision' || s.kind === 'loop').length;
      this.exits = response.steps.filter((s) => !s.branches.length && s.kind !== 'unknown').length;
      if (restore) {
        this.history = restore.history;
        this.query = restore.query;
        this.found = matches(response.steps, restore.query);
        this.index = restore.index;
        this.select(restore.step, false, false);
      } else if (response.first != null) this.select(response.first, false, false);
      requestAnimationFrame(() => {
        if (ticket !== this.ticket) return;
        if (restore) this.select(restore.step, true, false);
        else this.viewport?.nativeElement.scrollTo(0, 0);
      });
    } catch (e) {
      if (ticket === this.ticket)
        this.error = e instanceof Error ? e.message : 'Could not read control flow.';
    }
  }

  follow(dest: Vertex) {
    if (dest.id === this.focus.id || !this.selected) return;
    this.trail.push({
      owner: this.focus.id,
      step: this.selected.id,
      query: this.query,
      index: this.index,
      history: this.history,
    });
    this.openMethod.emit(dest);
  }
  returnToCaller() {
    if (this.previous?.id === this.trail.at(-1)?.owner) this.restore = this.trail.pop();
    this.back.emit();
  }

  select(id: number, scroll = true, remember = true) {
    const card = this.diagram?.nodes.get(id);
    if (!card) return;
    if (remember && this.selected && this.selected.id !== id) this.history.push(this.selected.id);
    this.selected = card.step;
    this.inspector?.nativeElement.scrollTo(0, 0);
    if (!scroll) return;
    const el = this.viewport?.nativeElement;
    if (el)
      el.querySelector<HTMLElement>('[data-step="' + id + '"]')?.scrollIntoView({
        block: 'center',
        inline: 'nearest',
      });
  }
  undo() {
    const last = this.history.pop();
    if (last != null) this.select(last, true, false);
  }
  search() {
    this.found = matches(this.data?.steps || [], this.query);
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
