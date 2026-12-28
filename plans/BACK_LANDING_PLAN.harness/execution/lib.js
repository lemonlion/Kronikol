const path = require('path'), fs = require('fs'), url = require('url');
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const R = __dirname;
fs.writeFileSync(path.join(R, 'out', 'before.html'), '<!DOCTYPE html><html><head><title>Before the report</title></head><body><p>before</p></body></html>');
fs.writeFileSync(path.join(R, 'out', 'after.html'), '<!DOCTYPE html><html><head><title>Another page</title></head><body><p>after</p></body></html>');
const U = p => url.pathToFileURL(path.join(R, 'out', p)).href;
async function launch(engine, opts) { return pw[engine].launch(Object.assign({ headless: true }, opts || {})); }
async function open(browser, variant, name, hash, ctxOpts) {
  const ctx = await browser.newContext(Object.assign({ viewport: { width: 1280, height: 700 } }, ctxOpts || {}));
  const page = await ctx.newPage();
  page.errors = [];
  page.on('pageerror', e => page.errors.push(String(e)));
  await page.goto(U('before.html'));
  await page.goto(U(variant + '/' + name + '.html') + (hash || ''));
  await page.locator('details.feature').first().waitFor({ state: 'attached' });
  await settled(page, 0);
  return page;
}
const count = page => page.evaluate(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10));
const settled = (page, n) => page.waitForFunction(n => !window.kronikol_nav || parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 50, timeout: 30000 });
async function act(page, fn) { const n = await count(page); await fn(); await settled(page, n); }
async function back(page) { const n = await count(page); await page.goBack({ timeout: 30000 }); await settled(page, n); }
async function forward(page) { const n = await count(page); await page.goForward({ timeout: 30000 }); await settled(page, n); }
const still = async page => { await page.evaluate(() => { window.__ss = null; }); await L_still(page); };
const L_still = page => page.waitForFunction(() => { const now = performance.now(), l = window.__ss; if (!l || l.y !== scrollY) { window.__ss = { y: scrollY, since: now }; return false; } return now - l.since >= 500; }, null, { polling: 100, timeout: 15000 });
const state = page => page.evaluate(() => { const k = history.state && history.state.kronikol; return k ? { hash: location.hash, id: k.id, kind: k.kind, scroll: k.scroll, layer: k.layer } : { hash: location.hash, state: history.state }; });
module.exports = { pw, R, U, launch, open, count, settled, act, back, forward, still, state, sleep: ms => new Promise(r => setTimeout(r, ms)) };
