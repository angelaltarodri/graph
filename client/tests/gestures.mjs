import assert from 'node:assert/strict';

// Send actual browser input over a card, including the modifier key. A manually
// dispatched WheelEvent skips Chrome hit testing and its default zoom behavior.
export async function checkGestures(page, target) {
  const percentage = page.locator('graph-zoom .pct');
  const value = async () => Number.parseInt(await percentage.innerText(), 10);
  const point = await target.boundingBox();
  const x = Math.floor(point.x + point.width / 2),
    y = Math.floor(point.y + point.height / 2);
  await page.mouse.move(x, y);
  const start = await value();
  const width = await page.evaluate(() => window.innerWidth);
  const check = async (modifier, dy) => {
    const before = await value();
    await page.keyboard.down(modifier);
    await page.mouse.wheel(0, dy);
    await page.keyboard.up(modifier);
    await page.waitForFunction(
      (n) => Number.parseInt(document.querySelector('graph-zoom .pct')?.textContent, 10) !== n,
      before,
      { timeout: 2500 },
    );
    assert.ok(dy < 0 ? (await value()) > before : (await value()) < before);
  };
  await check('Control', -74);
  await check('Meta', 74);
  assert.ok(Math.abs((await value()) - start) < 2);
  await page.keyboard.press('Control+=');
  assert.ok((await value()) > start);
  await page.keyboard.press('Meta+0');
  assert.equal(await value(), 100);
  assert.equal(await page.evaluate(() => window.innerWidth), width);
}
