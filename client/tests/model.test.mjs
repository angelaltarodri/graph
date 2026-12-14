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
