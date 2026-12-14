import { test } from 'node:test';
import assert from 'node:assert/strict';
import { layoutFlow, matches } from '../src/features/control-flow/flow-model.ts';

const step = (id, line, label, targets = [], kind = 'action') => ({
  id,
  line,
  end: line,
  kind,
  label,
  calls: [],
  source: label,
  branches: targets.map(([label, to]) => ({ label, to })),
});

test('A join follows the longer branch even with arbitrary identifiers and source order', () => {
  const steps = [
    step(6, 1, 'save', [], 'return'),
    step(4, 9, 'second', [['Next', 6]]),
    step(7, 8, 'first', [['Next', 4]]),
    step(
      8,
      2,
      'enabled',
      [
        ['Yes', 7],
        ['No', 6],
      ],
      'decision',
    ),
  ];
  const layout = layoutFlow({ first: 8, steps });
  assert.deepEqual(
    layout.cards.map((c) => c.step.id),
    [8, 7, 4, 6],
  );
  assert.equal(layout.nodes.get(6).incoming.length, 2);
  assert.equal(layout.wires.length, 4);
  assert.ok(layout.wires.every((w) => !w.back));
  assert.deepEqual(
    layout.wires.filter((w) => w.from === 8).map((w) => w.text),
    ['Yes', 'No'],
  );
});

test('A loop has a visible return path, distinct alternatives and no duplicate cards', () => {
  const steps = [
    step(
      1,
      1,
      'items',
      [
        ['Yes', 2],
        ['No', 3],
      ],
      'loop',
    ),
    step(2, 3, 'update', [['Next', 1]]),
    step(3, 4, 'return', [], 'return'),
  ];
  const { cards, wires, nodes } = layoutFlow({ first: 1, steps });
  assert.equal(cards.length, 3);
  assert.equal(wires.filter((w) => w.back).length, 1);
  assert.equal(wires.find((w) => w.back).text, 'Repeat');
  assert.ok(Math.abs(nodes.get(2).x - nodes.get(3).x) >= 278);
  assert.ok(wires.every((w) => !w.path.includes('NaN')));
});

test('Keeps both outcomes for a shared target and handles a self loop or a missing body', () => {
  const cycle = step(3, 4, 'loop', [['Next', 3]], 'loop');
  assert.equal(layoutFlow({ first: 3, steps: [cycle] }).wires[0].back, true);
  const choice = step(
    2,
    1,
    'ready',
    [
      ['Yes', 5],
      ['No', 5],
    ],
    'decision',
  );
  const { wires } = layoutFlow({ first: 2, steps: [choice, step(5, 3, 'finish')] });
  assert.equal(wires.length, 1);
  assert.equal(wires[0].text, 'Yes / No');
  assert.deepEqual(layoutFlow({ first: null, steps: [] }).cards, []);
});

test('Search keeps duplicate source sites and supports spaced identifiers or exact line numbers', () => {
  const steps = [step(0, 4, 'order.ShipLater'), step(1, 4, 'store.Write'), step(2, 41, 'store.Write')];
  assert.deepEqual(matches(steps, 'ship later'), [steps[0]]);
  assert.deepEqual(matches(steps, 'L4'), steps.slice(0, 2));
  assert.deepEqual(matches(steps, 'store_write'), steps.slice(1));
  assert.deepEqual(matches(steps, ''), []);
});

test('Parallel decisions keep each label under its own source and give overlapping turns separate lanes', () => {
  const fork = (id, a, b) =>
    step(
      id,
      id,
      'alternative',
      [
        ['Yes', a],
        ['No', b],
      ],
      'decision',
    );
  const graph = layoutFlow({
    first: 1,
    steps: [
      fork(1, 2, 3),
      fork(2, 4, 5),
      fork(3, 6, 7),
      step(4, 4, 'exit', [], 'throw'),
      step(5, 5, 'save', [['Next', 8]]),
      step(6, 6, 'exit', [], 'return'),
      step(7, 7, 'send', [['Next', 8]]),
      step(8, 8, 'done', [], 'return'),
    ],
  });
  const labels = graph.wires.filter((w) => w.text);
  const turns = [];
  for (const w of labels) {
    const source = graph.nodes.get(w.from);
    assert.ok(Math.abs(w.x - source.x - 139) <= 139 - w.labelWidth / 2);
    assert.equal(w.failure, w.to === 4);
    assert.ok(
      labels.every((v) => v === w || v.y !== w.y || Math.abs(w.x - v.x) > (w.labelWidth + v.labelWidth) / 2),
    );
    const turn = w.path.match(/V([\d.]+) H([\d.]+)/);
    if (turn)
      turns.push({
        y: Number(turn[1]),
        lo: Math.min(w.x, Number(turn[2])),
        hi: Math.max(w.x, Number(turn[2])),
      });
  }
  assert.equal(labels.length, 6);
  for (const t of turns) assert.ok(turns.every((u) => t === u || t.y !== u.y || t.hi < u.lo || u.hi < t.lo));
  const joins = graph.wires.filter((w) => w.to === 8);
  assert.notEqual(joins[0].path.split(' H').at(-1), joins[1].path.split(' H').at(-1));
});

test('Parallel long detours use separate return tracks, including a loop', () => {
  const layout = layoutFlow({
    first: 1,
    steps: [
      step(
        1,
        1,
        'choose',
        [
          ['Yes', 2],
          ['No', 5],
        ],
        'decision',
      ),
      step(
        2,
        2,
        'choose',
        [
          ['Yes', 3],
          ['No', 5],
        ],
        'decision',
      ),
      step(3, 3, 'work', [['Next', 4]]),
      step(
        4,
        4,
        'again',
        [
          ['Yes', 1],
          ['No', 5],
        ],
        'loop',
      ),
      step(5, 5, 'finish', [], 'return'),
    ],
  });
  const detours = layout.wires.filter((w) => w.path.split(' H').length === 3);
  assert.equal(detours.length, 3);
  assert.equal(new Set(detours.map((w) => w.path.split(' H')[1].split(' ')[0])).size, 3);
  assert.equal(layout.nodes.get(5).incoming.length, 3);
});

test('Wide switch captions have their own space above the matching destination', () => {
  const targets = Array.from({ length: 12 }, (_, i) => step(i + 1, i + 1, 'done', [], 'return'));
  const layout = layoutFlow({
    first: 0,
    steps: [
      step(
        0,
        0,
        'select',
        targets.map((t) => ['case ' + t.id, t.id]),
        'switch',
      ),
      ...targets,
    ],
  });
  for (const wire of layout.wires) {
    const end = layout.nodes.get(wire.to);
    assert.equal(wire.labelWidth, 120);
    assert.equal(wire.x, end.x + 139);
    assert.ok(wire.y < end.y);
  }
});
