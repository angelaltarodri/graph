import { test } from 'node:test';
import assert from 'node:assert/strict';
import { project, reachable } from '../src/lineage-model.ts';

const edge = (from, to, kind = 'calls') => ({ from, to, kind, line: 2 });
const edges = [
  edge('api', 'handler', 'dispatch'),
  edge('handler', 'helper'),
  edge('helper', 'handler'),
  edge('api', 'ambiguous', 'candidate'),
  edge('check', 'handler', 'tests'),
];
const start = { id: 'api' };
const access = (owner, table, kind, condition) => ({ owner, table, kind, condition, line: 3 });
const data = {
  tables: [{ id: 'items' }, { id: 'extras' }],
  keys: [
    { child: 'extras', parent: 'items' },
    { child: 'other', parent: 'items' },
  ],
  accesses: [
    access('handler', 'items', 'insert'),
    access('handler', 'items', 'read'),
    access('helper', 'extras', 'related', 'enabled'),
    access('helper', 'extras', 'related', 'fallback'),
    access('ambiguous', 'other', 'delete'),
    access('check', 'items', 'update'),
  ],
  saves: [
    { owner: 'handler', line: 7 },
    { owner: 'handler', line: 12 },
  ],
};

test('Keeps the two conditional paths and save sites without inventing foreign keys', () => {
  const scope = project(data, edges, start);
  assert.equal(scope.writes.length, 2);
  assert.equal(scope.reads.length, 1);
  assert.deepEqual(scope.keys, [data.keys[0]]);
  assert.deepEqual(
    scope.writes[1].items.map((x) => x.condition),
    ['enabled', 'fallback'],
  );
  assert.equal(scope.writes[1].conditional, true);
  assert.equal(scope.saves.length, 2);
  assert.deepEqual(scope.routes.get('helper'), edges.slice(0, 2));
  assert.equal(project(data, edges, start, undefined, false).all.length, 0);
});

test('Shows direct readers, writers and related tables separately with optional test methods', () => {
  const nodes = new Map([['check', { kind: 'test' }]]);
  const view = project(data, edges, start, data.tables[0], true, nodes);
  assert.deepEqual(
    view.writes.map((g) => g.id),
    ['handler'],
  );
  assert.deepEqual(
    view.reads.map((g) => g.id),
    ['handler'],
  );
  assert.equal(view.keys.length, 2);
  assert.equal(project(data, edges, start, data.tables[0]).writes.length, 2);
});

test('Bounds recursive call paths, ignores speculative dispatch, and does not follow test links', () => {
  const chain = edges.concat([edge('helper', 'a'), edge('a', 'b'), edge('b', 'c')]);
  assert.deepEqual([...reachable('api', chain, true).keys()], ['api', 'handler', 'helper', 'a', 'b']);
  assert.deepEqual([...reachable('check', chain, true).keys()], ['check']);
});
