// A page whose address names an element of its own (#scenario-<slug>, as a failure cluster's link and a scenario's link
// button write): the browser scrolls to that element by itself as it loads. Does the reader's place survive a reload,
// and does the landing of the link itself hold?
// node fragment.js --engine chromium --pages pages-rel
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = (f, h) => 'file:///' + path.join(__dirname, args.pages, f).replace(/\\/g, '/') + (h || '');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 90000 });
const top = (p, n) => p.evaluate(n => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes(n)); return Math.round(s.getBoundingClientRect().top); }, n);
(async () => {
  const b = await pw[args.engine].launch({ headless: true });
  const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  // every feature open, so a scenario further on can be read after the link's
  await p.goto(file('long60-open.html')); await settled(p);
  const id = await p.evaluate(() => [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario 10.2')).id);
  await p.goto(file('before.html')); await p.goto(file('long60-open.html', '#' + id)); await settled(p); await p.waitForTimeout(700);
  const landed = await top(p, 'Scenario 10.2');
  const held = await p.evaluate(() => (typeof _landing === 'undefined' ? 'no such thing' : _landing ? 'held' : 'let go'));
  await p.mouse.click(4, 400);
  await p.evaluate(() => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario 30.2')); s.scrollIntoView(); });
  await p.waitForTimeout(700); const was = await top(p, 'Scenario 30.2');
  await p.reload(); await settled(p); await p.waitForTimeout(700);
  const now = await top(p, 'Scenario 30.2'), after = await p.evaluate(() => (typeof _landing === 'undefined' ? '' : _landing ? ', held' : ', let go'));
  await p.goto(file('other.html')); await p.goBack(); await settled(p); await p.waitForTimeout(700);
  const back = await top(p, 'Scenario 30.2');
  console.log(args.engine.padEnd(8), args.pages.padEnd(12), `#${id}: the link's scenario at ${landed} (${held}); read 30.2 at ${was}; after a reload ${now}${Math.abs(now - was) > 2 ? ' WRONG' : ' ok'}${after}; after a return ${back}${Math.abs(back - was) > 2 ? ' WRONG' : ' ok'}`);
  await b.close();
})().catch(e => { console.log(args.engine, args.pages, String(e).split('\n')[0]); process.exit(1); });
