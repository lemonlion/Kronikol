// Two rows of one outline linked one after the other, then Back: which row is chosen?   node rows2.js --engine chromium --page <file>
// (the review's older fault: Back between two rows of one outline)
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = (p, n) => p.waitForFunction(n => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 50, timeout: 60000 });
const count = p => p.evaluate(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10));
(async () => {
  const b = await pw[args.engine || 'chromium'].launch({ headless: true }), p = await b.newPage({ viewport: { width: 1280, height: 800 } });
  await p.goto('file:///' + path.resolve(args.page).replace(/\\/g, '/')); await settled(p, 0); await p.mouse.click(4, 400);
  const sids = await p.evaluate(() => [...new Set([...document.querySelectorAll('tr[data-stable-id]')].map(t => t.getAttribute('data-stable-id')))]);
  const chosen = () => p.evaluate(() => [...document.querySelectorAll('tr[data-stable-id].row-active, tr[data-stable-id][aria-selected="true"], tr[data-stable-id].active')].map(t => t.getAttribute('data-stable-id')).join(',') || [...document.querySelectorAll('tr[data-stable-id]')].filter(t => /active|selected/.test(t.className)).map(t => t.getAttribute('data-stable-id') + ':' + t.className).join(','));
  for (const s of sids.slice(0, 2)) { const n = await count(p); await p.evaluate(s => window.kronikol_nav.go({ anchor: 'sid-' + s }), s); await settled(p, n); console.log('went to', s, 'address', await p.evaluate(() => location.hash), 'chosen', await chosen()); }
  const n = await count(p); await p.goBack(); await settled(p, n); console.log('Back: address', await p.evaluate(() => location.hash), 'chosen', await chosen());
  await b.close();
})().catch(e => { console.log(String(e).split('\n')[0]); process.exit(1); });
