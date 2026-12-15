import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  key,
  references,
  readView,
  link,
  locationKey,
  ViewHistory,
} from '../src/features/navigation/view-link.ts';
import { classify, searchResults } from '../src/features/navigation/purpose.ts';
import { operation } from '../src/features/business-flow/operation.ts';
import { businessFlow } from '../src/features/business-flow/business-model.ts';

const view = { space: 'a', repo: 'b', page: 'map', mode: 'business', rev: 'b:release/2.0' };

test('Module navigation retains project, source evidence, neighbor and filters', () => {
  const state = {
    ...view,
    mode: 'modules',
    unit: key('Web.csproj'),
    module: key('Group'),
    query: 'feature',
    filter: 'book',
    access: key('node'),
    peer: key('dependency'),
  };
  assert.deepEqual(readView(link(state)), state);
  for (const name of ['module', 'unit', 'access', 'peer'])
    assert.notEqual(locationKey(state), locationKey({ ...state, [name]: undefined }));
});

test('Bookmarks round-trip public view fields and exclude unlisted state', () => {
  const state = {
    ...view,
    base: 's:' + '0'.repeat(64),
    focus: key('App#Read(string)'),
    selection: key('Test#Read'),
    level: 'overview',
    step: -39,
    groups: '-39,12',
    signature: 'a-b',
    match: 0,
    related: true,
    search: 'C# + price <> € & café',
    zoom: 0.85,
    x: 88.5,
    y: 0,
  };
  const hash = link({ ...state, note: 'confidential', path: '/private/root', textarea: 'unsaved' });
  assert.deepEqual(readView(hash), state);
  assert.doesNotMatch(hash, /confidential|private|unsaved|Read/);
  assert.notEqual(key('App#Read(int)'), state.focus);
  assert.equal(references([{ id: 'x' }, { id: 'x' }]).get(key('x')), undefined);
  assert.equal(readView(link({ ...state, rev: 'refs/heads/example' })), undefined);
  assert.equal(readView(link({ ...state, mode: 'arbitrary' })), undefined);
  assert.equal(readView(link({ ...state, zoom: -1 })).zoom, undefined);
  assert.equal(locationKey(state), locationKey({ ...state, x: 1000, zoom: 2, search: 'q', step: 4 }));
  for (const change of [
    { page: 'diff' },
    { mode: 'calls' },
    { table: 'T' },
    { level: 'detailed' },
    { source: 'foo', line: 10 },
    { rev: 'local' },
  ])
    assert.notEqual(locationKey(state), locationKey({ ...state, ...change }));
});

test('Before leaving, preserve the latest camera even when a write is pending', (t) => {
  const entries = [''];
  const write = (hash) => {
    location.hash = hash;
    entries[entries.length - 1] = hash;
  };
  globalThis.window = globalThis;
  globalThis.location = { hash: '' };
  globalThis.history = {
    pushState: (_a, _b, h) => {
      entries.push('');
      write(h);
    },
    replaceState: (_a, _b, h) => write(h),
  };
  t.after(() => {
    delete globalThis.window;
    delete globalThis.location;
    delete globalThis.history;
  });
  const nav = new ViewHistory();
  nav.update(view);
  nav.update({ ...view, x: 127 });
  nav.update({ ...view, mode: 'flow' });
  nav.cancel();
  assert.deepEqual(entries.map(readView), [
    { ...view, x: 127 },
    { ...view, mode: 'flow' },
  ]);
});

test('Endpoint and application results precede test helpers with the same name', () => {
  const nodes = [
    { id: 'helper', parent: 'suite', kind: 'method', path: 'Fixture.cs' },
    { id: 'spec', parent: 'suite', kind: 'test', path: 'Fixture.cs' },
    { id: 'checks#f', kind: 'method', path: 'Arrange.cs' },
    { id: 'store', kind: 'method', path: 'Infrastructure/Save.cs' },
    { id: 'use', kind: 'method', path: 'Logic.cs' },
    { id: 'entry', kind: 'method', endpoint: 'POST /', path: 'Routes.cs' },
    { id: 'directory', kind: 'folder', path: 'Other' },
  ];
  const roles = classify(nodes, [{ kind: 'depends', from: 'checks', to: 'pkg:Microsoft.NET.Test.Sdk@1' }]);
  assert.deepEqual(
    nodes.map((n) => roles.get(n.id)),
    ['helper', 'test', 'helper', 'infrastructure', 'application', 'endpoint', 'unknown'],
  );
  assert.deepEqual(
    searchResults(nodes, roles, (n) => n.kind === 'method').map((n) => n.id),
    ['entry', 'store', 'use', 'helper', 'checks#f'],
  );
});

const step = (id, branches = [], more = {}) => ({
  id,
  kind: 'action',
  line: id + 1,
  end: id + 1,
  calls: [],
  branches: branches.map((to) => ({ to, label: 'Next' })),
  label: 'Act',
  source: '',
  ...more,
});
const flow = (owner, ...steps) => ({ owner, steps, first: steps[0].id, warnings: [] });
const nodes = new Map([['job', { name: 'Run', detail: 'Service' }]]);
const call = { kind: 'implementation', target: 'job', line: 1, primary: true };
test('Delegation retains caller order, callback uncertainty and separate source identities', async () => {
  const root = flow('api', step(0, [1], { calls: [call] }), step(1, [], { kind: 'return' }));
  const callback = flow('job', step(0, [], { kind: 'exit' }));
  const job = flow('job', step(0, [1], { callback }), step(1, [], { kind: 'return' }));
  const graph = await operation(
    root,
    true,
    async () => job,
    nodes,
    (n) => n.name,
  );
  const [delegate, supply, nested, resume, last] = graph.steps;
  assert.equal(new Set(graph.steps.map((s) => s.id)).size, 5);
  assert.equal(supply.owner, 'job');
  assert.equal(delegate.branches[0].to, supply.id);
  assert.deepEqual(supply.branches, [
    { label: 'If invoked', to: nested.id },
    { label: 'Caller path', to: resume.id },
  ]);
  assert.deepEqual(nested.branches, []);
  assert.deepEqual(resume.branches, [{ label: 'Resume', to: last.id }]);
  const story = businessFlow(graph);
  assert.equal(story.visible.size, 5);
  assert.equal(root.steps[0].kind, 'action');
});

test('Ambiguous and secondary calls stay in details without guessing a target', async () => {
  for (const calls of [
    [{ ...call, primary: false }],
    [{ ...call, kind: 'possibleImplementation' }],
    [{ ...call, kind: 'candidate' }],
    [call, call],
  ]) {
    const root = flow('api', step(0, [], { calls }));
    let requested = false;
    const graph = await operation(
      root,
      true,
      async () => {
        requested = true;
      },
      nodes,
      (n) => n.name,
    );
    assert.equal(requested, false);
    assert.deepEqual(graph.steps[0].calls, calls);
  }
});
