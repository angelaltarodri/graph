import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { check } from './check-docs.mjs';

test('Rejects broken links, work cycles, missing items and inconsistent closures', () => {
  const dir = mkdtempSync(join(tmpdir(), 'graph-check-docs-'));
  try {
    const write = (name, text) => writeFileSync(join(dir, name), text);
    const item = (id, status, deps, body = '') =>
      write(
        'docs/work/' + id + '.md',
        '---\n' + JSON.stringify({ id, status, delivery: 'none', depends_on: deps }) + '\n---\n' + body,
      );
    mkdirSync(join(dir, 'docs/work'), { recursive: true });
    write('AGENTS.md', '[entry](README.md)');
    write('README.md', '[work](docs/work/GRAPH-001.md)');
    item('GRAPH-001', 'active', []);
    assert.deepEqual(check(dir), []);
    write('README.md', '[broken](missing.md)');
    item('GRAPH-001', 'done', ['GRAPH-002', 'GRAPH-003'], '- [ ] Pending');
    item('GRAPH-002', 'active', ['GRAPH-001']);
    const issues = check(dir);
    for (const pattern of ['broken', 'cycle', 'missing item', 'open acceptance', 'incomplete dependency'])
      assert.ok(issues.some((v) => v.includes(pattern)));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
