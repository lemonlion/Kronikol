// A reload, or a return from another page, while the reader is in the middle or at the foot of a tall diagram.
// node tall.js --engine chromium [--page diagrams.html] [--ways reload,leave] [--at 0.25,0.5,0.85]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, args.dir || 'pages', f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 50, timeout: 60000 });
const still = (p, ms = 900) => p.waitForFunction(ms => {
  const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still;
  if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms;
}, ms, { polling: 100, timeout: 60000 });
// what the reader sees in the middle of the window: the scenario, and the text nearest the middle
const seen = p => p.evaluate(() => {
  const y = innerHeight / 2, s = [...document.querySelectorAll('details.scenario')].find(s => { const r = s.getBoundingClientRect(); return r.top <= y && r.bottom > y; });
  if (!s) return { scenario: 'no scenario (' + Math.round(scrollY) + ' of ' + Math.round(document.documentElement.scrollHeight - innerHeight) + ')' };
  let best = null; for (const t of s.querySelectorAll('svg text')) { const r = t.getBoundingClientRect(), d = Math.abs((r.top + r.bottom) / 2 - y); if (t.textContent.trim().length > 3 && r.height && (!best || d < best.d)) best = { d, text: t.textContent.trim().slice(0, 26), top: Math.round(r.top) }; }
  return { scenario: s.querySelector('summary').textContent.trim().slice(0, 11), text: best && best.text, top: best && best.top, saved: JSON.stringify((((history.state || {}).kronikol || {}).scroll) || null) };
});
async function once(browser, way, part) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage();
  try {
    await p.goto(file('before.html')); await p.goto(file(args.page || 'diagrams.html')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
    if (args.sid) {
      const sid = await p.locator('details.scenario').nth(+(args.n || 2)).getAttribute('data-stable-id');
      await p.goto(file('before.html')); await p.goto(file(args.page) + '#sid-' + sid); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
    }
    await p.mouse.click(4, 400);
    // the tallest of the first diagrams, brought near and drawn, then its given part to the middle of the window
    const n = +(args.n || 2); const box = p.locator('.plantuml-browser').nth(n);
    await box.evaluate(b => b.scrollIntoView()); await p.waitForFunction(n => !!document.querySelectorAll('.plantuml-browser')[n].querySelector('svg'), n, { polling: 100, timeout: 60000 }); await still(p);
    const h = await box.evaluate((b, part) => { const r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height * part - innerHeight / 2); return Math.round(r.height); }, part);
    await still(p); await p.waitForTimeout(400);
    const a = await seen(p);
    if (way === 'reload') await p.reload(); else { await p.goto(file('other.html')); await p.goBack(); }
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
    // the picture itself, not only a page that stands still: on a busy machine the engine can take seconds to start
    const t0 = Date.now(); let drew = 'never drawn';
    try { await p.waitForFunction(n => !!document.querySelectorAll('.plantuml-browser')[n].querySelector('svg'), n, { polling: 100, timeout: 40000 }); drew = 'drawn after ' + (Date.now() - t0) + ' ms'; } catch (e) { }
    await still(p, 1500);
    const b = await seen(p);
    return `${way} at ${part} of ${h} px: was ${a.scenario} "${a.text}" @${a.top} | came back to ${b.scenario} "${b.text}" @${b.top}${a.scenario === b.scenario && a.text === b.text ? '  OK' + (Math.abs(a.top - b.top) > 2 ? ' but ' + (b.top - a.top) + ' px off' : '') : '  WRONG PLACE'} ${drew}`;
  } catch (e) { return way + ' ' + part + ' ' + String(e).split('\n')[0]; } finally { await ctx.close().catch(() => { }); }
}
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  const jobs = (args.ways || 'reload,leave').split(',').flatMap(w => (args.at || '0.25,0.5,0.85').split(',').map(x => [w, +x]));
  const out = await Promise.all(jobs.map(([w, x]) => once(browser, w, x)));
  for (const o of out) console.log(args.engine.padEnd(8), o); await browser.close();
})();
