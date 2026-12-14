import test from 'node:test';
import { strict as assert } from 'node:assert';
import { status, compare, layout, edgesFor } from '../src/model.ts';

const vertices = ['a', 'b', 'c', 'd'].map((id) => ({ id, kind: 'method', name: id, hash: id }));
const v = vertices[0];
const edge = (from, to, kind = 'calls') => ({ from, to, kind, line: 1 });
const run = (fingerprint, ...outcomes) => ({
  fingerprint,
  results: outcomes.map((outcome) => ({ nodeId: 'a', outcome })),
});
const state = (...runs) => status(v, { fingerprint: 'now', runs });

test('Unlinked and stale evidence never turns a test green', () => {
  assert.equal(state(run('before', 'passed')), 'stale');
  assert.equal(state(run(null, 'passed')), 'unknown');
  assert.equal(state(), 'pending');
});
test('A failing case outweighs passes in the same run', () => {
  assert.equal(state(run('now', 'passed', 'failed')), 'failed');
  assert.equal(state(run('now', 'skipped', 'passed')), 'skipped');
  assert.equal(state(run('before', 'failed'), run('now', 'passed')), 'passed');
});
test('Compares added, removed and rewired items, ignoring line shifts', () => {
  const before = { nodes: vertices.slice(0, 3), links: [edge('a', 'b'), edge('b', 'a')] };
  const after = {
    nodes: [v, vertices[1], vertices[3]],
    links: [edge('a', 'd'), { ...edge('b', 'a'), line: 100 }],
  };
  assert.deepEqual(Object.fromEntries(compare(before, after)), { a: 'modified', c: 'removed', d: 'added' });
});
test('A cycle remains navigable and test edges can be hidden', () => {
  const links = [edge('a', 'b'), edge('b', 'a'), edge('d', 'a', 'tests'), edge('b', 'c')];
  const visible = edgesFor({ links }, 'calls', false);
  assert.equal(visible.length, 3);
  assert.equal(layout(vertices, visible, v, false).cards.length, 2);
  assert.equal(new Set(layout(vertices, links, v, true).cards.map((c) => c.v.id)).size, 3);
});

test('Wide methods keep one lane per level, expose every distinct target and keep cards separated', () => {
  const targets = Array.from({ length: 35 }, (_, i) => ({
    id: 'to' + i,
    name: 'Read' + i,
    detail: 'Orders',
    kind: 'method',
  }));
  const grand = targets.map((item, i) => ({ ...item, id: 'nested' + i }));
  const nodes = [v, ...targets, ...grand];
  const links = [
    ...targets.flatMap((item, i) => [edge('a', item.id), edge(item.id, grand[i].id)]),
    edge('a', 'to0'),
  ];
  const compact = layout(nodes, links, v, false);
  assert.equal(compact.cards.find((c) => c.v === v).extra, 31);
  const all = layout(nodes, links, v, true);
  assert.equal(all.cards.length, nodes.length);
  assert.equal(all.wires.length, 70);
  assert.ok(all.width <= 1410);
  for (const a of all.cards)
    for (const b of all.cards)
      if (a !== b) assert.ok(Math.abs(a.x - b.x) >= 264 || Math.abs(a.y - b.y) >= 94);
});

test('Handlers have readable names and inferred dispatch stays separate from direct calls', async () => {
  const { context, label } = await import('../src/model.ts');
  const handler = { id: 'h', kind: 'method', detail: 'SubmitOrderHandler', name: 'Handle' };
  assert.equal(label(handler), 'Submit order');
  assert.equal(context(handler), 'SubmitOrderHandler.Handle');
  const links = [edge('a', 'h', 'dispatch'), edge('a', 'c', 'candidate'), edge('d', 'h', 'tests')];
  assert.deepEqual(edgesFor({ links }, 'calls', false), links.slice(0, 2));
  assert.equal(edgesFor({ links }, 'dependencies', true).length, 0);
});

test('Wheel gestures preserve trackpad axes and shift scroll, with zoom only on a modifier', async () => {
  const { wheelMotion } = await import('../src/model.ts');
  assert.deepEqual(wheelMotion(3, 8, 0, 750, false, false), { scale: 1, x: 3, y: 8 });
  assert.deepEqual(wheelMotion(0, 2, 1, 750, true, false), { scale: 1, x: 32, y: 0 });
  assert.deepEqual(wheelMotion(100, 0, 0, 750, true, false), { scale: 1, x: 100, y: 0 });
  assert.deepEqual(wheelMotion(0, -1, 2, 750, false, false), { scale: 1, x: 0, y: -750 });
  assert.ok(wheelMotion(0, -80, 0, 750, false, true).scale > 1);
});
