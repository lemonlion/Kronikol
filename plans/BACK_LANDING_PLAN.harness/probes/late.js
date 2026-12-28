// A place that moves under a still scroll after its note was taken: what does the page bring the reader back to?
// node late.js --engine webkit --page base.html [--ways press,back,reload,leave,tab] [--runs 3] [--wait 1500]
// The page is scrolled as a reader does (the wheel), left alone until the note is written, then a scenario above the
// window is opened, so everything below it moves by its height. WebKit moves the page; the others move the scroll.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
const url = file(args.page || 'base.html'), before = file('before.html');
const count = p => p.evaluate(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10));
const settled = (p, n) => p.waitForFunction(n => !window.kronikol_nav || parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 100, timeout: 60000 });
const act = async (p, f) => { const n = await count(p); await f(); await settled(p, n); };
const still = (p, ms = 500) => p.waitForFunction(ms => {
  const el = window.__ref || document.body, k = scrollY + '|' + el.getBoundingClientRect().top + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still;
  if (!l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms;
}, ms, { polling: 100, timeout: 60000 });
// the scenario card in the middle of the window, by its stable id, and where its top stands
const mid = p => p.evaluate(() => {
  const s = [...document.querySelectorAll('details.scenario')].find(s => { const r = s.getBoundingClientRect(); return r.height && r.top <= innerHeight * 0.55 && r.bottom > innerHeight * 0.55; })
    || [...document.querySelectorAll('details.scenario')].find(s => s.getBoundingClientRect().top > innerHeight * 0.4);
  window.__ref = s; return { sid: s.getAttribute('data-stable-id'), name: s.querySelector('summary').textContent.trim().slice(0, 14), top: s.getBoundingClientRect().top, y: scrollY };
});
const topOf = (p, sid) => p.evaluate(sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`); return { top: s.getBoundingClientRect().top, y: scrollY }; }, sid);
// opens the nearest closed scenario wholly above the window
const grow = p => p.evaluate(() => {
  const y0 = scrollY, all = [...document.querySelectorAll('details.scenario')].filter(s => !s.open && s.getBoundingClientRect().height && s.getBoundingClientRect().bottom < -60);
  const s = all[all.length - 1], h = s.getBoundingClientRect().height; s.open = true; return { name: s.querySelector('summary').textContent.trim().slice(0, 14), was: h };
});
async function once(browser, way) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage();
  try {
    await p.goto(before); await p.goto(url);
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0);
    await p.mouse.click(4, 400);
    await p.evaluate(() => document.querySelectorAll('details.feature').forEach(f => f.open = true));
    if (way === 'back') {   // a second entry to be left by the browser's own Back
      const link = p.locator('details.scenario', { hasText: 'Scenario 03.2' }).first().locator(':scope > summary a.scenario-link');
      await link.scrollIntoViewIfNeeded(); await still(p); await act(p, () => link.click());
    }
    await p.mouse.move(640, 400);
    for (let i = 0; i < 6; i++) { await p.mouse.wheel(0, 500); await p.waitForTimeout(60); }
    await still(p); await mid(p); await still(p, 700);
    // the note is taken once more by one last turn of the wheel, and written: from here the page is not scrolled
    await p.mouse.wheel(0, 60);
    await p.waitForTimeout(380);
    const g = await grow(p);
    if (way !== 'press' && way !== 'tab') { await p.waitForTimeout(+(args.wait || 1500)); }
    const at = await mid(p);
    if (way === 'press') { await act(p, () => p.locator('#tab-timeline').click()); await act(p, () => p.goBack()); }
    if (way === 'tab') { await act(p, () => p.locator('#tab-timeline').click()); await act(p, () => p.locator('#tab-features').click()); }
    if (way === 'back') { await act(p, () => p.goBack()); await act(p, () => p.goForward()); }
    if (way === 'reload') { await p.reload(); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0); }
    if (way === 'leave') { await p.goto(file('other.html')); await p.goBack(); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0); }
    // read once the page has arrived, and again a while later
    const now = await topOf(p, at.sid); await p.waitForTimeout(600); const later = await topOf(p, at.sid);
    return { way, grew: g.name, ref: at.name, off: +(now.top - at.top).toFixed(1), later: +(later.top - at.top).toFixed(1), y: [at.y, now.y, later.y].map(Math.round).join(' > ') };
  } catch (e) { return { way, error: String(e).split('\n')[0].slice(0, 200) }; }
  finally { await ctx.close().catch(() => { }); }
}
(async () => {
  const ways = (args.ways || 'press,back,reload,leave,tab').split(',');
  const browser = await pw[args.engine || 'webkit'].launch({ headless: true });
  const all = await Promise.all(ways.map(async w => { const out = []; for (let i = 0; i < +(args.runs || 3); i++) out.push(await once(browser, w)); return out; }));
  for (const rs of all) console.log(`${args.engine} ${args.page} ${rs[0].way.padEnd(6)} off ${rs.map(r => r.error || r.off).join(', ')} | 0.6 s later ${rs.map(r => r.error ? '-' : r.later).join(', ')} | y ${rs.map(r => r.y).join('; ')}`);
  await browser.close();
})();
