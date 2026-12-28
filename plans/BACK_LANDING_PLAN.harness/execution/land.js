// A landing followed over time: a reload, a return and a #sid- link onto a scenario's title with undrawn diagrams above it.
// node land.js --engine webkit [--page diagrams.html] [--name 12]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, args.dir || 'pages', f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const still = (p, ms = 1200) => p.waitForFunction(ms => {
  const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still;
  if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms;
}, ms, { polling: 100, timeout: 60000 });
const N = args.name || '12', LABEL = `Scenario ${N}`;
const top = p => p.evaluate(l => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)); return Math.round(s.getBoundingClientRect().top); }, LABEL);
// the title's top at the arrival and every 400 ms for four seconds, then once the page is still
async function follow(p) {
  await p.evaluate(l => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)); const P = window.__painted = [];
    (function tick() { requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = () => { const t = Math.round(s.getBoundingClientRect().top); if (P[P.length - 1] !== t) P.push(t); tick(); }; c.port2.postMessage(0); }); })(); }, LABEL);
  await p.waitForTimeout(2500); await still(p); return p.evaluate(() => window.__painted);
}
const squeeze = a => a.filter((v, i) => i === 0 || v !== a[i - 1]).join(' > ');
async function once(browser, way) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage(), url = file(args.page || 'diagrams.html');
  try {
    await p.goto(file('before.html')); await p.goto(url); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
    if (way === 'link') {
      const sid = await p.evaluate(l => [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)).getAttribute('data-stable-id'), LABEL);
      await p.goto(file('before.html')); await p.goto(url + '#sid-' + sid); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
      return `${way}: title at ${squeeze(await follow(p))}`;
    }
    if (way === 'back') {   // a Back inside the page, while the diagrams above the place are still to be drawn
      const [sid, far] = await p.evaluate(l => { const all = [...document.querySelectorAll('details.scenario')], i = all.findIndex(s => s.querySelector('summary').textContent.trim().startsWith(l)); return [all[i], all[i > all.length / 2 ? 0 : all.length - 1]].map(s => s.getAttribute('data-stable-id')); }, LABEL);
      await p.goto(file('before.html')); await p.goto(url + '#sid-' + sid); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
      const was = await top(p), n = await p.evaluate(() => +document.documentElement.getAttribute('data-kron-nav')), left = await p.evaluate(() => document.querySelectorAll('.plantuml-browser svg').length);
      await p.evaluate(s => { location.hash = '#sid-' + s; }, far); await p.waitForFunction(n => +document.documentElement.getAttribute('data-kron-nav') > n, n, { polling: 30, timeout: 60000 });
      await p.goBack(); await p.waitForFunction(n => +document.documentElement.getAttribute('data-kron-nav') > n + 1, n, { polling: 30, timeout: 60000 });
      const f = await follow(p); return `${way}: title was at ${was} (${left} drawn by then), came back at ${squeeze(f)}  ${Math.abs(f[f.length - 1] - was) > 2 ? 'ENDS ' + (f[f.length - 1] - was) + ' px OFF' : 'ok'}`;
    }
    // the title 60 px below the bar, everything drawn and still
    await p.evaluate(l => [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)).scrollIntoView(), LABEL);
    await still(p);
    for (let i = 0; i < 3; i++) { await p.evaluate(l => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)); const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect(); scrollBy(0, s.getBoundingClientRect().top - bar.height - 60); }, LABEL); await still(p); }
    await p.waitForTimeout(300); const was = await top(p);
    if (way === 'reload') await p.reload(); else { await p.goto(file('other.html')); await p.goBack(); }
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
    const f = await follow(p); return `${way}: title was at ${was}, came back at ${squeeze(f)}  ${Math.abs(f[f.length - 1] - was) > 2 ? 'ENDS ' + (f[f.length - 1] - was) + ' px OFF' : 'ok'}`;
  } catch (e) { return way + ' ' + String(e).split('\n')[0]; } finally { await ctx.close().catch(() => { }); }
}
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  for (const o of await Promise.all((args.ways || 'reload,leave,link').split(',').map(w => once(browser, w)))) console.log(args.engine.padEnd(8), o);
  await browser.close();
})();
