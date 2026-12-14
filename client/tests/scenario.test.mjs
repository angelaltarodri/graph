import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Scenario } from '../src/features/scenario/scenario.ts';
import {
  saveScenario,
  restoreScenario,
  forgetScenarios,
  sampleLink,
  applySample,
} from '../src/features/scenario/scenario-store.ts';
import { operation } from '../src/features/business-flow/operation.ts';
import { link, readView } from '../src/features/navigation/view-link.ts';

const term = (op, ...args) => ({ op, args });
const input = (value, type = 'boolean') => ({ op: 'input', value, type });
const state = (value, type = 'boolean') => ({ op: 'state', value, type });
const literal = (op, value) => ({ op, value });
const step = (id, to, extra = {}) => ({
  id,
  kind: 'action',
  line: id,
  label: 'Act',
  calls: [],
  branches: to == null ? [] : [{ to, label: 'Next' }],
  ...extra,
});
const decision = (id, test, yes, no) =>
  step(id, null, {
    kind: 'decision',
    rule: { test, sources: [] },
    branches: [
      { label: 'Yes', to: yes },
      { label: 'No', to: no },
    ],
  });
const flow = (...steps) => ({ steps, owner: 'entry', warnings: [], first: steps[0].id });
const simple = (test) => new Scenario(flow(decision(1, test, 2, 3), step(2), step(3)));
function set(s, path, v) {
  const f = [...s.fields.values()].find((f) => f.path === path);
  assert.ok(f, path);
  s.set(f, v);
}

test('Unknown values keep alternatives and decisive operands short circuit in either order', () => {
  const s = simple(term('||', term('unknown'), input('stop')));
  set(s, 'stop', 'false');
  assert.equal(s.status(1), 'Open');
  assert.equal(s.reached.size, 3);
  set(s, 'stop', 'true');
  assert.equal(s.status(1), 'Yes');
  assert.equal(s.status(3), 'Excluded');
  assert.match(s.reason(3), /L1.+stop = true/);
  const both = simple(term('&&', state('ready'), input('paid')));
  set(both, 'paid', 'false');
  assert.equal(both.status(1), 'No');
  set(both, 'paid', 'true');
  assert.equal(both.status(1), 'Open');
  set(both, 'ready', 'true');
  assert.match(both.reason(1), /Assume ready/);
});

test('Unknown, missing, whitespace and a supplied string differ', () => {
  const s = simple(term('blank', input('addr', 'text')));
  assert.equal(s.status(1), 'Open');
  for (const raw of ['null', '=', '=   ']) {
    set(s, 'addr', raw);
    assert.equal(s.status(1), 'Yes');
  }
  set(s, 'addr', '=e');
  assert.equal(s.status(1), 'No');
  const enabled = simple(term('??', input('flag'), literal('boolean', 'true')));
  assert.equal(enabled.status(1), 'Open');
  set(enabled, 'flag', 'null');
  assert.equal(enabled.status(1), 'Yes');
  set(enabled, 'flag', 'false');
  assert.equal(enabled.status(1), 'No');
});

test('Conditional decimal limits preserve exact ordering and reject malformed input', () => {
  const a = input('fee', 'number'),
    b = input('maximum', 'number');
  const s = simple(term('&&', term('isNumber', a), term('>', a, b)));
  set(s, 'fee', 'null');
  assert.equal(s.status(1), 'No');
  set(s, 'fee', '9007199254740993.1');
  set(s, 'maximum', '9007199254740993.09');
  assert.equal(s.status(1), 'Yes');
  set(s, 'maximum', '9007199254740993.10');
  assert.equal(s.status(1), 'No');
  set(s, 'maximum', 'invalid');
  assert.equal(s.status(1), 'Open');
});

