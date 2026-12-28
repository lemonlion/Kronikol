// Shared by the review's scripts: a bundled browser, the report's engine served from the machine's own copy (nothing leaves the machine),
// and a few readings of the page.
const os = require('os'), fs = require('fs'), path = require('path');
const pw = require(os.homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const R = process.env.KRONIKOL_235 + '/review-r2';
const ENGINE = path.join(process.env.LOCALAPPDATA, 'Kronikol/plantuml-js-tests/v1.2026.10beta1-f44b054-teavm0.17.0-dev-2');
const url = (dir, page, hash) => 'file:///' + R + '/' + dir + '/' + page + '.html' + (hash ? '#' + hash : '');
async function open(engine, opts) {
  opts = opts || {};
  const browser = await pw[engine].launch({ headless: true });
  const context = await browser.newContext(Object.assign({ viewport: { width: 1280, height: 720 } }, opts.context || {}));
  await context.route(u => /^https?:/.test(u.href), route => {
    const u = route.request().url(), f = u.split('/').pop().split('?')[0];
    const file = path.join(ENGINE, f);
    if (/cdn\.jsdelivr\.net/.test(u) && fs.existsSync(file) && !opts.noEngine)
      return route.fulfill({ status: 200, body: fs.readFileSync(file), headers: { 'content-type': 'text/javascript', 'access-control-allow-origin': '*' } });
    return route.abort();
  });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push('pageerror: ' + e.message));
  page.on('console', m => { if (m.type() === 'error') errors.push('console: ' + m.text().slice(0, 200)); });
  return { browser, context, page, errors };
}
// the report is put in place by its loader: wait for the navigation script's first arrival
async function ready(page) {
  await page.waitForFunction(() => document.documentElement.getAttribute('data-kron-nav') !== null, null, { polling: 100, timeout: 60000 });
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function frames(page, n) { await page.evaluate(n => new Promise(r => { function t() { if (--n <= 0) r(); else requestAnimationFrame(t); } requestAnimationFrame(t); }), n || 3); }
// waits until fn gives the same answer for ms
async function settled(page, fn, arg, ms, max) {
  const t0 = Date.now(); let last = JSON.stringify(await page.evaluate(fn, arg)), since = Date.now();
  while (Date.now() - t0 < (max || 30000)) {
    await sleep(100);
    const now = JSON.stringify(await page.evaluate(fn, arg));
    if (now !== last) { last = now; since = Date.now(); }
    else if (Date.now() - since >= (ms || 700)) return JSON.parse(now);
  }
  return JSON.parse(last);
}
module.exports = { pw, R, url, open, ready, sleep, frames, settled };
// Follows an element's top as each frame paints it: read in a resize observer made in the frame itself, which is told last, after the page's own.
// window.__follow = a selector; window.__log = [[ms, top, scrollY], ...] of the changes
module.exports.follower = () => {
  window.__log = []; window.__follow = window.__follow || null; window.__frames = 0;
  try { window.__follow = sessionStorage.getItem('follow') || null; } catch (e) { }
  function tick() {
    if (document.documentElement) {
      const ro = new ResizeObserver(() => {
        ro.disconnect();
        window.__frames++;
        const e = window.__follow && document.querySelector(window.__follow);
        if (!e) return;
        const t = Math.round(e.getBoundingClientRect().top * 10) / 10, l = window.__log[window.__log.length - 1];
        if (!l || l[1] !== t) window.__log.push([Math.round(performance.now()), t, Math.round(scrollY)]);
      });
      ro.observe(document.documentElement);
    }
    requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);
};
// closes the browser and ends the script, whatever the close does
module.exports.end = async (browser, code) => { await Promise.race([browser.close().catch(() => {}), new Promise(r => setTimeout(r, 5000))]); process.exit(code || 0); };
