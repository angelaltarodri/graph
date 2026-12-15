import type { Flow, Step, Term } from '../control-flow/flow-model';

export type Tab = 'inputs' | 'assumptions' | 'decisions';
export type Field = {
  id: string;
  path: string;
  label: string;
  state: boolean;
  type: string;
  step: Step;
  choices: Set<string>;
  sites: Set<number>;
};
export type Check = { step: Step; answer?: boolean; reason: string };
type Decimal = { digits: string };
const present = Symbol('present');
type Value = undefined | null | boolean | string | Decimal | typeof present;
const words = (v: string) =>
  v
    .replace(/\(\)$/, '')
    .replace(/^_+/, '')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replaceAll('_', ' ')
    .replace(/^./, (s) => s.toUpperCase());
export const numberPattern = /^-?\d+(?:\.\d+)?$/;
function decimal(text: string): Decimal | undefined {
  return numberPattern.test(text) && text.length <= 60 ? { digits: text } : undefined;
}
// Compare entered decimal strings exactly, including values beyond JS safe integers.
function compare(a: Decimal, b: Decimal) {
  const places = (x: string) => x.split('.')[1]?.length ?? 0;
  const n = Math.max(places(a.digits), places(b.digits));
  const scaled = (x: string) => BigInt(x.replace('.', '') + '0'.repeat(n - places(x)));
  const diff = scaled(a.digits) - scaled(b.digits);
  return diff === 0n ? 0 : diff > 0n ? 1 : -1;
}
function evaluate(t: Term, get: (term: Term) => Value): Value {
  const op = t.op;
  if (op === 'input' || op === 'state') return get(t);
  if (op === 'boolean') return t.value === 'true';
  if (op === 'null') return null;
  if (op === 'number') return decimal(t.value ?? '');
  if (op === 'text') return t.value;
  if (!t.args?.length) return;
  const a = evaluate(t.args[0], get);
  if (op === 'not') return typeof a === 'boolean' ? !a : undefined;
  if (op === 'blank' || op === 'empty')
    return a === null
      ? true
      : typeof a === 'string'
        ? op === 'empty'
          ? a.length === 0
          : a.trim().length === 0
        : undefined;
  if (op === 'trim') return typeof a === 'string' ? a.trim() : undefined;
  if (op === 'isNumber') return a === null ? false : typeof a === 'object' ? true : undefined;
  if (op === '&&' && a === false) return false;
  if (op === '||' && a === true) return true;
  if (op === '??' && a !== null) return a;
  if (t.args.length !== 2) return;
  const b = evaluate(t.args[1], get);
  if (op === '??') return b;
  if (op === '&&') return b === false ? false : a === true && b === true ? true : undefined;
  if (op === '||') return b === true ? true : a === false && b === false ? false : undefined;
  if (a === undefined || b === undefined) return;
  if (op === 'equalsIgnoreCase') {
    if (a === null || b === null) return a === b;
    // Stay conservative where Unicode case folding can differ across runtimes.
    if (typeof a !== 'string' || typeof b !== 'string' || /[^\x00-\x7f]/.test(a + b)) return;
    return a.toLowerCase() === b.toLowerCase();
  }
  if (a !== null && b !== null && typeof a === 'object' && typeof b === 'object') {
    const v = compare(a, b);
    switch (op) {
      case '>':
        return v > 0;
      case '<':
        return v < 0;
      case '>=':
        return v >= 0;
      case '<=':
        return v <= 0;
      case '==':
        return v === 0;
      case '!=':
        return v !== 0;
    }
  }
  if (
    (op === '==' || op === '!=') &&
    (a === null || b === null || (typeof a === typeof b && a !== present && b !== present))
  )
    return op === '==' ? a === b : a !== b;
  return;
}