test('A join after a conditional assignment distinguishes the skipped edge from its reachable origin', () => {
  const s = new Scenario(
    flow(
      decision(1, term('!=', input('request.Option', 'presence'), term('null')), 2, 3),
      step(2, 3, { createdMember: 'model.Option' }),
      decision(3, term('==', state('model.Option', 'presence'), term('null')), 4, 5),
      step(4, 5),
      step(5),
    ),
  );
  set(s, 'model.Option', 'null');
  assert.equal(s.status(3), 'Open');
  set(s, 'request.Option', 'present');
  assert.equal(s.status(3), 'No');
  assert.equal(s.edge(1, 3), 'excluded');
  assert.equal(s.status(4), 'Excluded');
  assert.equal(s.status(5), 'Possible');
  set(s, 'request.Option', 'null');
  assert.equal(s.status(2), 'Excluded');
  assert.equal(s.status(3), 'Yes');
  assert.equal(s.status(4), 'Possible');
});

test('Same labels in different calls do not share answers. Loops remain traversable.', () => {
  const s = new Scenario(
    flow(decision(1, state('Exists()'), 2, 3), decision(2, state('Exists()'), 1, 3), step(3)),
  );
  assert.equal(s.fields.size, 2);
  set(s, 'Exists()', 'true');
  assert.equal(s.status(2), 'Open');
  assert.equal(s.reached.size, 3);
});

test('Only direct forwarding binds child inputs. Unsupported callbacks preserve the caller path.', async () => {
  const root = flow(
    decision(1, input('approved'), 2, 3),
    step(2, 3, {
      calls: [{ primary: true, target: 'service', kind: 'implementation' }],
      forwarded: ['approved'],
    }),
    step(3),
  );
  const callback = flow(decision(6, input('allowed'), 7, 8), step(7), step(8));
  const child = {
    ...flow(step(4, 5, { callback }), step(5, null, { kind: 'return' })),
    owner: 'service',
    parameters: ['allowed'],
  };
  const view = await operation(
    root,
    true,
    async () => child,
    new Map([['service', { name: 'Post' }]]),
    (n) => n.name,
  );
  const s = new Scenario(view);
  assert.equal(s.fields.size, 1);
  set(s, 'approved', 'true');
  const byLine = (n) => s.status(view.steps.find((x) => x.line === n).id);
  assert.equal(byLine(6), 'Yes');
  assert.equal(byLine(4), 'Open');
  assert.equal(byLine(3), 'Possible');
  set(s, 'approved', 'false');
  assert.equal(byLine(6), 'Excluded');
  assert.equal(byLine(3), 'Possible');
});

test('Local references are immutable and explicit samples reject the wrong projection or malformed fields', () => {
  const storage = new Map();
  storage.getItem = storage.get.bind(storage);
  storage.setItem = storage.set.bind(storage);
  const create = () => simple(term('blank', input('name', 'text')));
  const s = create(),
    fresh = create();
  set(s, 'name', '=Example #1,~%');
  const first = saveScenario(storage, 'one', s);
  const view = {
    page: 'map',
    mode: 'business',
    repo: 'r',
    space: 's',
    rev: 'local',
    scenario: first,
    panel: 'inputs',
  };
  const hash = link(view);
  assert.deepEqual(readView(hash), view);
  assert.doesNotMatch(hash, /Example/);
  const shared = sampleLink('one', s);
  set(s, 'name', 'null');
  saveScenario(storage, 'one', s);
  assert.equal(restoreScenario(storage, 'one', first, fresh), true);
  assert.equal(fresh.status(1), 'No');
  assert.equal(restoreScenario(storage, 'other', first, fresh), false);
  forgetScenarios(storage, 'one');
  assert.equal(restoreScenario(storage, 'one', first, fresh), false);
  assert.equal(applySample('two', shared, s), false);
  assert.equal(applySample('one', 'sample.one.999~x', s), false);
  assert.equal(applySample('one', readView(link({ ...view, scenario: shared })).scenario, s), true);
  assert.deepEqual([...s.values], [...fresh.values]);
});
