// last.js <pages dir> <nth> [engine]: a link to a scenario, left for a tab before anything is drawn, Back, and only then the diagrams are drawn, all at once
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), path = require('path');
const [, , dir, nth, engine] = process.argv, file = f => 'file:///' + path.join(__dirname, '..', dir, f).replace(/\\/g, '/');
(async () => {
  const b = await pw[engine || 'chromium'].launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  const nav = n => p.waitForFunction(n => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > n, n, { polling: 30, timeout: 60000 });
  await p.goto(file('diagrams.html')); await nav(0);
  const sid = await p.locator('details.scenario').nth(+nth).getAttribute('data-stable-id');
  await p.addInitScript(() => {
    const Watch = window.IntersectionObserver, untold = []; let left = false;
    window.IntersectionObserver = class extends Watch { constructor(tell, o) { super((e, w) => { if (left) tell(e, w); else untold.push(() => tell(e, w)); }, o); } };
    window.__left = () => { left = true; untold.splice(0).forEach(t => t()); };
  });
  await p.goto(file('before.html')); await p.goto(file('diagrams.html') + '#sid-' + sid); await nav(0);
  const title = p.locator(`details.scenario[data-stable-id='${sid}'] > summary`), top = () => title.evaluate(s => Math.round(s.getBoundingClientRect().top * 10) / 10);
  const was = await top(); await p.locator('#tab-timeline').click(); await p.waitForTimeout(500); await p.goBack(); await p.waitForTimeout(500);
  const log = await p.evaluate(() => { const L = window.__log = []; addEventListener('scroll', () => L.push('scroll to ' + Math.round(scrollY) + ', held ' + !!window._landing)); const real = window.let_go_of_landing; window.let_go_of_landing = function () { L.push('let go, held ' + !!window._landing); return real.apply(this, arguments); }; window.__left(); });
  await p.waitForFunction(() => { const k = scrollY + '|' + document.documentElement.scrollHeight, n = performance.now(), l = window.__s; if (window._plantumlRendering || !l || l.k !== k) { window.__s = { k, t: n }; return false; } return n - l.t > 1500; }, null, { polling: 100, timeout: 60000 });
  console.log(dir, nth, 'was', was, 'now', await top(), Math.abs(await top() - was) > 2 ? 'OFF' : 'ok', '|', (await p.evaluate(() => window.__log)).join('; ').slice(0, 300)); await b.close();
})().catch(e => { console.log(dir, String(e).slice(0, 200)); process.exit(1); });