function parse(f: Field, raw: string | undefined): Value {
  if (!raw) return;
  if (raw === 'null') return null;
  if (f.type === 'presence' && raw === 'present') return present;
  if (f.type === 'boolean' && ['true', 'false'].includes(raw)) return raw === 'true';
  if (f.type === 'number') return decimal(raw);
  if (f.type === 'text' && raw.startsWith('=')) return raw.slice(1);
  return;
}
const display = (v: Value) =>
  v === present
    ? 'present'
    : v === null
      ? 'null'
      : typeof v === 'object'
        ? v.digits
        : typeof v === 'string'
          ? JSON.stringify(v)
          : String(v);

function fieldPath(s: Step, t: Term) {
  const path = t.value ?? '';
  const [root, ...rest] = path.split('.');
  const forwarded = t.op === 'input' && s.bindings?.get(root);
  const scope = forwarded ? 'root' : (s.scope ?? 'root');
  const name = forwarded ? [forwarded, ...rest].join('.') : path;
  // A call outcome is local to its site. Two calls with different arguments
  // must not silently share one answer.
  const site = path.endsWith('()') ? '@' + s.id : '';
  return { name, id: scope + '/' + t.op + '/' + name + site };
}

export class Scenario {
  fields = new Map<string, Field>();
  values = new Map<string, string>();
  checks = new Map<number, Check>();
  reached = new Set<number>();
  blocked = new Map<number, number>();
  decisions: Step[];
  flow: Flow;
  private incoming = new Map<number, Step[]>();
  private nodes: Map<number, Step>;
  constructor(flow: Flow) {
    this.flow = flow;
    this.nodes = new Map(flow.steps.map((s) => [s.id, s]));
    this.decisions = flow.steps.filter(
      (s) => s.kind === 'decision' || s.kind === 'loop' || s.kind === 'switch' || s.kind === 'callback',
    );
    for (const s of flow.steps) {
      for (const b of s.branches) {
        if (!this.incoming.has(b.to)) this.incoming.set(b.to, []);
        this.incoming.get(b.to)!.push(s);
      }
      if (s.rule) this.collect(s, s.rule.test);
    }
    this.run();
  }
  private collect(s: Step, t: Term, choice?: string) {
    if (t.op === 'input' || t.op === 'state') {
      const { name, id } = fieldPath(s, t);
      const field = this.fields.get(id) ?? {
        id,
        path: name,
        label: t.op === 'state' && name.endsWith('()') && s.hint?.role === 'guard'
          ? s.hint.title : words(name.split('.').at(-1)!),
        state: t.op === 'state',
        type: t.type!,
        step: s,
        choices: new Set<string>(),
        sites: new Set<number>(),
      };
      if (field.type === 'presence') field.type = t.type!;
      if (choice != null && field.type === 'text') field.choices.add(choice);
      field.sites.add(s.id);
      this.fields.set(id, field);
    }
    for (const a of t.args ?? [])
      this.collect(s, a, t.args?.find((b) => b !== a && b.op === 'text')?.value ?? choice);
  }
  implicit(field: Field) {
    return (
      field.type === 'presence' &&
      !this.values.has(field.id) &&
      [...this.values.keys()].some(
        (k) => k.startsWith(field.id + '.') && parse(this.fields.get(k)!, this.values.get(k)) !== undefined,
      )
    );
  }
  get resolved() {
    return [...this.checks.values()].filter((c) => c.answer !== undefined).length;
  }
  get open() {
    return this.checks.size - this.resolved;
  }
  get excluded() {
    return this.nodes.size - this.reached.size;
  }
  set(field: Field, value: string) {
    for (const other of this.fields.values()) {
      if (field.type === 'presence' && value !== 'present' && other.id.startsWith(field.id + '.'))
        this.values.delete(other.id);
      if (
        value &&
        other.type === 'presence' &&
        field.id.startsWith(other.id + '.') &&
        this.values.get(other.id) === 'null'
      )
        this.values.set(other.id, 'present');
    }
    if (value) this.values.set(field.id, value);
    else this.values.delete(field.id);
    this.run();
  }
  status(id: number) {
    if (!this.reached.has(id)) return 'Excluded';
    const check = this.checks.get(id);
    return !check ? 'Possible' : check.answer === undefined ? 'Open' : check.answer ? 'Yes' : 'No';
  }
  edge(from: number, to: number) {
    if (!this.reached.has(from)) return 'excluded';
    const check = this.checks.get(from);
    if (!check) return 'possible';
    if (check.answer === undefined) return 'open';
    return check.step.branches[check.answer ? 0 : 1].to === to ? 'chosen' : 'excluded';
  }
  reason(id: number) {
    const blocker = this.blocked.get(id);
    if (blocker != null) {
      const c = this.checks.get(blocker)!;
      return 'Excluded by L' + c.step.line + ' (' + (c.answer ? 'Yes' : 'No') + '). ' + c.reason;
    }
    return (
      this.checks.get(id)?.reason ??
      'A possible step with the current values. Earlier decisions may still be open.'
    );
  }
  private resolve(step: Step, prior?: Set<string>): Check {
    if (
      !step.rule ||
      step.branches.length !== 2 ||
      step.branches[0].label !== 'Yes' ||
      step.branches[1].label !== 'No'
    )
      return {
        step,
        reason:
          step.kind === 'callback'
            ? 'Callback invocation is unknown. Both contexts remain visible.'
            : 'This construct needs source inspection. Alternatives stay open.',
      };
    const evidence = new Set<string>();
    const missing = new Set<string>();
    const answer = evaluate(step.rule.test, (t) => {
      const { id } = fieldPath(step, t);
      const field = this.fields.get(id)!;
      const path = field.path;
      let value = parse(field, this.values.get(id));
      // When an immediately preceding assignment created the tested member,
      // its new value takes precedence over an assumption about initial state.
      const preceding = this.incoming.get(step.id) ?? [];
      if (t.type === 'presence' && field.state && preceding.some((s) => s.createdMember === path)) {
        const active = preceding.filter((s) => !prior || prior.has(s.id + '/' + step.id));
        if (active.length && active.every((s) => s.createdMember === path)) {
          evidence.add(path + ' created at L' + active[0].line);
          return present;
        }
        if (active.some((s) => s.createdMember === path)) value = undefined;
      }
      if (value === undefined && this.implicit(field)) value = present;
      if (value === undefined) missing.add(path);
      else evidence.add((field.state ? 'Assume ' : '') + path + ' = ' + display(value));
      return value;
    });
    const known = typeof answer === 'boolean';
    if (!known)
      evidence.add(
        missing.size
          ? 'Unknown · ' + [...missing].join(', ')
          : 'Unsupported or incomplete expression. Both paths stay open.',
      );
    return { step, answer: known ? answer : undefined, reason: [...evidence].join(' · ') };
  }
  run() {
    this.checks.clear();
    this.blocked.clear();
    // Start conservatively at joins, then refine a direct assignment only
    // when the other incoming paths have already been ruled out.
    for (let pass = 0; pass < 2; pass++) {
      const prior = pass ? new Set<string>() : undefined;
      if (prior)
        for (const id of this.reached)
          for (const { to } of this.nodes.get(id)!.branches)
            if (this.edge(id, to) !== 'excluded') prior.add(id + '/' + to);
      this.reached = new Set<number>();
      this.checks.clear();
      const queue = this.flow.first == null ? [] : [this.flow.first];
      for (const id of queue) {
        if (this.reached.has(id)) continue;
        this.reached.add(id);
        const step = this.nodes.get(id)!;
        if (step.branches.length > 1) {
          const c = this.resolve(step, prior);
          this.checks.set(id, c);
          if (c.answer !== undefined) {
            queue.push(step.branches[c.answer ? 0 : 1].to);
            continue;
          }
        }
        for (const branch of step.branches) queue.push(branch.to);
      }
    }
    const blocked: [number, number][] = [];
    for (const [id, c] of this.checks)
      if (c.answer !== undefined) blocked.push([c.step.branches[c.answer ? 1 : 0].to, id]);
    for (const [id, by] of blocked) {
      if (this.reached.has(id) || this.blocked.has(id)) continue;
      this.blocked.set(id, by);
      for (const branch of this.nodes.get(id)!.branches) blocked.push([branch.to, by]);
    }
  }
}
