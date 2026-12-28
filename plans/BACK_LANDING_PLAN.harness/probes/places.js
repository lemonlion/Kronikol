// Where does the page bring a reader back to, once everything it drew has settled?
// node places.js --engine webkit --page diagrams.html [--ways press,back,reload,leave,tab] [--runs 2] [--wheel 1500]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
const url = file(args.page || 'diagrams.html');
const count = p => p.evaluate(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10));
const settled = (p, n) => p.waitForFunction(n => !window.kronikol_nav || parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 50, timeout: 60000 });
const act = async (p, f) => { const n = await count(p); await f(); await settled(p, n); };
// still: the scroll, the page's height and the reference hold for ms, and nothing is being drawn
const still = (p, ms = 700) => p.waitForFunction(ms => {
  const el = window.__ref, k = scrollY + '|' + (el ? el.getBoundingClientRect().top : 0) + '|' + document.documentElement.scrollHeight + '|' + !!window._plantumlRendering, now = performance.now(), l = window.__still;
  if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms;
}, ms, { polling: 100, timeout: 60000 });
// what is under the bar in the middle of the window: the element the reader is at, by its nearest addressed ancestor
const ref = p => p.evaluate(() => {
  const s = [...document.querySelectorAll('details.scenario')].filter(s => { const r = s.getBoundingClientRect(); return r.height && r.bottom > 200 && r.top < innerHeight; });
  const el = s[s.length > 1 ? 1 : 0]; window.__ref = el;
  return { sid: el.getAttribute('data-stable-id'), name: el.querySelector('summary').textContent.trim().slice(0, 14), top: el.getBoundingClientRect().top, y: scrollY,
    saved: history.state && history.state.kronikol && history.state.kronikol.scroll };
});
const topOf = (p, sid) => p.evaluate(sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`); window.__ref = s; return { top: s.getBoundingClientRect().top, y: scrollY }; }, sid);
async function once(browser, way) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage();
  try {
    await p.goto(file('before.html')); await p.goto(url);
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0);
    await p.mouse.click(4, 400);
    if (way === 'back') { await act(p, () => p.locator('#tab-timeline').click()); await act(p, () => p.locator('#tab-features').click()); }
    await p.mouse.move(640, 400);
    await p.evaluate(() => { window.__wheels = 0; addEventListener('wheel', () => { window.__wheels++; }, { passive: true }); });
    const total = +(args.wheel || 3000), step = +(args.step || 500); let sent = 0;
    for (let y = 0; y < total; y += step) { await p.mouse.wheel(0, step); sent++; await p.waitForTimeout(+(args.gap || 50)); }
    // every turn of the wheel has reached the page before anything is read
    await p.waitForFunction(n => window.__wheels >= n, sent, { polling: 50, timeout: 60000 });
    await still(p, 1200); const at = await ref(p); await still(p);
    const t0 = Date.now();
    if (way === 'press') { await act(p, () => p.locator('#tab-timeline').click()); await act(p, () => p.goBack()); }
    if (way === 'tab') { await act(p, () => p.locator('#tab-timeline').click()); await act(p, () => p.locator('#tab-features').click()); }
    if (way === 'back') { await act(p, () => p.goBack()); await act(p, () => p.goForward()); }
    if (way === 'reload') { await p.reload(); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0); }
    if (way === 'leave') { await p.goto(file('other.html')); await p.goBack(); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0); }
    const now = await topOf(p, at.sid); await still(p); const end = await topOf(p, at.sid);
    return { way, at, now, end, off: Math.round(now.top - at.top), later: Math.round(end.top - at.top) };
  } catch (e) { return { way, error: String(e).split('\n')[0].slice(0, 160) }; }
  finally { await ctx.close().catch(() => { }); }
}
(async () => {
  const ways = (args.ways || 'press,back,reload,leave,tab').split(',');
  const browser = await pw[args.engine || 'webkit'].launch({ headless: true });
  const all = await Promise.all(ways.map(async w => { const out = []; for (let i = 0; i < +(args.runs || 2); i++) out.push(await once(browser, w)); return out; }));
  for (const rs of all) console.log(`${(args.engine || 'webkit').padEnd(8)} ${(args.page || '').padEnd(20)} ${rs[0].way.padEnd(6)} arrives off by ${rs.map(r => r.error || r.off).join(', ')} | settled off by ${rs.map(r => r.error ? '-' : r.later).join(', ')} | y ${rs.map(r => r.error ? '' : [r.at.y, r.now.y, r.end.y].map(Math.round).join('>')).join('; ')} | ref ${rs[0].at && rs[0].at.name + ' ' + Math.round(rs[0].at.top)}${args.v ? ' saved ' + JSON.stringify(rs[0].at && rs[0].at.saved) : ''}`);
  await browser.close();
})();
