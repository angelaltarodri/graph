import { checkGestures } from './gestures.mjs';
import { chromium } from 'playwright-core';
import { execFileSync, spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, existsSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { resolve, join } from 'node:path';
import { strict as assert } from 'node:assert';

async function checkPaths(flow) {
  const errors = await flow.evaluate((host) => {
    const issues = [];
    for (const path of host.querySelectorAll('.link-path,.trace')) {
      const marker = path.getAttribute('marker-end')?.match(/#([^)]+)/)?.[1];
      const head = host.querySelector('[id="' + marker + '"] path');
      if (!head || getComputedStyle(head).stroke !== getComputedStyle(path).stroke)
        issues.push('Mismatched arrow');
    }
    for (const card of host.querySelectorAll('.step')) {
      const css = getComputedStyle(card);
      if (css.borderLeftWidth !== css.borderRightWidth || css.borderLeftColor !== css.borderRightColor)
        issues.push('Unbalanced card border');
    }
    return issues;
  });
  assert.deepEqual(errors, []);
}
const root = mkdtempSync(join(tmpdir(), 'graph-check-'));
const project = join(root, 'Demo repo');
const chrome = process.env.CHROME_BIN || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const port = process.env.GRAPH_TEST_PORT || '5197';
const url = 'http://127.0.0.1:' + port;
const env = {
  ...process.env,
  GRAPH_DATA: join(root, 'db'),
  GRAPH_PORT: port,
  GIT_CONFIG_GLOBAL: '/dev/null',
  GIT_CONFIG_NOSYSTEM: '1',
};
const git = (...args) =>
  execFileSync('git', ['-c', 'user.name=Graph Tests', '-c', 'user.email=graph@example.invalid', ...args], {
    cwd: project,
    env,
    encoding: 'utf8',
  });
const write = (name, text) => writeFileSync(join(project, name), text);
let browser, server;
try {
  mkdirSync(project);
  git('init', '-q', '-b', 'main');
  mkdirSync(join(project, 'Migrations'));
  write('Migrations/Skip.Designer.cs', 'class ExcludedMigration {}');
  write('Demo.csproj', '<Project Sdk="Microsoft.NET.Sdk"/>');
  mkdirSync(join(project, 'Tasks'));
  write('Tasks/Runner.csproj', '<Project Sdk="Microsoft.NET.Sdk.Worker"/>');
  write(
    'Tasks/Startup.cs',
    `
    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddHostedService<ShipmentMonitor>();
    builder.Build().Run();
    class ShipmentMonitor : BackgroundService {
      protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;
    }
  `,
  );
  write('A sample.cs', 'class Order { public int Previous() => 1; public int Amount() => 42; }');
  write(
    'Endpoints.cs',
    `
    using MediatR;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;
    namespace Microsoft.EntityFrameworkCore {
      public class DbSet<T> : List<T> {}
      public class DbContext { public int SaveChanges() => 1; }
    }
    namespace Microsoft.EntityFrameworkCore.Metadata.Builders {
      public class EntityTypeBuilder<T> {
        public void ToTable(string name) {}
        public EntityTypeBuilder<T> HasOne<P>(Func<T,P> nav) => this;
        public void HasForeignKey<P>(Func<T,P> key) {}
      }
    }
    class Customer { public int Id {get;set;} }
    class Invoice { public int Id {get;set;} public Customer Customer {get;set;} public int CustomerId {get;set;} public Delivery Delivery {get;set;} }
    class Delivery { public Invoice Invoice {get;set;} public int InvoiceId {get;set;} }
    class Store : DbContext {
      public DbSet<Customer> Customers {get;} = new();
      public DbSet<Invoice> Invoices {get;} = new();
      public void Configure(EntityTypeBuilder<Invoice> invoices, EntityTypeBuilder<Customer> customers, EntityTypeBuilder<Delivery> deliveries) {
        customers.ToTable("customers");
        invoices.ToTable("invoices");
        deliveries.ToTable("deliveries");
        invoices.HasOne(i=>i.Customer).HasForeignKey(i=>i.CustomerId);
        deliveries.HasOne(d=>d.Invoice).HasForeignKey(d=>d.InvoiceId);
      }
    }
    namespace MediatR {
      public interface ISender { void Send(object message); }
      public interface IRequestHandler<T> { void Handle(T value); }
    }
    class SubmitOrderCommand { public bool Ship {get;set;} }
    [Route("api/[controller]")]
    class OrdersController {
      [HttpPost] public void Add(ISender bus) => bus.Send(new SubmitOrderCommand());
    }
    class SubmitOrderHandler : IRequestHandler<SubmitOrderCommand> {
      public void Handle(SubmitOrderCommand order) {
        if (order == null) throw new ArgumentException();
        new Order().Amount();
        var store = new Store();
        var customer = store.Customers.First();
        var invoice = new Invoice { CustomerId = customer.Id };
        if (order.Ship) invoice.Delivery = new Delivery();
        store.Invoices.Add(invoice);
        store.SaveChanges();
      }
    }
  `,
  );
  git('add', '.');
  git('commit', '-qm', 'Base');
  git('switch', '-q', '-c', 'feature');
  const update = 'class Order { public int Amount() => 100; public int Total() => Amount(); }';
  write('A sample.cs', update);
  write(
    'Test.cs',
    'namespace Checks { class OrderTests { [Fact] void RejectDiscount() { new Order().Total(); } } }',
  );
  git('add', '.');
  git('commit', '-qm', 'Updated totals');
  const report =
    '<TestRun><TestDefinitions><UnitTest id="t"><TestMethod className="Checks.OrderTests" name="RejectDiscount"/></UnitTest></TestDefinitions><Results><UnitTestResult testId="t" outcome="Passed"/></Results></TestRun>';
  write('test.trx', report);
  server = spawn('dotnet', ['bin/Debug/net9.0/Graph.Api.dll'], {
    env,
    cwd: resolve(import.meta.dirname, '../../server/Graph.Api'),
    stdio: ['ignore', 'pipe', 'inherit'],
  });
  server.stdout.resume();
  for (let i = 0; i < 100; i++) {
    if (server.exitCode !== null) throw new Error('Server closed');
    if (
      await fetch(url)
        .then((res) => res.ok)
        .catch(() => false)
    )
      break;
    await new Promise((r) => setTimeout(r, 100));
  }
  browser = await chromium.launch({ executablePath: existsSync(chrome) ? chrome : undefined });
  const context = await browser.newContext({ viewport: { width: 1366, height: 850 } });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (err) => errors.push(err.message));
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push(message.text());
  });
  page.setDefaultTimeout(10000);
  const text = (word) => page.getByText(word, { exact: true }).first();
  const click = (word) => text(word).click();
  const tab = (i) => page.locator('nav button').nth(i).click();
  await page.goto(url);
  await page.locator('graph-architecture .origin').waitFor();
  await page.getByTitle('Manage workspaces').click();
  await click('New');
  await page.locator('.modal input').fill('Orders');
  await click('Create workspace');
  await page.getByPlaceholder('/Users/user/Projects/my-api').fill(project);
  await click('Add and analyze');
  await text('Demo repo').waitFor();
  const architecture = page.locator('graph-architecture');
  await architecture.locator('.unit[data-role=workerHost] .drill:not(.modules)').click();
  const worker = architecture.locator('.details h2').filter({ hasText: 'ShipmentMonitor' });
  await worker.waitFor();
  await page.waitForURL(/host=/);
  await page.reload();
  await worker.waitFor();
  await architecture.locator('.site').filter({ hasText: 'Service registration' }).click();
  await page.locator('.sourcecode .hl').filter({ hasText: 'AddHostedService<ShipmentMonitor>' }).waitFor();
  await page.keyboard.press('Escape');
  await architecture.getByText('All projects', { exact: true }).click();
  await architecture.locator('.unit[data-role=workerHost] .item[aria-pressed=true]').waitFor();
  await page.getByLabel('Graph view').selectOption('calls');
  await page.locator('.card.central').waitFor();
  await page.locator('.endpoint.chosen').click();
  await page.locator('.link.inferred').click();
  await page.getByText(/Inferred from the request type/).waitFor();
  await page.keyboard.press('Escape');
  await page.locator('.card .body').filter({ hasText: 'Submit order' }).click();
  await page.locator('.guards summary').click();
  await page.locator('.guards button').first().click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /order == null/);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await page.getByTitle('Control flow', { exact: true }).click();
  await page.locator('.helper').filter({ hasText: 'Inferred handler' }).click();
  const flow = page.locator('graph-control-flow');
  const step = (name) => flow.locator('.step').filter({ hasText: name }).first();
  const follow = (branch) =>
    flow
      .locator('.route')
      .filter({ has: page.getByText(branch, { exact: true }) })
      .click();
  await step('order == null').waitFor();
  await checkGestures(page, step('order == null'));
  await follow('Yes');
  await flow.locator('.stop').waitFor();
  await flow.getByTitle('Previous step').click();
  await flow.getByLabel('Find a step').fill('order.Ship');
  await flow.locator('.inspector h2').filter({ hasText: 'order.Ship' }).waitFor();
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: join(tmpdir(), 'graph-control-flow.png'), animations: 'disabled' });
  await follow('Yes');
  await flow.locator('.source-link').click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /new Delivery/);
  await page.keyboard.press('Escape');
  await follow('Next');
  const joinId = await flow.locator('.step[aria-pressed=true]').getAttribute('data-step');
  await flow.getByTitle('Previous step').click();
  await flow.getByTitle('Previous step').click();
  await follow('No');
  assert.equal(await flow.locator('.step[aria-pressed=true]').getAttribute('data-step'), joinId);
  await flow.getByLabel('Back to caller').click();
  await flow.locator('.helper').filter({ hasText: 'Inferred handler' }).waitFor();
  await flow.getByTitle('Open call graph').click();
  await page.getByTitle('Business flow', { exact: true }).click();
  await step('Ship?').waitFor();
  await flow.locator('.purpose').filter({ hasText: 'API endpoint' }).waitFor();
  await flow.locator('.helper').filter({ hasText: 'Inferred handler' }).click();
  await flow.locator('.fold').filter({ hasText: '1 error exit' }).waitFor();
  await flow.locator('.expand-group').click();
  await follow('Yes');
  await flow.locator('.stop').waitFor();
  await flow.locator('.expand-group').click();
  await flow.getByLabel('Find a step').fill('store.Customers.First');
  await flow.locator('.step[aria-pressed=true]').filter({ hasText: 'Get the first customer' }).waitFor();
  assert.equal(await flow.locator('.inspector code').textContent(), 'customer = store.Customers.First()');
  await flow.locator('.source-link').click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /var customer = store.Customers.First\(\)/);
  await page.keyboard.press('Escape');
  await flow.getByLabel('Find a step').fill('order.Ship');
  await flow.locator('.step[aria-pressed=true]').filter({ hasText: 'Ship?' }).waitFor();
  await page.getByTitle('Zoom out').click();
  await flow.getByTitle('Open control flow').click();
  await flow.locator('.step[aria-pressed=true]').filter({ hasText: 'order.Ship' }).waitFor();
  await flow.getByTitle('Open business flow').click();
  await flow.locator('.step[aria-pressed=true]').filter({ hasText: 'Ship?' }).waitFor();
  await flow.getByTitle('Actual size').filter({ hasText: '85%' }).waitFor();
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: join(tmpdir(), 'graph-business-flow.png'), animations: 'disabled' });
  await page.getByTitle('Scenario Explorer').click();
  const sandbox = flow.locator('graph-scenario');
  const supplied = sandbox.locator('[data-field="order.Ship"]');
  const decision = flow.locator('.step[aria-pressed=true]');
  await decision.and(flow.locator('[data-result=Open]')).waitFor();
  await supplied.getByRole('button', { name: 'false', exact: true }).click();
  await decision.and(flow.locator('[data-result=No]')).waitFor();
  await checkPaths(flow);
  await step('Assign delivery').and(flow.locator('[data-result=Excluded]')).waitFor();
  await step('Add to invoices').and(flow.locator('[data-result=Possible]')).waitFor();
  await page.screenshot({ path: join(tmpdir(), 'graph-scenario.png'), animations: 'disabled' });
  await page.getByTitle('Copy view link').click();
  const address = page.getByLabel('Snapshot link', { exact: true });
  assert.doesNotMatch(await address.inputValue(), /false/);
  await page.getByLabel('Include scenario values in links').check();
  const example = await address.inputValue();
  assert.match(example, /scenario=sample\./);
  await page.keyboard.press('Escape');
  await supplied.getByRole('button', { name: 'true', exact: true }).click();
  await step('Assign delivery').and(flow.locator('[data-result=Possible]')).waitFor();
  const reopened = await browser.newPage({ viewport: { width: 1280, height: 800 } });
  reopened.setDefaultTimeout(10000);
  await reopened.goto(example);
  await reopened.locator('.step[aria-pressed=true][data-result=No]').waitFor();
  await reopened.locator('.step[data-result=Excluded]').filter({ hasText: 'Assign delivery' }).click();
  await reopened.locator('.explanation').filter({ hasText: 'Excluded by' }).waitFor();
  await reopened.getByText('Go to decision', { exact: true }).click();
  const restoredDecision = reopened.locator('.step[aria-pressed=true][data-result=No]');
  await restoredDecision.waitFor();
  // The selected card can render before the view link records its step.
  const decisionId = await restoredDecision.getAttribute('data-step');
  await reopened.waitForURL((url) => new URLSearchParams(url.hash.split('?')[1]).get('step') === decisionId);
  await reopened.reload();
  await restoredDecision.waitFor();
  await reopened.close();
  await checkPaths(flow);
  await sandbox.getByText('Reset', { exact: true }).click();
  await checkPaths(flow);
  await decision.and(flow.locator('[data-result=Open]')).waitFor();
  await page.getByTitle('Close scenario').click();
  await page.getByTitle('Copy view link').click();
  const live = await page.getByLabel('Live link', { exact: true }).inputValue();
  const pinned = await page.getByLabel('Snapshot link', { exact: true }).inputValue();
  assert.match(live, /#map\/business\?.*rev=local/);
  assert.match(pinned, /rev=s%3A[0-9a-f]{64}/);
  assert.ok(!pinned.includes('Demo') && !pinned.includes(encodeURIComponent(project)));
  await page.keyboard.press('Escape');
  const bookmark = await page.context().newPage();
  bookmark.setDefaultTimeout(10000);
  await bookmark.goto(pinned);
  await bookmark.locator('.step[aria-pressed=true]').filter({ hasText: 'Ship?' }).waitFor();
  await bookmark.getByTitle('Actual size').filter({ hasText: '85%' }).waitFor();
  assert.equal(await bookmark.getByLabel('Find a step').inputValue(), 'order.Ship');
  await bookmark.getByRole('button', { name: 'Detailed', exact: true }).click();
  await bookmark.waitForURL(/level=detailed/);
  await bookmark.goBack();
  await bookmark.waitForURL(/level=overview/);
  await bookmark.goForward();
  await bookmark.waitForURL(/level=detailed/);
  await bookmark.setViewportSize({ width: 390, height: 844 });
  await bookmark.goto(pinned);
  const activeCard = bookmark.locator('.step[aria-pressed=true]').filter({ hasText: 'Ship?' });
  await activeCard.waitFor();
  await bookmark.waitForFunction(() => {
    const el = document.querySelector('.step[aria-pressed=true]');
    if (!el) return false;
    const box = el.getBoundingClientRect();
    const frame = el.closest('.viewport').getBoundingClientRect();
    return (
      box.left >= frame.left && box.right <= frame.right && box.top >= frame.top && box.bottom <= frame.bottom
    );
  });
  await bookmark.close();
  // A change to another file must keep the active branch, step and camera.
  const refreshed = page.waitForResponse((r) => r.url().includes('/view?rev=local') && r.status() === 200);
  write('A sample.cs', update + '\n// unrelated edit\n');
  await (await refreshed).finished();
  await flow.locator('.step[aria-pressed=true]').filter({ hasText: 'Ship?' }).waitFor();
  await flow.getByTitle('Actual size').filter({ hasText: '85%' }).waitFor();
  await follow('Yes');
  await flow.locator('.site').filter({ hasText: 'deliveries' }).click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /new Delivery/);
  await page.keyboard.press('Escape');
  await follow('Next');
  await flow.locator('.site').filter({ hasText: 'invoices' }).waitFor();
  await follow('Next');
  await flow.locator('.site').filter({ hasText: 'Save call' }).waitFor();
  await flow.getByLabel('Back to caller').click();
  await flow.locator('.helper').filter({ hasText: 'Inferred handler' }).waitFor();
  await flow.getByTitle('Open call graph').click();
  await page.getByTitle('Database lineage', { exact: true }).click();
  await page.locator('.flow').waitFor();
  await checkGestures(page, page.locator('.hub-card'));
  assert.deepEqual(await page.locator('.writes .data-card b').allTextContents(), ['invoices', 'deliveries']);
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: join(tmpdir(), 'graph-lineage.png') });
  await page.locator('.writes .data-card').filter({ hasText: 'deliveries' }).click();
  await page.locator('article .condition').filter({ hasText: 'order.Ship' }).waitFor();
  await page.locator('article .line').click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /new Delivery/);
  await page.keyboard.press('Escape');
  await click('Explore table');
  await page.locator('.fk').filter({ hasText: 'InvoiceId' }).waitFor();
  await page.locator('.fk .line').click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /HasForeignKey/);
  await page.keyboard.press('Escape');
  await click('Browse tables');
  await page.getByLabel('Search tables or entities').fill('invoices');
  await page.locator('.choices button').first().click();
  await page.waitForURL(/#map\/lineage\?.*table=/);
  await page.reload();
  await page.locator('.fk').first().waitFor();
  assert.equal(await page.locator('.fk').count(), 2);
  await page.locator('.return').click();
  await page.locator('.hub-card button').click();
  await click('Files');
  await page.locator('.tree-row').first().waitFor();
  await tab(2);
  await page.getByLabel('Base version').waitFor();
  await page.getByLabel('Base version').selectOption({ label: 'Branch · main' });
  await page.locator('.result .removed').first().waitFor();
  for (const kind of ['added', 'modified', 'removed'])
    assert.ok(await page.locator('.result .' + kind).count());
  await page.locator('.result').filter({ hasText: 'Previous' }).click();
  await click('View source');
  await page.waitForURL(/#diff\/.*base=b%3Amain.*source=.*prior=1/);
  await page.reload();
  await page.locator('.sourcecode .hl').waitFor();
  assert.match(await page.locator('.sourcecode').innerText(), /Previous/);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await tab(1);
  const restored = page.waitForResponse((r) => r.url().includes('/view?rev=local') && r.status() === 200);
  write('A sample.cs', update);
  await (await restored).finished();
  await click('Import TRX');
  await page.locator('input[type=file]').setInputFiles(join(project, 'test.trx'));
  await page.locator('input[type=checkbox]').check();
  await click('Import results');
  await page.locator('.result .passed').waitFor();
  await page.locator('.result').first().click();
  await page.getByPlaceholder('Custom label').fill('Discount limits');
  await page.locator('textarea').fill('Check the order total');
  await click('Save');
  await text('Note saved').waitFor();
  await page.keyboard.press('Escape');
  write('A sample.cs', update.replace('100', '101'));
  await page.locator('.result .stale').waitFor();
  await page.getByPlaceholder('Search tests or files').fill('RejectDiscount');
  await text('Discount limits').waitFor();
  await page.waitForURL(/#tests\/.*query=RejectDiscount/);
  assert.doesNotMatch(decodeURIComponent(page.url()), /limits|total/);
  await page.reload();
  await text('Discount limits').waitFor();
  assert.equal(await page.getByPlaceholder('Search tests or files').inputValue(), 'RejectDiscount');
  await page.locator('.result').first().click();
  await page.locator('.lineage-inspect').filter({ hasText: 'Business flow' }).click();
  await flow.locator('.test-context').filter({ hasText: 'test definition' }).waitFor();
  await page.goBack();
  await page.getByPlaceholder('Custom label').waitFor();
  await page.keyboard.press('Escape');
  await page.getByPlaceholder('Search tests or files').fill('');
  await page.getByLabel('Code version').selectOption({ label: 'feature' });
  await page.locator('.result .passed').waitFor();
  await page.getByLabel('Code version').selectOption({ label: 'main' });
  await page.getByText('No xUnit, NUnit, or MSTest tests found.').waitFor();
  await page.getByLabel('Code version').selectOption({ label: 'Working directory' });
  await page.locator('.result .stale').waitFor();
  await page.getByTitle('Analysis profile').click();
  await page.getByLabel('Analysis profile', { exact: true }).selectOption('custom');
  await page.locator('#exclude').fill('Test.cs');
  const response = page.waitForResponse((r) => r.url().includes('/view?rev=local') && r.status() === 200);
  await click('Apply and analyze');
  const local = await (await response).json();
  assert.ok(!local.nodes.some((n) => n.name === 'ExcludedMigration' || n.kind === 'test'));
  assert.equal(local.profile.mode, 'custom');
  await tab(0);
  const gitView = page.waitForResponse((r) => r.url().includes('/view?rev=b%3Afeature'));
  await page.getByLabel('Code version').selectOption({ label: 'feature' });
  const branch = await (await gitView).json();
  assert.equal(branch.profile.mode, 'custom');
  assert.ok(!branch.nodes.some((n) => n.name === 'ExcludedMigration' || n.kind === 'test'));
  await page.getByTitle('Analysis details').click();
  await page.getByText('Server time', { exact: true }).waitFor();
  await page.keyboard.press('Escape');
  assert.equal(git('branch', '--show-current').trim(), 'feature');
  assert.match(git('diff'), /101/);
  assert.deepEqual(errors, []);
  console.log(
    'Workspace, branch comparison, old source, TRX import, automatic invalidation and annotation persistence passed.',
  );
} finally {
  await browser?.close();
  if (server && server.exitCode === null) {
    const end = new Promise((r) => server.once('exit', r));
    server.kill('SIGTERM');
    await end;
  }
  rmSync(root, { recursive: true, force: true });
}
