export type Branch = { label: string; to: number };
export type Call = { target: string; kind: string; line: number };
export type Step = {
  id: number;
  kind: string;
  label: string;
  line: number;
  end: number;
  source: string;
  branches: Branch[];
  calls: Call[];
};
export type Flow = { owner: string; first: number | null; steps: Step[]; warnings: string[] };
export const kinds: Record<string, string> = {
  action: 'Action',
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
};
const width = 278,
  height = 92,
  stride = 330,
  row = 148;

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
  const lanes = rows.reduce((n, r) => Math.max(n, r.length), 1);
  const cards: Card[] = [];
  for (const group of rows) {
    group.sort(
      (a, b) =>
        Number(!a.step.branches.length) - Number(!b.step.branches.length) ||
        a.step.line - b.step.line ||
        b.step.id - a.step.id,
    );
    group.forEach((card, i) => {
      card.x = 54 + i * stride;
      card.y = 30 + card.rank * row;
      cards.push(card);
    });
  }
  const wires: Wire[] = [];
  const right = 54 + (lanes - 1) * stride + width;
  const tracks: number[] = [];
  for (const card of cards) {
    const x = card.x + width / 2,
      y = card.y + height;
    for (const [i, edge] of card.step.branches.entries()) {
      const child = nodes.get(edge.to)!;
      const target = child.x + width / 2;
      const back = backs.has(edge);
      let path: string, lx: number, ly: number;
      const middle = y + (row - height) / 2;
      if (back || child.rank > card.rank + 1) {
        const lo = Math.min(card.rank, child.rank),
          hi = Math.max(card.rank, child.rank);
        let bank = tracks.findIndex((end) => end < lo);
        if (bank < 0) bank = tracks.length;
        tracks[bank] = hi;
        const extent = rows.slice(lo, hi + 1).reduce((max, group) => Math.max(max, group.length), 1);
        const rail = 54 + (extent - 1) * stride + width + 34 + bank * 22;
        const startX = x + 32;
        const endX = target + 34;
        path = `M${startX} ${y} V${middle - 8} H${rail} V${child.y - 18} H${endX} V${child.y - 4}`;
        lx = startX + 60;
        ly = middle - 8;
      } else {
        const startX = x + (target > x ? 28 : target < x ? -28 : 0);
        const endX = target + (x > target ? -24 : x < target ? 24 : 0);
        path = `M${startX} ${y} V${middle} H${endX} V${child.y - 4}`;
        lx = target === x ? x : (startX + endX) / 2;
        ly = middle;
      }
      if (card.step.branches.some((b, j) => j < i && b.to === edge.to)) {
        const previous = wires.find((w) => w.from === card.step.id && w.to === edge.to);
        if (previous) previous.text += ' / ' + edge.label;
        continue;
      }
      wires.push({
        from: card.step.id,
        to: edge.to,
        path,
        back,
        x: lx,
        y: ly,
        text: edge.label === 'Next' ? (back ? 'Repeat' : '') : edge.label,
      });
    }
  }
  return { cards, nodes, wires, width: right + 54 + tracks.length * 22, height: rows.length * row + 8 };
}
