export type Branch = { label: string; to: number };
export type Call = {
  target: string;
  kind: string;
  line: number;
  primary?: boolean;
  registration?: string;
  registrationLine?: number;
  validationCandidate?: boolean;
};
export type Term = { op: string; type?: string; value?: string; args?: Term[] };
export type Step = {
  rule?: { test: Term; sources: { owner: string; line: number }[] };
  createdMember?: string;
  forwarded?: (string | null)[];
  bindings?: Map<string, string>;
  scope?: string;
  id: number;
  kind: string;
  label: string;
  line: number;
  end: number;
  source: string;
  branches: Branch[];
  owner?: string;
  localId?: number;
  validation?: { members: number[]; failures: number[]; decisions: number[]; next: number };
  validator?: number;
  callback?: Flow;
  context?: string;
  calls: Call[];
  startOffset?: number;
  endOffset?: number;
  hint?: { role: string; subject: string; title: string };
};
export type Flow = {
  parameters?: string[];
  owner: string;
  first: number | null;
  steps: Step[];
  warnings: string[];
};
export const kinds: Record<string, string> = {
  action: 'Action',
  implementation: 'Inferred service',
  delegated: 'Method call',
  resume: 'Return',
  callback: 'Callback supplied',
  assertion: 'Assertion',
  validation: 'Validation',
  group: 'Preparation',
  save: 'Save call',
  effect: 'Data access',
  dispatch: 'Inferred handler',
  decision: 'Decision',
  loop: 'Loop',
  switch: 'Switch',
  throw: 'Throw',
  exceptionCall: 'Throw · inferred',
  return: 'Return',
  exit: 'End',
  unknown: 'Unresolved',
  break: 'Break',
  continue: 'Continue',
};
export const typeOf = (s: Step) =>
  ['throw', 'exceptionCall'].includes(s.kind)
    ? 'failure'
    : ['decision', 'switch'].includes(s.kind)
      ? 'decision'
      : ['loop', 'break', 'continue'].includes(s.kind)
        ? 'loop'
        : ['return', 'exit'].includes(s.kind)
          ? 'end'
          : s.kind;

export function matches(steps: Step[], query: string) {
  const clean = (s: string) => s.toLowerCase().replace(/[\s_.-]/g, '');
  const term = clean(query);
  if (!term) return [];
  return steps.filter((s) =>
    /^l?\d+$/.test(term)
      ? s.line === Number(term.replace('l', ''))
      : clean([s.label, s.source, kinds[s.kind]].join(' ')).includes(term),
  );
}

export type Card = { step: Step; x: number; y: number; rank: number; incoming: number[] };
export type Wire = {
  from: number;
  to: number;
  path: string;
  text: string;
  x: number;
  y: number;
  back: boolean;
  labelWidth: number;
  failure: boolean;
};
const width = 278,
  height = 92,
  stride = 320;

