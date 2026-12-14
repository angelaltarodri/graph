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
  await page.locator('.central').waitFor();
  await shot('map');
  assert.ok(await page.locator('.card.test').count());
  await page.locator('.card.central .body').click();
  await shot('detail');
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
  await page.getByTitle('View connection evidence').first().click();
  await page.getByText('Connection evidence').waitFor();
  await page.keyboard.press('Escape');
  await page.locator('#search').fill('TrxReader');
  await page.locator('.tree-row').first().waitFor();
  await page.getByTitle('Clear', { exact: true }).click();
  await page.getByLabel('Graph view').selectOption('dependencies');
  await shot('packages');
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
