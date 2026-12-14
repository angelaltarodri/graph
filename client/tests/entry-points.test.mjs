import test from 'node:test';
import assert from 'node:assert/strict';
import { indexEntryPoints } from '../src/features/navigation/entry-points.ts';

const method = (id, detail, name, endpoint) => ({ kind: 'method', id, detail, name, endpoint, parent: detail });
const edge = (from, to, kind = 'calls') => ({ from, to, kind, line: 1 });
const decoy = method('x', 'GraphAnalyzer', 'Analyze');
const service = method('z', 'Calendar', 'Reserve');

test('An endpoint wins over an unrelated symbol that happens to match the host analyzer', () => {
  for (const name of ['Schedule', 'Exports']) {
    const api = method('a', name + 'Controller', 'Start', 'POST /start');
    for (const nodes of [[decoy, api, service], [service, api, decoy]]) {
      const view = indexEntryPoints(nodes, [edge('x', 'z'), edge('a', 'z')]);
      assert.equal(view.first.id, 'a');
      assert.equal(view.groups[0].title, name);
      assert.equal(view.byHandler.size, 0);
    }
  }
});

test('Route groups keep source files distinct and exclude ambiguous dispatch from reverse lookup', () => {
  const routes = ['server/features/Api/A.cs', 'server/features/Tools/A.cs'].map((path, i) => ({
    ...method('api' + i, 'Minimal API', '/run', 'POST /run'),
    path,
    parent: path,
  }));
  const view = indexEntryPoints(routes, [edge('api0', 'z', 'candidate'), edge('api1', 'y', 'dispatch')]);
  assert.equal(view.first.id, 'api1');
  assert.deepEqual(view.groups.map((g) => g.title), ['Api/A.cs', 'Tools/A.cs']);
  assert.deepEqual([...view.byHandler], [['y', 'api1']]);
});

test('A library starts on a caller and a data-only project falls back to structure', () => {
  assert.equal(indexEntryPoints([decoy, service], [edge('z', 'x')]).first, service);
  assert.equal(indexEntryPoints([{ kind: 'project', id: 'lib' }], []).first, undefined);
});
