import { test } from 'node:test';
import assert from 'node:assert/strict';
import { operation } from '../src/features/business-flow/operation.ts';
import { businessFlow } from '../src/features/business-flow/business-model.ts';
import { Scenario } from '../src/features/scenario/scenario.ts';
import { layoutFlow } from '../src/features/control-flow/flow-model.ts';

const step = (id, kind, targets, extra = {}) => ({
  id,
  kind,
  source: 'source ' + id,
  line: id,
  end: id,
  label: kind,
  calls: [],
  branches: targets.map((to, i) => ({ to, label: targets.length === 1 ? 'Next' : i ? 'No' : 'Yes' })),
  ...extra,
});
const call = { kind: 'calls', target: 'policy', primary: true, validationCandidate: true };
const check = (id, to, field) => step(id, 'action', [to], { calls: [call], forwarded: [field] });
const root = {
  owner: 'job',
  first: 1,
  warnings: [],
  steps: [check(1, 2, 'a'), check(2, 3, 'b'), step(3, 'return', [])],
};
const policy = {
  owner: 'policy',
  parameters: ['blocked'],
  first: 10,
  warnings: [],
  steps: [
    step(10, 'decision', [11, 12], {
      rule: { test: { op: 'input', type: 'boolean', value: 'blocked' }, sources: [] },
    }),
    step(11, 'throw', []),
    step(12, 'exit', []),
  ],
};
const nodes = new Map([
  ['policy', { name: 'Validate' }],
  ['job', { name: 'Execute' }],
]);
const label = (n) => n.name;

test('Each repeated validation retains its caller, reject site, scenario and source', async () => {
  let reads = 0;
  const op = await operation(
    root,
    false,
    async () => {
      reads++;
      return policy;
    },
    nodes,
    label,
  );
  assert.equal(reads, 1);
  assert.equal(op.steps.length, 9);
  const map = businessFlow(op);
  assert.equal(map.visible.size, 9);
  assert.equal(map.flow.steps.length, 5);
  const first = map.flow.steps[0];
  assert.equal(first.branches[0].to, 2);
  const failure = map.flow.steps.find((s) => s.id === first.branches[1].to);
  assert.equal(failure.owner, 'policy');
  assert.equal(failure.localId, 11);
  assert.equal(failure.validator, 1);
  assert.equal(failure.branches.length, 0);
  assert.equal(layoutFlow(map.flow).nodes.size, 5);
  const expanded = businessFlow(op, undefined, new Set([1]));
  assert.equal(expanded.flow.steps.length, 7);
  assert.equal(expanded.flow.steps.find((s) => s.kind === 'resume').branches[0].to, 2);
  assert.equal(expanded.flow.steps.find((s) => s.kind === 'resume').owner, 'policy');
  const trial = new Scenario(op);
  trial.values.set('root/input/a', 'true');
  trial.run();
  assert.equal(trial.status(2), 'Excluded');
  assert.equal(trial.status(3), 'Excluded');
  assert.equal(trial.status(failure.id), 'Possible');
  const detailed = await operation(
    root,
    false,
    async () => assert.fail('Unexpected delegation'),
    nodes,
    label,
    true,
  );
  assert.equal(detailed.steps.length, 3);
});

test('The endpoint can reach guards in a handler without sharing mediator input names', async () => {
  const api = {
    owner: 'api',
    first: 1,
    warnings: [],
    steps: [
      step(1, 'action', [2], { calls: [{ kind: 'dispatch', target: 'job', primary: true }] }),
      step(2, 'return', []),
    ],
  };
  const op = await operation(api, true, async (id) => (id === 'job' ? root : policy), nodes, label);
  const calls = op.steps.filter((s) => s.validation);
  assert.equal(calls.length, 2);
  assert.ok(calls.every((s) => s.owner === 'job'));
  assert.ok([...new Scenario(op).fields.keys()].every((id) => !id.startsWith('root/')));
  assert.equal(businessFlow(op).visible.size, op.steps.length);
});

test('Never derive rejection paths from a name, ambiguous target, missing body or unsupported flow', async () => {
  for (const body of [
    undefined,
    { ...policy, first: null },
    { ...policy, steps: [step(10, 'exit', [])] },
    { ...policy, steps: [...policy.steps, step(14, 'unknown', [])] },
  ]) {
    const op = await operation(root, false, async () => body, nodes, label);
    assert.deepEqual(
      op.steps.map((s) => s.kind),
      ['action', 'action', 'return'],
    );
  }
  const ambiguous = structuredClone(root);
  for (const s of ambiguous.steps.slice(0, 2)) s.calls.push({ ...call, kind: 'possibleImplementation' });
  const op = await operation(ambiguous, false, async () => assert.fail('Ambiguous'), nodes, label);
  assert.equal(op.steps.length, 3);
});

test('A stored write in a helper stays visible on both visits and never moves to the caller', async () => {
  const body = {
    ...policy,
    steps: [...policy.steps.slice(0, 2), step(12, 'action', [13]), step(13, 'exit', [])],
  };
  const op = await operation(root, false, async () => body, nodes, label);
  const story = businessFlow(op, { tables: [], accesses: [], saves: [{ owner: 'policy', line: 12 }] });
  const saves = story.flow.steps.filter((s) => s.kind === 'save');
  assert.equal(saves.length, 2);
  assert.ok(saves.every((s) => s.owner === 'policy'));
});

test('Keep conditional value branches visible and fold only a matching field extraction', () => {
  const source = {
    owner: 'method',
    first: 1,
    warnings: [],
    steps: [
      step(1, 'action', [2], { hint: { role: 'invoke', subject: 'zone', title: 'Resolve zone' } }),
      step(2, 'action', [3], { hint: { role: 'extract', subject: 'zone', title: 'Use key from zone' } }),
      step(3, 'decision', [4, 5], { hint: { role: 'choice', subject: 'key', title: 'Key provided?' } }),
      step(4, 'return', []),
      step(5, 'throw', []),
    ],
  };
  const story = businessFlow(source);
  assert.equal(story.visible.get(2), 1);
  assert.equal(story.flow.steps[0].label, 'Resolve zone');
  assert.equal(story.flow.steps[1].branches.length, 2);
  assert.equal(businessFlow(source, undefined, new Set([1])).visible.get(2), 2);
  source.steps[1].hint.subject = 'other';
  assert.equal(businessFlow(source).visible.get(2), 2);
});

test('Consecutive guards keep the continuation aligned even when their rejection counts differ', () => {
  const source = flowOfChecks();
  const { nodes } = layoutFlow(source);
  assert.equal(nodes.get(1).x, nodes.get(2).x);
  assert.equal(nodes.get(2).x, nodes.get(3).x);

  function flowOfChecks() {
    return {
      owner: 'area',
      first: 1,
      warnings: [],
      steps: [
        step(1, 'validation', [2, 4]),
        step(2, 'validation', [3, 5, 6]),
        step(3, 'return', []),
        step(4, 'throw', []),
        step(5, 'throw', []),
        step(6, 'throw', []),
      ],
    };
  }
});
