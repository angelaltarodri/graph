import { test } from 'node:test';
import assert from 'node:assert/strict';
import { businessFlow, relatedTests } from '../src/features/business-flow/business-model.ts';

const step = (id, kind, targets = [], hint) => ({
  id,
  kind,
  line: id,
  end: id,
  label: 'site ' + id,
  source: 'statement ' + id,
  calls: [],
  hint,
  branches: targets.map((to, i) => ({ to, label: targets.length === 1 ? 'Next' : i ? 'No' : 'Yes' })),
});
const flow = (first, ...steps) => ({ owner: 'owner', steps, first, warnings: [] });
const lineage = (accesses = [], saves = []) => ({ tables: [{ id: 't', name: 'events' }], accesses, saves });

test('Keeps query captions, expressions and loop exits in both business views', () => {
  const source = flow(
    1,
    step(1, 'action', [2], { role: 'lookup', subject: 'owner', title: 'Find matching owner' }),
    step(2, 'decision', [3, 4], { role: 'condition', subject: 'owner', title: 'Owner not found?' }),
    step(3, 'throw'),
    step(4, 'action', [5], { role: 'query', subject: 'peers', title: 'Load peers' }),
    step(5, 'loop', [6, 7], { role: 'iterate', subject: 'peers', title: 'Any peers left to process?' }),
    step(6, 'action', [5]),
    step(7, 'return', [], { role: 'return', subject: 'peers', title: 'Return the number of peers' }),
  );
  source.steps[0].source = 'owner = records.FirstOrDefault()';
  const db = lineage([{ owner: 'owner', table: 't', line: 1, kind: 'read' }]);
  for (const detailed of [false, true]) {
    const story = businessFlow(source, db, new Set(), detailed);
    const card = (id) => story.flow.steps.find((s) => s.id === id);
    assert.equal(card(1).label, 'Find matching owner');
    assert.equal(card(1).source, source.steps[0].source);
    assert.equal(story.blocks.get(1).effects.length, 1);
    assert.match(card(2).label, /Owner not found\?/);
    assert.equal(card(4).label, 'Load peers');
    assert.equal(card(5).label, 'Any peers left to process?');
    assert.deepEqual(card(5).branches, source.steps[4].branches);
    assert.equal(card(6).branches[0].to, 5);
    assert.equal(card(7).label, 'Return the number of peers');
  }
});

for (const subject of ['payment method', 'permit']) {
  test('Preserves the optional ' + subject + ' branch and every rejection on expansion', () => {
    const source = flow(
      9,
      step(1, 'return'),
      step(7, 'throw'),
      step(8, 'exceptionCall'),
      step(9, 'decision', [5, 1]),
      step(5, 'decision', [7, 2]),
      step(2, 'decision', [4, 8]),
      step(4, 'action', [1], { role: 'create', subject, title: 'Assign ' + subject }),
    );
    const db = lineage([{ owner: 'owner', table: 't', line: 4, kind: 'related' }]);
    const story = businessFlow(source, db);
    assert.equal(story.flow.steps.length, 3);
    assert.deepEqual(story.flow.steps[0].branches, source.steps[3].branches);
    assert.equal(story.visible.size, 7);
    assert.equal(story.visible.get(8), 5);
    assert.equal(story.blocks.get(5).failures.length, 2);
    assert.equal(story.blocks.get(5).effects[0].table, 'events');
    assert.equal(story.blocks.get(5).title, 'Validate and assign ' + subject);
    const expanded = businessFlow(source, db, new Set([5]));
    assert.equal(expanded.flow.steps.length, 7);
    for (const s of source.steps) {
      const original = expanded.flow.steps.find((x) => x.id === s.id);
      assert.deepEqual(original.branches, s.branches);
      assert.equal(original.line, s.line);
    }
    source.steps[1].kind = 'return';
    const after = businessFlow(source, db);
    assert.equal(after.visible.get(7), 7);
    assert.equal(after.flow.steps.find((s) => s.id === 5).kind, 'decision');
  });
}
test('Leaves joins, loops, unsupported paths and multiple possible dispatches intact', () => {
  const source = flow(
    0,
    step(0, 'loop', [1, 5]),
    step(1, 'decision', [2, 3]),
    step(2, 'decision', [6, 3]),
    step(6, 'throw'),
    step(3, 'action', [0], { role: 'prepare', subject: 'data', title: 'Prepare data' }),
    step(5, 'unknown'),
  );
  source.steps[4].calls = [
    { kind: 'candidate', target: 'A' },
    { kind: 'candidate', target: 'B' },
  ];
  const story = businessFlow(source);
  const join = story.flow.steps.find((s) => s.id === 3);
  assert.equal(join.calls.length, 2);
  assert.equal(join.branches[0].to, 0);
  assert.equal(story.visible.get(3), 3);
  assert.equal(story.flow.steps.find((s) => s.id === 5).kind, 'unknown');
  assert.equal(story.flow.steps.find((s) => s.id === 2).branches[0].to, 3);
});
test('Does not turn names into effects or attribute ambiguous legacy lines to steps', () => {
  const source = flow(3, step(3, 'decision', [2, 1]), step(2, 'action', [1]), step(1, 'return'));
  Object.assign(source.steps[0], { startOffset: 0, endOffset: 10 });
  Object.assign(source.steps[1], { line: 3, end: 3, startOffset: 10, endOffset: 30, label: 'SaveChanges' });
  const evidence = { line: 3, owner: 'owner' };
  const legacy = businessFlow(source, lineage([], [evidence]));
  assert.equal(legacy.blocks.get(2).effects.length, 0);
  assert.equal(legacy.flow.steps.find((s) => s.id === 2).kind, 'action');
  const story = businessFlow(
    source,
    lineage(
      [],
      [
        { ...evidence, site: 10 },
        { ...evidence, owner: 'other', site: 5 },
      ],
    ),
  );
  assert.equal(story.blocks.get(3).effects.length, 0);
  assert.equal(story.flow.steps.find((s) => s.id === 2).kind, 'save');
});
test('Only direct test callers of the operation count, once per definition', () => {
  const n = { id: 'case', kind: 'test' };
  const edge = { from: 'case', to: 'operation', kind: 'tests' };
  const edges = [
    edge,
    edge,
    { ...edge, to: 'other', from: 'case2' },
    { ...edge, kind: 'calls', from: 'case2' },
  ];
  assert.deepEqual(
    relatedTests(
      'operation',
      edges,
      new Map([
        ['case', n],
        ['case2', { id: 'case2', kind: 'test' }],
      ]),
    ),
    [n],
  );
});
