// The issue's case, forced: the place moves under a still scroll after its note, and a real press leaves it within the second.
// node press.js --engine webkit --page report.html [--runs 3]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
const count = p => p.evaluate(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10));
const settled = (p, n) => p.waitForFunction(n => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 50, timeout: 60000 });
const act = async (p, f) => { const n = await count(p); await f(); await settled(p, n); };
const still = (p, ms = 700) => p.waitForFunction(ms => { const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still; if (!l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms; }, ms, { polling: 60, timeout: 60000 });
async function once(browser) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage();
  try {
    await p.goto(file('before.html')); await p.goto(file(args.page)); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p, 0);
    await p.mouse.click(4, 400);
    await p.evaluate(() => document.querySelectorAll('details.feature').forEach(f => f.open = true));
    // a scenario's card across the foot of the bar, its title out of sight behind it, and the page still and noted
    await p.evaluate(() => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.textContent.includes('Scenario 08.1')); s.scrollIntoView(); }); await still(p);
    const line = await p.evaluate(() => document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().height);
    await p.evaluate(line => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.textContent.includes('Scenario 08.1')); scrollBy(0, s.getBoundingClientRect().bottom - line + 6); }, line);
    await p.waitForFunction(() => { const k = history.state && history.state.kronikol && history.state.kronikol.scroll; return !!k && k.y === Math.round(scrollY); }, null, { polling: 30, timeout: 10000 });
    const at = await p.evaluate(() => {
      const all = [...document.querySelectorAll('details.scenario')], s = all.find(s => s.textContent.includes('Scenario 08.1')), ref = all.find(s => s.textContent.includes('Scenario 08.3'));
      const y0 = scrollY, t0 = ref.getBoundingClientRect().top; s.open = true; s.getBoundingClientRect();
      window.__ref = ref; window.__moved = ref.getBoundingClientRect().top - t0; window.__dy = scrollY - y0;
      addEventListener('pointerdown', () => { window.__at = { top: ref.getBoundingClientRect().top, y: scrollY, noted: JSON.stringify(history.state.kronikol.scroll) }; }, { capture: true, once: true });
      return { moved: window.__moved, scrolled: window.__dy };
    });
    await act(p, () => p.locator('#tab-timeline').click());
    const press = await p.evaluate(() => window.__at);
    await act(p, () => p.goBack());
    const land = await p.evaluate(() => window.__ref.getBoundingClientRect().top);
    return { moved: at.moved, off: Math.round((land - press.top) * 10) / 10 };
  } catch (e) { return { error: String(e).split('\n')[0].slice(0, 140) }; } finally { await ctx.close().catch(() => { }); }
}
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  const out = await Promise.all([...Array(+(args.runs || 3))].map(() => once(browser)));
  console.log(`${args.engine.padEnd(8)} ${args.page.padEnd(20)} the place moved ${out.map(o => o.error || Math.round(o.moved)).join(', ')} px; Back lands off by ${out.map(o => o.error ? '-' : o.off).join(', ')} px`);
  await browser.close();
})();
