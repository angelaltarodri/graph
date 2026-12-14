import type { Scenario } from './scenario';

// By default keep values off the address bar, server and source tree. Records are
// immutable so that revisiting a link cannot silently pick up a later edit.
const store = 'graph.scenarios.v1';
type Saved = { id: string; scope: string; values: [string, string][] };
export function saveScenario(storage: Storage, scope: string, scenario: Scenario) {
  const saved: Saved[] = JSON.parse(storage.getItem(store) ?? '[]');
  if (!scenario.values.size) return 'new';
  const item = { id: crypto.randomUUID(), scope, values: [...scenario.values] };
  storage.setItem(store, JSON.stringify([...saved.slice(-119), item]));
  return item.id;
}
// An explicit opt-in exports sample values in an unencrypted URL fragment.
// Indices only have meaning for this exact scope and ordered set of fields.
export function sampleLink(scope: string, scenario: Scenario) {
  const fields = [...scenario.fields.keys()];
  return (
    'sample.' +
    scope +
    '.' +
    [...scenario.values].map(([k, v]) => fields.indexOf(k) + '~' + encodeURIComponent(v)).join(',')
  );
}
export function applySample(scope: string, id: string, scenario: Scenario) {
  const prefix = 'sample.' + scope + '.';
  if (!id.startsWith(prefix) || id.length > 12000) return false;
  const fields = [...scenario.fields.keys()];
  const values = new Map<string, string>();
  try {
    for (const pair of id.slice(prefix.length).split(',')) {
      const match = /^(\d+)~(.+)$/.exec(pair);
      if (!match) return false;
      const name = fields[Number(match[1])],
        raw = decodeURIComponent(match[2]);
      if (!name || values.has(name) || raw.length > 161) return false;
      values.set(name, raw);
    }
  } catch {
    return false;
  }
  scenario.values = values;
  scenario.run();
  return true;
}
export function restoreScenario(storage: Storage, scope: string, id: string, scenario: Scenario) {
  const saved: Saved[] = JSON.parse(storage.getItem(store) ?? '[]');
  const row = saved.find((r) => r.id === id && r.scope === scope);
  if (
    !row ||
    !row.values.every(([k, v]) => scenario.fields.has(k) && typeof v === 'string' && v.length <= 161)
  )
    return false;
  scenario.values = new Map(row.values);
  scenario.run();
  return true;
}
export function forgetScenarios(storage: Storage, scope: string) {
  const saved: Saved[] = JSON.parse(storage.getItem(store) ?? '[]');
  storage.setItem(store, JSON.stringify(saved.filter((s) => s.scope !== scope)));
}
