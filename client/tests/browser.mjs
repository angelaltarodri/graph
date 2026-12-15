import { checkGestures } from './gestures.mjs';
import { chromium } from 'playwright-core';
import { existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { strict as assert } from 'node:assert';

const chrome = process.env.CHROME_BIN || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const browser = await chromium.launch({
  executablePath: existsSync(chrome) ? chrome : undefined,
  headless: true,
});
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  page.setDefaultTimeout(6000);
  const errors = [];
  page.on('pageerror', (error) => {
    console.error(error);
    errors.push(error.message);
  });
  page.on('console', (entry) => {
    if (entry.type() === 'error') {
      console.error(entry.text());
      errors.push(entry.text());
    }
  });
  await page.goto('http://127.0.0.1:' + (process.env.GRAPH_PORT || 5178));
  const shot = async (name) => {
    await page.evaluate(() => document.fonts.ready);
    const file = join(tmpdir(), 'graph-' + name + '.png');
    await page.screenshot({ path: file });
    console.log(file);
  };
  const click = (text) => page.getByText(text, { exact: true }).first().click();
  const system = page.locator('graph-architecture');
  await system.locator('.origin').waitFor();
  await system.locator('.unit[data-role=api]').filter({ hasText: 'Graph.Api' }).waitFor();
  assert.equal(await system.locator('.unit[data-role=library]').count(), 3);
  assert.equal(await system.locator('.unit[data-role=tests]').count(), 1);
  await shot('architecture');
  const selectedProject = system.locator('.details h2');
  const library = system.locator('.item').filter({ hasText: 'Graph.Core' });
  await library.click();
  await selectedProject.filter({ hasText: 'Graph.Core' }).waitFor();
  await page.reload();
  await selectedProject.filter({ hasText: 'Graph.Core' }).waitFor();
  await page.goBack();
  await selectedProject.filter({ hasText: 'Graph.Api' }).waitFor();
  await checkGestures(page, system.locator('.origin'));
  await system.locator('.site').filter({ hasText: 'Top-level statements' }).click();
  await page.locator('.sourcecode .hl').waitFor();
  await page.keyboard.press('Escape');
  await system.locator('.unit[data-role=api] .modules').click();
  const modules = page.locator('graph-modules');
  const area = modules.locator('.area').filter({ hasText: 'Analysis' });
  await area.waitFor();
  assert.equal(await modules.locator('.area[data-kind=module]').count(), 4);
  await shot('modules');
  await checkGestures(page, area);
  await modules.locator('.path').filter({ hasText: 'Analysis' }).filter({ hasText: 'Navigation' }).click();
  await modules.locator('.details h2').filter({ hasText: 'Analysis → Navigation' }).waitFor();
  await modules.getByText('All modules', { exact: true }).click();
  await area.click();
  const title = modules.locator('h1');
  await title.filter({ hasText: 'Analysis' }).waitFor();
  await modules.locator('.receivers .peer').filter({ hasText: 'Navigation' }).click();
  await page.waitForURL(/peer=/);
  await page.reload();
  await modules.locator('.details h2').filter({ hasText: 'Analysis → Navigation' }).waitFor();
  await shot('module-links');
  await modules.locator('.evidence .source').first().click();
  await page.locator('.sourcecode .hl').filter({ hasText: 'Require(' }).waitFor();
  await page.keyboard.press('Escape');
  await modules.locator('.pivot').click();
  await title.filter({ hasText: 'Navigation' }).waitFor();
  await modules.locator('.tabs button').last().click();
  await modules.locator('.source.test').first().click();
  await page.locator('.sourcecode .hl').waitFor();
  await page.keyboard.press('Escape');
  await modules.getByText('All modules', { exact: true }).click();
  await modules.getByLabel('Find modules or entry points').fill('GET /api/{repo}/view');
  await area.click();
  await modules.locator('.why').click();
  await modules.locator('.evidence .source').first().click();
  await page.locator('.sourcecode .hl').filter({ hasText: 'view' }).waitFor();
  await page.keyboard.press('Escape');
  await modules.locator('.operation').click();
  await page.locator('graph-control-flow .step').first().waitFor();
  await page.goBack();
  await modules.locator('.evidence').waitFor();
  await modules.getByText('All modules', { exact: true }).click();
  await modules.getByText('All projects', { exact: true }).click();
  await selectedProject.filter({ hasText: 'Graph.Api' }).waitFor();
  await page.getByLabel('Graph view').selectOption('calls');
  await page.locator('.central').waitFor();
  await page.locator('.endpoint.chosen').waitFor();
  await page.getByTitle('GET /api/{repo}/view', { exact: true }).first().click();
  await page.locator('.central .body').filter({ hasText: '/api/{repo}/view' }).waitFor();
  await shot('entry-points');
  await checkGestures(page, page.locator('.central .body'));
  await page.getByTitle('Business flow', { exact: true }).click();
  await page.locator('.route.helper').filter({ hasText: 'OpenRepository.Handle' }).click();
  await page.locator('.step').filter({ hasText: 'Enter lock' }).waitFor();
  await checkGestures(page, page.locator('.step[aria-pressed=true]'));
  await page.getByTitle('Scenario Explorer').click();
  await page.locator('graph-scenario .tabs').getByText('Assumptions').click();
  const directory = page.locator('[data-field="Directory.Exists()"]');
  const watch = page.locator('.step').filter({ hasText: /watch/i });
  await directory.getByRole('button', { name: 'false', exact: true }).click();
  const skipped = watch.and(page.locator('[data-result=Excluded]'));
  await skipped.waitFor();
  const watchId = await skipped.getAttribute('data-step');
  await directory.getByRole('button', { name: 'true', exact: true }).click();
  await page.locator('[data-step="' + watchId + '"][data-result=Possible]').waitFor();
  await page.getByTitle('Close scenario').click();
  await page.getByLabel('Back to caller').click();
  await page.locator('.route.helper').filter({ hasText: 'OpenRepository.Handle' }).waitFor();
  await page.getByTitle('Open call graph').click();
  await page.getByTitle('Control flow', { exact: true }).click();
  await page.locator('.route.helper').filter({ hasText: 'OpenRepository.Handle' }).click();
  await page.locator('.inspector h2').filter({ hasText: 'Enter lock' }).waitFor();
  await page.locator('.step').filter({ hasText: 'SnapshotView.Read' }).waitFor();
  await page.getByLabel('Back to caller').click();
  await page.locator('.route.helper').filter({ hasText: 'OpenRepository.Handle' }).waitFor();
  await page.getByTitle('Open call graph').click();
  await page.locator('#search').fill('GraphAnalyzer.Analyze');
  await page.locator('.tree-row[title*="GraphAnalyzer.Analyze · "]').first().click();
  await page.locator('.central .body').filter({ hasText: 'Analyze' }).waitFor();
  await shot('map');
  await checkGestures(page, page.locator('.central .body'));
  const board = page.locator('.board');
  const matrix = () =>
    board.evaluate((el) => {
      const m = new DOMMatrix(getComputedStyle(el).transform);
      return { x: m.e, y: m.f, z: m.a };
    });
  const wheel = async (init) => {
    const stage = page.locator('.stage'),
      box = await stage.boundingBox();
    await stage.dispatchEvent('wheel', {
      ...init,
      clientX: box.x + 260,
      clientY: box.y + 200,
      cancelable: true,
    });
    return matrix();
  };
  const start = await matrix();
  const vertical = await wheel({ deltaY: 70 });
  // Browser serialization rounds each CSS transform independently.
  assert.equal(vertical.z, start.z);
  assert.equal(vertical.x, start.x);
  assert.ok(Math.abs(vertical.y - start.y + 70) < 0.01);
  const horizontal = await wheel({ shiftKey: true, deltaY: 48 });
  assert.equal(horizontal.z, start.z);
  assert.equal(horizontal.y, vertical.y);
  assert.ok(Math.abs(horizontal.x - start.x + 48) < 0.01);
  const zoomed = await wheel({ ctrlKey: true, deltaY: -60 });
  assert.ok(zoomed.z > horizontal.z);
  assert.ok(Math.abs((260 - horizontal.x) / horizontal.z - (260 - zoomed.x) / zoomed.z) < 0.01);
  assert.ok(Math.abs((200 - horizontal.y) / horizontal.z - (200 - zoomed.y) / zoomed.z) < 0.01);
  const back = await wheel({ metaKey: true, deltaY: 60 });
  assert.ok(Math.abs(back.z - horizontal.z) < 0.0001);
  const touch = await page.context().newCDPSession(page);
  await touch.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 2 });
  const fingers = (distance) => [
    { x: 660 - distance, y: 380, id: 1 },
    { x: 660 + distance, y: 380, id: 2 },
  ];
  await touch.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: fingers(40) });
  await touch.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: fingers(75) });
  await touch.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await page.waitForFunction(() => parseInt(document.querySelector('.pct')?.textContent, 10) > 120);
  await touch.send('Emulation.setTouchEmulationEnabled', { enabled: false });
  await touch.detach();
  await page.getByTitle('Fit to view').click();
  await click('Expand graph');
  await page.getByText('Next level', { exact: false }).first().waitFor();
  assert.ok(await page.locator('.card.test').count());
  await click('Compact view');
  await page.locator('.card.central .body').click();
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  await shot('detail');
  await page.getByLabel('Filter connections').fill('BindSymbols');
  await page.locator('.rel-item .lines button').first().click();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /BindSymbols/);
  await page.keyboard.press('Escape');
  await page.getByLabel('Filter connections').clear();
  await click('View source');
  await page.locator('.sourcecode .hl').waitFor();
  assert.match(await page.locator('.sourcecode .hl').innerText(), /Analyze/);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await page.locator('nav button').nth(1).click();
  await shot('tests');
  assert.equal(await page.locator('.result .passed').count(), await page.locator('.result').count());
  assert.ok((await page.locator('.result .passed').count()) >= 15);
  await page.locator('.result').first().click();
  await page.getByText('Test results').waitFor();
  await page.getByText('Detected assertions').waitFor();
  await shot('test-detail');
  await page.keyboard.press('Escape');
  await page.locator('nav button').nth(2).click();
  await page.locator('.chips,.empty').first().waitFor();
  await shot('compare');
  await click('Map');
  await page.getByLabel('Graph view').selectOption('structure');
  await checkGestures(page, page.locator('.central .body'));
  await page.getByTitle('View connection evidence').first().click();
  await page.getByText('Connection evidence').waitFor();
  await page.keyboard.press('Escape');
  await page.locator('#search').fill('TrxReader');
  await page.locator('.tree-row').first().waitFor();
  await page.getByTitle('Clear', { exact: true }).click();
  await page.getByLabel('Graph view').selectOption('dependencies');
  await shot('packages');
  await checkGestures(page, page.locator('.central .body'));
  assert.ok(await page.locator('.card.package').count());
  await page.getByLabel('Graph view').selectOption('calls');
  await page.getByRole('switch').click();
  assert.equal(await page.locator('.card.test').count(), 0);
  await page.getByRole('switch').click();
  await page.getByTitle('Zoom in').click();
  await page.getByTitle('Fit to view').click();
  await page.setViewportSize({ width: 390, height: 844 });
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  await page.locator('aside.side').waitFor({ state: 'hidden' });
  await shot('mobile');
  assert.equal(await page.evaluate(() => document.body.scrollWidth), 390);
  assert.deepEqual(errors, []);
  console.log('Graph browser checks passed.');
} finally {
  await browser.close();
}
