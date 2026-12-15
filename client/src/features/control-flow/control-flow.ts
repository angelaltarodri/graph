import { Component, ElementRef, EventEmitter, Input, Output, SimpleChanges, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { key, ViewState } from '../navigation/view-link';
import { Scenario, Tab } from '../scenario/scenario';
import { ScenarioPanel } from '../scenario/scenario-panel';
import {
  saveScenario,
  restoreScenario,
  forgetScenarios,
  sampleLink,
  applySample,
} from '../scenario/scenario-store';
import { operation, callKinds } from '../business-flow/operation';
import { classify, labels, testing, Purpose } from '../navigation/purpose';
import { api } from '../../api';
import { Snapshot, Vertex, label, statuses } from '../../model';
import { businessFlow, relatedTests, Story, Block } from '../business-flow/business-model';
import { Lineage, actionLabels } from '../../lineage-model';
import { ScrollViewport } from '../viewport/scroll-viewport';
import { Flow, Step, Wire, kinds, layoutFlow, matches, typeOf } from './flow-model';

interface ReturnPoint {
  owner: string;
  anchor?: Step;
  step: number;
  query: string;
  index: number;
  history: number[];
  expanded: Set<number>;
  zoom: number;
  detailed: boolean;
}

@Component({
  selector: 'graph-control-flow',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, ScrollViewport, ScenarioPanel],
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
  @Output() switchFlow = new EventEmitter<Vertex>();
  @Output() openSource = new EventEmitter<{ node: Vertex; line: number }>();
  @Output() openMethod = new EventEmitter<Vertex>();
  @Output() callGraph = new EventEmitter<Vertex>();
  @Output() back = new EventEmitter<void>();
  @ViewChild(ScrollViewport) viewport?: ScrollViewport;
  @ViewChild('inspector') inspector?: ElementRef<HTMLElement>;
  @ViewChild('testList') testList?: ElementRef<HTMLDetailsElement>;
  raw?: Flow;
  overview?: Flow;
  detail?: Flow;
  detailed = false;
  testsVisible = false;
  callKinds = callKinds;
  roles = new Map<string, Purpose>();
  get purpose() {
    return labels[this.roles.get(this.focus.id) ?? 'unknown'];
  }
  get testContext() {
    return testing(this.roles.get(this.focus.id));
  }
  get selectedOwner() {
    return this.nodes.get(this.selected?.owner ?? '') ?? this.focus;
  }
  get stepOwner() {
    const v = this.selectedOwner;
    return v.detail + '.' + v.name;
  }
  private testIndex = new Map<string, Vertex[]>();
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
  rejections = 0;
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
  trial?: Scenario;
  trialId = 'new';
  trialTab: Tab = 'inputs';
  editing = false;
  trialWarning = '';
  private scope = '';
  exportTrial() {
    return this.trial && this.trial.values.size ? sampleLink(this.scope, this.trial) : undefined;
  }
  private initScenario(v?: ViewState) {
    this.trial = new Scenario(this.raw!);
    this.scope = key(
      JSON.stringify([
        this.repo,
        this.signature,
        this.detailed,
        this.raw!.steps.map((s) => [s.id, s.rule, s.forwarded, s.createdMember, s.branches]),
      ]),
    );
    this.trialId = 'new';
    this.trialWarning = '';
    this.editing = !v || !!v.panel;
    this.trialTab =
      v?.panel === 'assumptions' || v?.panel === 'decisions'
        ? v.panel
        : [...this.trial.fields.values()].some((f) => !f.state)
          ? 'inputs'
          : this.trial.fields.size
            ? 'assumptions'
            : 'decisions';
    if (v?.scenario && v.scenario !== 'new') {
      try {
        if (
          v.scenario.startsWith('sample.')
            ? applySample(this.scope, v.scenario, this.trial)
            : restoreScenario(localStorage, this.scope, v.scenario, this.trial)
        ) {
          if (v.scenario.startsWith('sample.')) {
            this.saveTrial();
            return;
          }
          this.trialId = v.scenario;
          return;
        }
      } catch {}
      this.editing = true;
      this.trialWarning =
        'Saved values are unavailable in this browser or the flow changed. Starting with unknowns.';
    }
  }
  saveTrial() {
    if (!this.trial) return;
    try {
      this.trialId = saveScenario(localStorage, this.scope, this.trial);
      this.trialWarning = '';
    } catch {
      this.trialId = 'unsaved';
      this.trialWarning = 'Browser storage is unavailable. These values will be lost on reload.';
    }
  }
  forgetTrials() {
    try {
      forgetScenarios(localStorage, this.scope);
    } catch {
      this.trialWarning = 'Could not clear browser storage.';
    }
  }
  toggleEditor() {
    this.editing = !this.editing;
    if (this.editing && this.trial && this.selected) {
      const field = [...this.trial.fields.values()].find((f) => f.sites.has(this.selected!.id));
      if (field) this.trialTab = field.state ? 'assumptions' : 'inputs';
    }
    this.inspector?.nativeElement.scrollTo(0, 0);
  }
  toggleScenario() {
    if (!this.selected || !this.raw) return;
    const id = this.selected.id;
    if (this.trial) this.trial = undefined;
    else this.initScenario();
    this.history = [];
    this.hover = undefined;
    this.hovered = undefined;
    this.project();
    this.updateMatches();
    this.select(id, false, false);
    requestAnimationFrame(() => {
      if (this.selected) this.viewport?.reveal(this.selected.id);
    });
  }
  inspectStep(id: number, scroll = true) {
    this.editing = false;
    this.select(id, scroll);
  }
  collapsed(step: Step) {
    const b = this.story?.blocks.get(step.id);
    return !this.trial && !this.detailed && b && !this.expanded.has(b.id) && b.members.length > 1
      ? b
      : undefined;
  }
  active(w: Wire) {
    if (this.hover) return this.hover === w;
    const id = this.hovered ?? this.selected?.id;
    return w.from === id || w.to === id;
  }
  readonly wireColors = ['#94a9bf', '#077b6b', '#8262ba', '#c65b5f', '#ae6f17', '#c4d0dd'];
  tip(w: Wire) {
    const path = this.trial?.edge(w.from, w.to);
    if (path === 'excluded') return 5;
    if (path === 'open') return 4;
    if (path === 'chosen') return 1;
    return w.failure ? 3 : w.back ? 2 : this.active(w) && !path ? 1 : 0;
  }
  showTests() {
    if (this.trial && this.editing) {
      this.editing = false;
      requestAnimationFrame(() => this.showTests());
      return;
    }
    const el = this.testList?.nativeElement;
    if (el) {
      el.open = true;
      el.scrollIntoView({ block: 'nearest' });
    }
  }
  ready: Promise<void> = Promise.resolve();
  private signature = '';
  private revision() {
    const ids = new Set(this.raw?.steps.map((s) => s.owner ?? this.focus.id));
    // Preserve existing bookmarks except where new expression steps change local IDs.
    const structure = this.raw?.steps.some((s) => s.hint?.role === 'choice')
      ? JSON.stringify(this.raw.steps.map((s) => [s.id, s.startOffset, s.kind]))
      : '';
    this.signature = key([...ids].map((id) => id + this.nodes.get(id)?.hash).join('|') + structure);
  }
  capture(): Partial<ViewState> {
    return {
      ...this.viewport?.position(),
      level: this.business ? (this.detailed ? 'detailed' : 'overview') : undefined,
      step: this.selected?.id,
      scenario: this.trial ? this.trialId : undefined,
      panel: this.trial && this.editing ? this.trialTab : undefined,
      signature: this.signature,
      find: this.query,
      match: this.query ? this.index : undefined,
      groups: [...this.expanded].join(','),
      related: this.testList?.nativeElement.open,
    };
  }
  restoreLink(v: ViewState) {
    if (!this.raw) return false;
    if (this.business) {
      this.detailed = v.level === 'detailed';
      this.raw = this.detailed ? this.detail : this.overview;
    }
    this.revision();
    const same = !v.signature || v.signature === this.signature;
    this.trial = undefined;
    if (this.business && v.scenario && same) this.initScenario(v);
    this.expanded = new Set(
      same && v.groups ? v.groups.split(',').map(Number).filter(Number.isSafeInteger) : [],
    );
    this.history = [];
    this.hover = undefined;
    this.hovered = undefined;
    this.project();
    this.query = v.find ?? '';
    this.index = Math.max(0, Math.floor(v.match ?? 0));
    this.updateMatches();
    const valid = same && (v.step == null || this.diagram?.nodes.has(v.step));
    const id = valid && v.step != null ? v.step : this.raw?.first;
    if (id != null) this.select(id, false, false);
    return !!valid;
  }
  restorePosition(v: ViewState) {
    if (this.testList) this.testList.nativeElement.open = !!v.related;
    this.viewport?.restore(v);
    if (v.x == null && this.selected) this.viewport?.reveal(this.selected.id);
  }
  ngOnChanges(changes: SimpleChanges) {
    if (changes.snapshot || changes.repo) {
      this.lineage = undefined;
      this.nodes = new Map(this.snapshot.nodes.map((n) => [n.id, n]));
      this.roles = classify(this.snapshot.nodes, this.snapshot.links);
      this.testIndex.clear();
      this.trail = [];
      this.restore = undefined;
    }
    if (
      !this.restore &&
      changes.business &&
      !changes.focus &&
      !changes.snapshot &&
      !changes.repo &&
      this.selected
    )
      this.restore = this.location(this.selected.id);
    if (changes.snapshot || changes.focus || changes.repo || changes.business) this.ready = this.load();
  }
  async load() {
    const ticket = ++this.ticket;
    const restore = this.restore?.owner === this.focus.id ? this.restore : undefined;
    this.restore = undefined;
    this.trial = undefined;
    this.raw = this.overview = this.detail = undefined;
    this.detailed = restore?.detailed ?? false;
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
      if (this.business) {
        const open = (id: string) =>
          api<Flow>(this.repo + '/control-flow' + version + '&id=' + encodeURIComponent(id));
        const [overview, detail] = await Promise.all([
          operation(response, !!this.focus.endpoint, open, this.nodes, label),
          operation(response, false, open, this.nodes, label, true),
        ]);
        if (ticket !== this.ticket) return;
        this.overview = overview;
        this.detail = detail;
        this.raw = this.detailed ? detail : overview;
      } else this.raw = response;
      if (this.business && !lineage) {
        this.lineage = undefined;
        this.raw.warnings.push('Database evidence unavailable.');
      }
      this.tests = [];
      this.observations = lineage;
      this.revision();
      this.project();
      if (restore) {
        this.history = restore.history;
        this.query = restore.query;
        this.index = restore.index;
        this.updateMatches();
        if (restore.anchor) restore.step = this.findAnchor(restore.anchor)?.id ?? this.raw.first ?? -1;
        else if (!this.raw.steps.some((s) => s.id === restore.step)) restore.step = this.raw.first ?? -1;
        this.select(restore.step, false, false);
      } else if (this.raw.first != null) this.select(this.raw.first, false, false);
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
  private findAnchor(anchor: Step) {
    const same = (s: Step) =>
      (s.owner ?? this.focus.id) === anchor.owner &&
      (s.localId ?? s.id) === anchor.localId &&
      s.line === anchor.line &&
      s.startOffset === anchor.startOffset;
    // Control flow represents a supplied lambda at the enclosing call site.
    return this.raw?.steps.find(same) ?? this.raw?.steps.find((s) => s.callback?.steps.some(same));
  }
  switchDiagram() {
    const owner = this.selectedOwner;
    if (this.business && this.selected && this.selected.id < 0) {
      this.restore = {
        ...this.location(-1),
        anchor: this.selected,
        owner: owner.id,
        history: [],
        expanded: new Set(),
      };
    }
    this.switchFlow.emit(owner);
  }
  changeLevel(detailed: boolean) {
    if (this.detailed === detailed || !this.selected) return;
    if (detailed && this.selectedOwner !== this.focus) {
      this.follow(this.selectedOwner, true, this.selected);
      return;
    }
    const anchor = this.selected;
    this.detailed = detailed;
    this.raw = detailed ? this.detail : this.overview;
    this.revision();
    const step = this.findAnchor(anchor);
    this.history = [];
    this.hover = undefined;
    this.project();
    this.updateMatches();
    this.select(step?.id ?? this.raw!.first!, false, false);
    requestAnimationFrame(() => {
      if (this.selected) this.viewport?.reveal(this.selected.id);
    });
  }
  private project() {
    this.story = this.business
      ? businessFlow(this.raw!, this.observations, this.expanded, this.detailed || !!this.trial)
      : undefined;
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
    this.rejections = this.raw!.steps.filter((s) => typeOf(s) === 'failure').length;
    this.decisions = this.raw!.steps.filter((s) => typeOf(s) === 'decision' || s.kind === 'loop').length;
    this.exits = this.raw!.steps.filter((s) => !s.branches.length && s.kind !== 'unknown').length;
  }
  validationStep(id: number) {
    return this.raw?.steps.find((s) => s.id === id);
  }
  showCheck(id: number, step?: number) {
    if (step == null && this.expanded.has(id)) this.expanded.delete(id);
    else this.expanded.add(id);
    this.hover = undefined;
    this.history = [];
    this.project();
    this.updateMatches();
    this.select(step ?? id, false, false);
    requestAnimationFrame(() => {
      if (this.selected) this.viewport?.reveal(this.selected.id);
    });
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
      detailed: this.detailed,
    };
  }
  follow(dest: Vertex, detailed = this.detailed, anchor?: Step) {
    if (dest.id === this.focus.id || !this.selected) return;
    this.trail.push(this.location(this.selected.id));
    if (detailed)
      this.restore = {
        ...this.location(-1),
        anchor,
        owner: dest.id,
        history: [],
        query: '',
        index: 0,
        expanded: new Set(),
        detailed: true,
      };
    this.openMethod.emit(dest);
  }
  returnToCaller() {
    if (this.previous?.id === this.trail.at(-1)?.owner) this.restore = this.trail.pop();
    this.back.emit();
  }
  select(id: number, scroll = true, remember = true, resetPanel = true) {
    id = this.story?.visible.get(id) ?? id;
    const card = this.diagram?.nodes.get(id);
    if (!card) return;
    if (remember && this.selected && this.selected.id !== id) this.history.push(this.selected.id);
    this.selected = card.step;
    if (this.business) {
      const id = this.selectedOwner.id;
      if (!this.testIndex.has(id)) this.testIndex.set(id, relatedTests(id, this.snapshot.links, this.nodes));
      this.tests = this.testIndex.get(id)!;
    }
    if (resetPanel) this.inspector?.nativeElement.scrollTo(0, 0);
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
    this.openSource.emit({ node: this.selectedOwner, line });
  }
}
