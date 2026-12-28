// What a key press costs the page's position keeping, released against prototype, on a report of 2,000 scenarios.
// node cost.js --engine chromium [--page big.html]   The two builds take turns, so a busy machine weighs on both alike.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const q = (a, f) => { a = [...a].sort((x, y) => x - y); return a[Math.min(a.length - 1, Math.floor(a.length * f))]; };
const say = a => `median ${q(a, .5).toFixed(2)}  p90 ${q(a, .9).toFixed(2)}  max ${q(a, 1).toFixed(2)}`;
(async () => {
  const browser = await pw[args.engine].launch({ headless: true }), pages = {};
  for (const b of ['rel', 'proto']) {
    const p = pages[b] = await (await browser.newContext({ viewport: { width: 1280, height: 900 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages-' + b, args.page || 'big.html').replace(/\\/g, '/'));
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
    // one feature open and the reader some way down it
    await p.evaluate(() => { const f = document.querySelectorAll('details.feature')[50]; f.open = true; f.querySelectorAll('details.scenario')[8].scrollIntoView(); });
    await p.waitForTimeout(700);
  }
  const all = { rel: {}, proto: {} };
  for (let round = 0; round < 5; round++) for (const b of round % 2 ? ['proto', 'rel'] : ['rel', 'proto']) {
    const got = await pages[b].evaluate(async () => {
      const key = () => { const t = performance.now(); window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Shift', bubbles: true })); return performance.now() - t; };
      const s = document.querySelectorAll('details.scenario')[0], out = { first: [], still: [], changed: [], layout: [] };
      document.body.offsetHeight;
      out.first.push(key());                                              // the first press after a while
      for (let i = 0; i < 20; i++) out.still.push(key());                 // the next ones, nothing changed
      for (let i = 0; i < 10; i++) { s.parentElement.style.paddingTop = (i % 2) + 'px'; const t = performance.now(); document.body.offsetHeight; out.layout.push(performance.now() - t); }
      for (let i = 0; i < 10; i++) { s.parentElement.style.paddingTop = (i % 2) + 'px'; out.changed.push(key()); }   // the page changed since
      await new Promise(r => setTimeout(r, 1100));
      return out;
    });
    for (const k in got) (all[b][k] = all[b][k] || []).push(...got[k]);
  }
  for (const k of ['first', 'still', 'changed', 'layout']) for (const b of ['rel', 'proto']) console.log(args.engine.padEnd(8), (args.page || 'big.html').padEnd(14), k.padEnd(8), b.padEnd(6), say(all[b][k]), 'ms');
  await browser.close();
})().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
