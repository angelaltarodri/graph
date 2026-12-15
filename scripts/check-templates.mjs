// Verify Graph against SDK examples outside the hand-written fixtures.
// Only Graph runs. The two generated applications are never restored or executed.
import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const temp = mkdtempSync(join(tmpdir(), 'graph-templates-'));
const listener = createServer();
const port = await new Promise((resolve, reject) => {
  listener.once('error', reject);
  listener.listen(0, '127.0.0.1', () => {
    const selected = listener.address().port;
    listener.close(() => resolve(String(selected)));
  });
});
const url = 'http://127.0.0.1:' + port + '/api/';
const env = {
  ...process.env,
  DOTNET_CLI_HOME: join(temp, 'home'),
  DOTNET_NOLOGO: '1',
  DOTNET_CLI_TELEMETRY_OPTOUT: '1',
  DOTNET_GENERATE_ASPNET_CERTIFICATE: 'false',
  GRAPH_PORT: port,
  GRAPH_DATA: join(temp, 'db'),
};
const api = async (route, input) => {
  const res = await fetch(url + route, {
    method: input ? 'POST' : 'GET',
    headers: { 'X-Graph': 'local', 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
    signal: AbortSignal.timeout(15000),
  });
  assert.ok(res.ok, 'Graph returned ' + res.status);
  return res.json();
};
const contents = (dir) =>
  readdirSync(dir, { recursive: true, withFileTypes: true })
    .map((entry) => {
      const path = join(entry.parentPath, entry.name);
      return [path, entry.isFile() ? createHash('sha256').update(readFileSync(path)).digest('hex') : null];
    })
    .sort();

let server;
try {
  const cases = [
    ['Minimal', 'Program.cs', []],
    ['Mvc', 'Controllers/WeatherForecastController.cs', ['--use-controllers']],
  ];
  for (const [name, , flags] of cases)
    execFileSync('dotnet', [
      'new', 'webapi', '--no-restore', '--no-openapi', '--no-update-check', '--no-https',
      '--output', name, ...flags,
    ], { env, cwd: temp });

  server = spawn('dotnet', ['bin/Debug/net9.0/Graph.Api.dll'], {
    cwd: resolve(import.meta.dirname, '../server/Graph.Api'),
    env,
    stdio: ['ignore', 'ignore', 'inherit'],
  });
  for (let i = 0; i < 100; i++) {
    assert.equal(server.exitCode, null);
    if (await api('pulse').then(() => true, () => false)) break;
    await delay(100);
  }
  // Only register fixtures in our own disposable catalog.
  const { repos } = await api('catalog');
  assert.deepEqual(repos.map((r) => r.id), ['self']);
  for (const [name, path] of cases) {
    const folder = join(temp, name);
    const before = contents(folder);
    const { id } = await api('repos', { workspace: 'self', path: folder });
    const view = await api(id + '/view?rev=local');
    const routes = view.nodes.filter((n) => n.endpoint);
    assert.deepEqual(routes.map((n) => n.endpoint.toLowerCase()), ['get /weatherforecast']);
    const [route] = routes;
    const host = view.architecture.find((p) => p.role === 'api');
    const map = await api(id + '/modules?snapshot=' + view.id + '&project=' + encodeURIComponent(host.id));
    assert.equal(map.modules.length, 1);
    assert.equal(map.modules[0].kind, 'route');
    assert.equal(map.modules[0].entries[0].node, route.id);
    assert.equal(map.modules[0].entries[0].reason, name === 'Mvc' ? 'controller' : 'route');
    assert.equal(route.path, path);
    const source = await api(id + '/source?snapshot=' + view.id + '&id=' + encodeURIComponent(route.id));
    assert.equal(source.text, readFileSync(join(folder, path), 'utf8').replace(/^\uFEFF/, ''));
    assert.match(source.text.split('\n')[route.line - 1], name === 'Mvc' ? /HttpGet/ : /MapGet/);
    assert.deepEqual(contents(folder), before);
    console.log(name, route.endpoint, path, 'line', route.line, 'input files unchanged');
  }
} finally {
  if (server?.pid && server.exitCode === null) {
    const done = new Promise((resolve) => server.once('exit', resolve));
    server.kill('SIGTERM');
    await done;
  }
  rmSync(temp, { recursive: true, force: true });
}