// Remove DFS back edges only for ranking. Retain them as explicit return
// paths. A join goes below its longest incoming path, never in source-line order.
export function layoutFlow(flow: Flow) {
  const nodes = new Map(
    flow.steps.map((step) => [step.id, { step, x: 0, y: 0, rank: 0, incoming: [] as number[] }]),
  );
  const state = new Map<number, number>();
  const backs = new Set<Branch>();
  const order: Card[] = [];
  const stack = flow.first == null ? [] : [{ id: flow.first, index: 0 }];
  while (stack.length) {
    const frame = stack[stack.length - 1];
    const card = nodes.get(frame.id)!;
    state.set(frame.id, 1);
    const edge = card.step.branches[frame.index++];
    if (!edge) {
      state.set(frame.id, 2);
      order.push(card);
      stack.pop();
    } else {
      nodes.get(edge.to)!.incoming.push(frame.id);
      if (state.get(edge.to) === 1) backs.add(edge);
      if (!state.has(edge.to)) stack.push({ id: edge.to, index: 0 });
    }
  }
  const rows: Card[][] = [];
  for (const card of order.reverse()) {
    (rows[card.rank] ??= []).push(card);
    for (const edge of card.step.branches) {
      if (backs.has(edge)) continue;
      const child = nodes.get(edge.to)!;
      child.rank = Math.max(child.rank, card.rank + 1);
    }
  }
  const cards: Card[] = [];
  // Keep siblings together under their actual parent. Sorting all exits
  // after all continuations creates crossings between independent arms.
  for (const group of rows) {
    const parent = (c: Card) =>
      nodes.get(c.incoming.find((id) => nodes.get(id)!.rank === c.rank - 1)!)?.x ?? 0;
    group.sort(
      (a, b) =>
        parent(a) - parent(b) ||
        Number(!a.step.branches.length) - Number(!b.step.branches.length) ||
        a.step.line - b.step.line ||
        b.step.id - a.step.id,
    );
    group.forEach((c, i) => {
      c.x = 40 + i * stride;
      cards.push(c);
    });
  }
  const right = 40 + rows.reduce((max, r) => Math.max(max, r.length - 1), 0) * stride + width;
  // Reserve the space above both outcomes for parallel decisions. Propagate
  // that alignment through the preceding single-successor cards.
  for (let i = rows.length - 2; i >= 0; i--) {
    const group = rows[i];
    if (group.length === 1 && rows[i + 1].filter((c) => c.step.branches.length > 0).length < 2) continue;
    let minimum = 40;
    group.forEach((c, j) => {
      const children = c.step.branches
        .map((b) => nodes.get(b.to)!)
        .filter((child) => child.rank === i + 1 && child.incoming.length === 1);
      // Keep the continuation on the same track when the other
      // branches end in throws, including multiple validation exits.
      const continuing = children.filter((child) => typeOf(child.step) !== 'failure');
      const desired =
        continuing.length === 1 && children.length > 1
          ? continuing[0].x
          : children.length
            ? children.reduce((sum, child) => sum + child.x, 0) / children.length
            : c.x;
      c.x = Math.max(minimum, Math.min(desired, right - width - (group.length - j - 1) * stride));
      minimum = c.x + stride;
    });
  }
  const rails: { lo: number; hi: number; x: number }[] = [];
  let extent = right;
  type Route = {
    from: Card;
    to: Card;
    back: boolean;
    labels: string[];
    rail?: number;
    start: number;
    end: number;
    out: number;
    into: number;
    labelWidth: number;
  };
  const outgoing = new Map<number, Route[]>(),
    incoming = new Map<number, Route[]>();
  for (const card of cards) {
    const dests = new Map<number, Route>();
    for (const edge of card.step.branches) {
      const existing = dests.get(edge.to);
      if (existing) {
        existing.labels.push(edge.label);
        continue;
      }
      const to = nodes.get(edge.to)!;
      const back = backs.has(edge);
      const route: Route = {
        from: card,
        to,
        back,
        labels: [edge.label],
        start: 0,
        end: 0,
        out: 0,
        into: 0,
        labelWidth: 120,
      };
      if (back || to.rank > card.rank + 1) {
        const lo = Math.min(card.rank, to.rank),
          hi = Math.max(card.rank, to.rank);
        // Keep bypasses close to the rows they actually span.
        let x = 0;
        for (let i = lo; i <= hi; i++) x = Math.max(x, rows[i].at(-1)!.x + width + 32);
        const reserved = rails.filter((r) => r.lo <= hi && lo <= r.hi).sort((a, b) => a.x - b.x);
        for (const rail of reserved) if (Math.abs(rail.x - x) < 22) x = rail.x + 22;
        rails.push({ lo, hi, x });
        route.rail = x;
        extent = Math.max(extent, x);
      }
      dests.set(edge.to, route);
      if (!incoming.has(edge.to)) incoming.set(edge.to, []);
      incoming.get(edge.to)!.push(route);
    }
    outgoing.set(card.step.id, [...dests.values()]);
  }
  // Each turn reserves its own horizontal interval in the gap. The first
  // strip is reserved for labels directly below their source ports.
  const gaps = Array.from({ length: rows.length + 1 }, () => [] as [number, number][][]);
  function reserve(gap: number, x: number, u: number) {
    const lanes = gaps[gap];
    const lo = Math.min(x, u),
      hi = Math.max(x, u);
    let lane = lanes.findIndex((spans) => spans.every(([a, b]) => b + 10 < lo || hi + 10 < a));
    if (lane < 0) lane = lanes.length;
    (lanes[lane] ??= []).push([lo, hi]);
    return lane;
  }
  for (const routes of incoming.values()) {
    routes.sort((a, b) => (a.rail ?? a.from.x) - (b.rail ?? b.from.x));
    routes.forEach((r, i) => {
      const n = routes.length;
      r.end = r.to.x + width / 2 + (i - (n - 1) / 2) * Math.min(52, 228 / n);
    });
  }
  for (const routes of outgoing.values()) {
    const ordered = [...routes].sort((a, b) => (a.rail ?? a.end) - (b.rail ?? b.end));
    ordered.forEach((r, i) => {
      const n = ordered.length;
      const pitch = Math.min(128, 260 / n);
      r.start = r.from.x + width / 2 + (i - (n - 1) / 2) * pitch;
      r.labelWidth = Math.max(1, Math.min(120, pitch - 5));
      if (r.start !== r.end || r.rail) r.out = reserve(r.from.rank + 1, r.start, r.rail ?? r.end);
      if (r.rail) r.into = reserve(r.to.rank, r.rail, r.end);
    });
  }
  // A wide switch has room for captions at the destinations instead.
  const destinationLabel = (route: Route) =>
    outgoing.get(route.from.step.id)!.length > 3 && incoming.get(route.to.step.id)!.length === 1;
  const turns: number[] = [];
  let top = 0;
  gaps.forEach((lanes, i) => {
    const named =
      i && rows[i - 1].some((c) => outgoing.get(c.step.id)!.some((r) => r.back || r.labels[0] !== 'Next'));
    turns[i] = top + (named ? 44 : 18);
    const below = rows[i]?.some((c) => incoming.get(c.step.id)?.some(destinationLabel));
    top = turns[i] + Math.max(0, lanes.length - 1) * 15 + (below ? 48 : 20);
    for (const card of rows[i] ?? []) card.y = top;
    top += height;
  });
  const wires: Wire[] = [];
  for (const routes of outgoing.values())
    for (const r of routes) {
      const { from, to, start, end, rail, back, labelWidth } = r;
      const y = from.y + height;
      let path = 'M' + start + ' ' + y;
      if (start !== end || rail) path += ' V' + (turns[from.rank + 1] + 15 * r.out) + ' H' + (rail ?? end);
      if (rail) path += ' V' + (turns[to.rank] + 15 * r.into) + ' H' + end;
      path += ' V' + (to.y - 4);
      const text = r.labels.join(' / ');
      wires.push({
        from: from.step.id,
        to: to.step.id,
        path,
        back,
        x: destinationLabel(r) ? end : start,
        y: destinationLabel(r) ? to.y - 25 : y + 21,
        labelWidth: destinationLabel(r) ? 120 : labelWidth,
        failure: typeOf(to.step) === 'failure',
        text: text === 'Next' ? (back ? 'Repeat' : '') : text,
      });
    }
  return {
    cards,
    nodes,
    wires,
    width: extent + 40,
    height: rows.length ? top - height + 36 : 0,
  };
}
