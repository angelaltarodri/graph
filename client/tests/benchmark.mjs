// Usage: node client/tests/benchmark.mjs [absolute-repo-path] [method] [base] [target]
// All output is private by default. A fresh catalog isolates each run from the user's notes.
import { chromium } from 'playwright-core';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { spawn, execFileSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
import { performance } from 'node:perf_hooks';

const root = resolve(import.meta.dirname, '../..');
const [path = root, term = 'Analyze', base, head] = process.argv.slice(2);
const data = mkdtempSync(join(tmpdir(), 'graph-measure-'));
const port = process.env.GRAPH_TEST_PORT || '5198';
const url = 'http://127.0.0.1:' + port;
const started = new Date().toISOString();
const server = spawn('dotnet', ['bin/Debug/net9.0/Graph.Api.dll'], {
  cwd: join(root, 'server/Graph.Api'),
  env: { ...process.env, GRAPH_PORT: port, GRAPH_DATA: data },
  stdio: ['ignore', 'ignore', 'inherit'],
});
const round = (value) => Math.round(value * 10) / 10;
const timing = async (fn) => {
  const t = performance.now();
  const result = await fn();
  return [result, round(performance.now() - t)];
};
const group = (list, key) =>
  Object.fromEntries(
    [...new Set(list.map((x) => x[key]))].map((k) => [k, list.filter((x) => x[key] === k).length]),
  );
let peak = 0,
  browser,
  timer;
const api = async (route, body) => {
  const r = await fetch(url + '/api/' + route, {
    method: body ? 'POST' : 'GET',
    headers: { 'X-Graph': 'local', 'Content-Type': 'application/json' },
    body: body ? JSON.stringify(body) : undefined,
    signal: AbortSignal.timeout(180000),
  });
  if (!r.ok) throw new Error('API ' + r.status + ' ' + (await r.text()).slice(0, 300));
  return r.status === 204 ? null : r.json();
};
const sample = () => {
  try {
    const kib = Number(
      execFileSync('ps', ['-o', 'rss=', '-p', String(server.pid)], { encoding: 'utf8' }).trim(),
    );
    peak = Math.max(peak, kib * 1024);
    if (peak > 12000000000) server.kill('SIGTERM');
  } catch {}
};
try {
  for (let attempt = 0; attempt < 120; attempt++) {
    if (server.exitCode !== null) throw new Error('Graph stopped during startup');
    if (
      await api('pulse')
        .then(() => true)
        .catch(() => false)
    )
      break;
    await delay(100);
  }
  assert.equal(server.exitCode, null);
  const id =
    resolve(path) === root ? 'self' : (await api('repos', { workspace: 'self', path: resolve(path) })).id;
  const scan = (rev) => api(id + '/view?rev=' + encodeURIComponent(rev));
  timer = setInterval(sample, 200);
  sample();
  const [s, cold] = await timing(() => scan('local'));
  sample();
  clearInterval(timer);
  assert.equal(s.metrics.cached, false);
  assert.ok(s.nodes.length);
  assert.ok(!s.nodes.some((n) => /(^|\/)Migrations\/|ModelSnapshot\.cs$/i.test(n.path)));
  const result = {
    started,
    graphRevision: execFileSync('git', ['rev-parse', 'HEAD'], { cwd: root, encoding: 'utf8' }).trim(),
    revision: s.commit,
    branch: s.branch,
    fingerprint: s.fingerprint,
    profile: s.profile,
    metrics: s.metrics,
    coldMs: cold,
    peakBytes: peak,
    nodeTypes: group(s.nodes, 'kind'),
    relations: group(s.links, 'kind'),
    warningCount: s.warnings.length,
    warnings: s.warnings.slice(0, 12),
    testsWithInternalCalls: new Set(s.links.filter((l) => l.kind === 'tests').map((l) => l.from)).size,
    results: s.runs.filter((r) => r.fingerprint === s.fingerprint).map((r) => group(r.results, 'outcome')),
    warmMs: [],
    searchMs: [],
    focusMs: [],
  };
  console.error('Cold scan complete', result.metrics, 'Peak RSS', peak);
  for (let i = 0; i < 3; i++) {
    const [next, t] = await timing(() => scan('local'));
    assert.ok(next.metrics.cached && next.fingerprint === s.fingerprint);
    result.warmMs.push(t);
  }
  const target = s.nodes.find((n) => n.kind === 'method' && n.name === term);
  assert.ok(target, 'Probe method missing');
  const [source, srcMs] = await timing(() =>
    api(id + '/source?snapshot=' + s.id + '&id=' + encodeURIComponent(target.id)),
  );
  assert.ok(source.text.includes(term));
  result.sourceMs = srcMs;
  result.probe = {
    term,
    links: group(
      s.links.filter((l) => l.to === target.id),
      'kind',
    ),
  };
  if (base && head) {
    const refs = [base, head].map(
      (b) => s.revisions.find((r) => r.kind === 'branch' && r.label === b)?.value,
    );
    assert.ok(refs.every(Boolean));
    const versions = [];
    for (const rev of refs) {
      const [v, ms] = await timing(() => scan(rev));
      assert.ok(!v.nodes.some((n) => /(^|\/)Migrations\/|ModelSnapshot\.cs$/i.test(n.path)));
      versions.push({ rev, ms, hash: v.fingerprint, count: v.nodes.length });
    }
    result.branches = versions;
  }
  const chrome = process.env.CHROME_BIN || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
  browser = await chromium.launch({ executablePath: existsSync(chrome) ? chrome : undefined });
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  page.setDefaultTimeout(40000);
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (e) => {
    if (e.type() === 'error') errors.push(e.text());
  });
  await page.addInitScript((id) => localStorage.setItem('graph.repo', id), id);
  const paint = () =>
    page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const [, loadMs] = await timing(async () => {
    await page.goto(url);
    await page.locator('graph-architecture .origin').waitFor();
    await page.getByLabel('Graph view').selectOption('calls');
    await page.locator('.card.central').waitFor();
    await paint();
  });
  result.loadMs = loadMs;
  const search = page.locator('#search');
  for (let i = 0; i < 3; i++) {
    const [, searchMs] = await timing(async () => {
      await search.fill(term);
      await page.getByTitle(target.qualified+' · '+target.path,{exact:true}).first().waitFor();
      await paint();
    });
    const [, focusMs] = await timing(async () => {
      await page.getByTitle(target.qualified+' · '+target.path,{exact:true}).first().click();
      await page.waitForFunction(q=>document.querySelector('.central .body')?.title.includes(q),target.qualified);
      await paint();
    });
    result.searchMs.push(searchMs);
    result.focusMs.push(focusMs);
  }
  await page.locator('.central .body').click();
  await page.getByText('View source', { exact: true }).click();
  await page.locator('.sourcecode .hl').waitFor();
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  if (result.nodeTypes.test) {
    await page.locator('nav button').nth(1).click();
    await page.locator('.result').first().waitFor();
    assert.ok((await page.locator('.result').count()) <= 100);
  }
  if (base && head) {
    await page.getByLabel('Code version').selectOption({ label: head });
    await page.locator('header .connection').filter({ hasText: 'Live' }).waitFor();
    await page.locator('nav button').nth(2).click();
    await page.getByLabel('Base version').selectOption({ label: 'Branch · ' + base });
    await page.locator('.chips .filtered').waitFor();
    await page.locator('header .connection').filter({ hasText: 'Live' }).waitFor();
    result.comparison = await page.locator('.chips button').allTextContents();
  }
  assert.deepEqual(errors, []);
  console.log(JSON.stringify(result, null, 2));
} finally {
  clearInterval(timer);
  await browser?.close();
  if (server.exitCode === null) {
    const done = new Promise((r) => server.once('exit', r));
    server.kill('SIGTERM');
    await done;
  }
  rmSync(data, { recursive: true, force: true });
}
