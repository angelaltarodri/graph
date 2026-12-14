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
