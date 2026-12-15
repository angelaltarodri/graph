import { DatabaseSync } from 'node:sqlite';
import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { brotliDecompressSync } from 'node:zlib';
import {
  mkdtempSync,
  mkdirSync,
  writeFileSync,
  readFileSync,
  existsSync,
  realpathSync,
  copyFileSync,
  rmSync,
  appendFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { spawn } from 'node:child_process';
import { dirname, join, resolve, sep } from 'node:path';
import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
// Read an existing, trusted Graph snapshot. Only the new temporary fixture is edited.
const [repo, fingerprint, term, flowMethod] = process.argv.slice(2);
assert.ok(
  repo && term && /^[0-9a-f]{64}$/.test(fingerprint),
  'Supply a registered repository path, full source fingerprint and unique method name.',
);
const projection = process.argv.includes('--business')
  ? await import('../src/features/business-flow/business-model.ts')
  : null;
const operations = projection ? await import('../src/features/business-flow/operation.ts') : null;
const port = process.env.GRAPH_TEST_PORT || '5199',
  url = 'http://127.0.0.1:' + port;
const catalog = new DatabaseSync(join(process.env.GRAPH_DATA || '.graph', 'graph.db'), { readOnly: true });
const entry = catalog
  .prepare(
    'SELECT snapshots.data,repos.root FROM snapshots JOIN repos ON snapshots.repo=repos.id WHERE label LIKE ? AND root=? ORDER BY snapshots.rowid DESC LIMIT 1',
  )
  .get('%' + fingerprint.slice(0, 7), resolve(repo));
catalog.close();
assert.ok(entry, 'Open this repository in Graph before running the benchmark.');
const original = JSON.parse(brotliDecompressSync(entry.data).toString('utf8'));
assert.equal(original.Fingerprint, fingerprint);
assert.equal(original.Profile.mode ?? original.Profile.Mode, 'application-tests');
const checksum = (value) => createHash('sha256').update(JSON.stringify(value)).digest('hex');
const digest = (graph) => [graph.nodes, graph.links, graph.warnings, graph.architecture].map(checksum);
const results = { started: new Date().toISOString(), fingerprint, samples: [] };
let peak = 0,
  timer;
const tmp = mkdtempSync(join(tmpdir(), 'graph-refresh-'));
const folder = join(tmp, 'sample');
let server, browser;
try {
  for (const [relative, content] of Object.entries(original.Files)) {
    const full = resolve(folder, relative);
    assert.ok(full.startsWith(folder + sep));
    mkdirSync(dirname(full), { recursive: true });
    writeFileSync(full, content, { flag: 'wx', mode: 0o600 });
    if (relative.endsWith('.csproj')) {
      const out = join(dirname(relative), 'obj', 'project.assets.json'),
        source = join(entry.root, out);
      if (
        existsSync(source) &&
        realpathSync(source) === source &&
        resolve(folder, out).startsWith(folder + sep)
      ) {
        mkdirSync(dirname(join(folder, out)), { recursive: true });
        copyFileSync(source, join(folder, out));
      }
    }
  }
  server = spawn('dotnet', ['bin/Debug/net9.0/Graph.Api.dll'], {
    cwd: resolve('server/Graph.Api'),
    env: { ...process.env, GRAPH_PORT: port, GRAPH_DATA: join(tmp, 'catalog') },
    stdio: ['ignore', 'ignore', 'inherit'],
  });
  const api = async (route, data) => {
    const r = await fetch(url + '/api/' + route, {
      method: data ? 'POST' : 'GET',
      headers: { 'X-Graph': 'local', 'Content-Type': 'application/json' },
      body: data ? JSON.stringify(data) : undefined,
      signal: AbortSignal.timeout(150000),
    });
    assert.ok(r.ok);
    return r.json();
  };
  for (let i = 0; i < 120; i++) {
    assert.equal(server.exitCode, null);
    if (
      await api('pulse')
        .then(() => true)
        .catch(() => false)
    )
      break;
    await delay(100);
  }
  const { id } = await api('repos', { path: folder, workspace: 'self' });
  timer = setInterval(() => {
    try {
      const rss =
        Number(execFileSync('ps', ['-o', 'rss=', '-p', String(server.pid)], { encoding: 'utf8' }).trim()) *
        1024;
      peak = Math.max(peak, rss);
      if (peak > 12000000000) server.kill('SIGTERM');
    } catch {}
  }, 200);
  const s = await api(id + '/view?rev=local');
  results.cold = s.metrics;
  results.coldPeakBytes = peak;
  console.error('Fresh fixture', s.metrics);
  assert.ok(!s.metrics.cached);
  assert.equal(s.fingerprint, original.Fingerprint);
  results.endpoints = s.nodes.filter((n) => n.endpoint).length;
  results.dispatchLinks = s.links.filter((l) => l.kind === 'dispatch').length;
  results.candidates = s.links.filter((l) => l.kind === 'candidate').length;
  console.error('Inferred links', results.dispatchLinks, 'endpoints', results.endpoints);
  let previous = s;
  const file = s.nodes.find((n) => n.kind === 'method' && n.name === term).path;
  const evidence = async (repoId, view, probe) => {
    const methods = view.nodes.filter(
      (n) =>
        n.kind === 'method' &&
        (flowMethod ? n.qualified === flowMethod : n.detail === probe && n.name === 'Sample'),
    );
    assert.equal(methods.length, 1, 'Select one qualified method for the flow comparison.');
    const [lineage, flow] = await Promise.all([
      api(repoId + '/lineage?snapshot=' + view.id),
      api(repoId + '/control-flow?snapshot=' + view.id + '&id=' + encodeURIComponent(methods[0].id)),
    ]);
    assert.ok(flow.first != null && flow.steps.length > 0);
    const hashes = [...digest(view), checksum(lineage), checksum(flow)];
    for (const project of view.architecture.filter(
      (p) => p.role !== 'tests' && (p.routes.length || p.workers.length),
    )) {
      const map = await api(
        repoId + '/modules?snapshot=' + view.id + '&project=' + encodeURIComponent(project.id),
      );
      hashes.push(checksum(map));
    }
    if (projection) {
      const combined = await operations.operation(
        flow,
        !!methods[0].endpoint,
        (id) => api(repoId + '/control-flow?snapshot=' + view.id + '&id=' + encodeURIComponent(id)),
        new Map(view.nodes.map((n) => [n.id, n])),
        (n) => n.name,
      );
      const summary = projection.businessFlow(combined, lineage);
      assert.equal(summary.visible.size, combined.steps.length);
      hashes.push(checksum([summary.flow, [...summary.blocks]]));
    }
    return hashes;
  };
  browser = await chromium.launch({
    executablePath: process.env.CHROME_BIN || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  });
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  page.setDefaultTimeout(130000);
  await page.addInitScript((id) => localStorage.setItem('graph.repo', id), id);
  await page.goto(url);
  await page.locator('graph-architecture .origin').waitFor();
  const digests = [];
  for (let i = 0; i < 3; i++) {
    const name = 'GraphRefreshProbe' + (987 + i);
    await page.locator('#search').fill(name);
    await page.getByText('No matches', { exact: true }).waitFor();
    const cdp = await page.context().newCDPSession(page);
    await cdp.send('Network.enable', { maxTotalBufferSize: 200000000, maxResourceBufferSize: 100000000 });
    const response = new Promise((resolve) => {
      let request;
      cdp.on('Network.responseReceived', (e) => {
        if (e.response.url.includes(id + '/view?rev=local') && e.response.status === 200)
          request = e.requestId;
      });
      cdp.on('Network.loadingFinished', (e) => {
        if (e.requestId === request)
          cdp.send('Network.getResponseBody', { requestId: request }).then(resolve, () => resolve(null));
      });
    });
    assert.ok(resolve(folder, file).startsWith(folder + sep));
    const t = performance.now();
    appendFileSync(
      join(folder, file),
      '\ninternal static class ' + name + ' { public static int Sample() => 42; }\n',
    );
    await page.locator('.tree-row').filter({ hasText: name }).first().waitFor();
    await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
    const elapsedMs = Math.round(10 * (performance.now() - t)) / 10;
    console.error('Time to visible result', elapsedMs);
    const raw = await Promise.race([response, delay(2500, null, { ref: false })]);
    const next = raw
      ? JSON.parse(raw.base64Encoded ? Buffer.from(raw.body, 'base64').toString('utf8') : raw.body)
      : await api(id + '/view?rev=local');
    assert.ok(next.fingerprint !== previous.fingerprint && next.nodes.some((n) => n.name === name));
    assert.equal(next.nodes.length - previous.nodes.length, 2);
    assert.ok(raw, 'Browser did not retain the response for verification');
    assert.equal(next.metrics.scanKind, 'incremental');
    console.error('Analysis', next.metrics.analysisMs, 'ms, reused', next.metrics.reusedFiles);
    results.samples.push({ elapsedMs, server: next.metrics });
    digests.push(await evidence(id, next, name));
    previous = next;
    await cdp.detach();
  }
  results.peakBytes = peak;
  clearInterval(timer);
  await browser.close();
  browser = null;
  // Use different registrations to force clean scans. Replay identical edits in sequence.
  const prefix = join(folder, file);
  writeFileSync(prefix, original.Files[file]);
  for (let i = 0; i < 3; i++) {
    const name = 'GraphRefreshProbe' + (987 + i);
    appendFileSync(prefix, '\ninternal static class ' + name + ' { public static int Sample() => 42; }\n');
    const space = await api('spaces', { name: 'Full ' + i });
    const clean = await api('repos', { path: folder, workspace: space.id });
    const rebuilt = await api(clean.id + '/view?rev=local');
    assert.equal(rebuilt.metrics.scanKind, 'full');
    assert.deepEqual(await evidence(clean.id, rebuilt, name), digests[i]);
    if (projection) results.samples[i].businessFlowMatched = true;
    results.samples[i].controlFlowMatched = true;
    results.samples[i].modulesMatched = true;
    results.samples[i].lineageMatched = true;
    results.samples[i].identicalToRebuild = true;
    console.error('Full scan matched sample', i + 1);
  }
  console.log(JSON.stringify(results, null, 2));
} finally {
  clearInterval(timer);

  await browser?.close();
  if (server && server.exitCode === null) {
    const done = new Promise((r) => server.once('exit', r));
    server.kill('SIGTERM');
    await done;
  }
  rmSync(tmp, { recursive: true, force: true });
}
