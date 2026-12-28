// A reader goes up through scenarios whose diagrams are not drawn yet: how far does what they read move while they do nothing?
// node upward.js --engine chromium --pages diagrams.rel.html,diagrams.pad.html [--steps 9]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const still = (p, ms) => p.waitForFunction(ms => { const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still; if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms; }, ms, { polling: 60, timeout: 30000 }).catch(() => { });
async function once(browser, page) {
  const p = await (await browser.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  await p.goto('file:///' + path.join(__dirname, 'pages', page).replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
  await still(p, 700); await p.mouse.move(640, 450);
  // into the middle of the report, where nothing is drawn, then up with the wheel
  await p.evaluate(() => { const s = document.querySelectorAll('details.scenario')[14]; s.scrollIntoView(); }); await still(p, 900);
  const moves = [], drew = []; const first = await p.evaluate(() => document.querySelectorAll('.plantuml-browser svg').length);
  for (let i = 0; i < +(args.steps || 9); i++) {
    const d0 = await p.evaluate(() => document.querySelectorAll('.plantuml-browser svg').length); await p.mouse.wheel(0, -350); await p.waitForTimeout(250);
    const a = await p.evaluate(() => { window.__read = document.elementsFromPoint(innerWidth / 2, innerHeight / 2 + 60).map(e => e.closest('svg text, details.scenario > summary, .example-diagrams > summary, .scenario-steps *') || e).find(e => e && e !== document.body && e !== document.documentElement); return window.__read ? window.__read.getBoundingClientRect().top : null; });
    await still(p, 900);
    const b = await p.evaluate(() => window.__read && window.__read.isConnected && window.__read.getClientRects().length ? window.__read.getBoundingClientRect().top : null);
    const d1 = await p.evaluate(() => document.querySelectorAll('.plantuml-browser svg').length); drew.push(d1 - d0); moves.push(a === null || b === null ? '?' : Math.round(b - a));
  }
  const n = moves.filter(m => m !== '?' && Math.abs(m) > 3);
  return `${page.padEnd(20)} moved ${n.length} of ${moves.length} times, ${n.reduce((s, m) => s + Math.abs(m), 0)} px in all: ${moves.join(' ')}   drawn before the first step ${first}, in each step ${drew.join(' ')}`;
}
(async () => { const browser = await pw[args.engine].launch({ headless: true });
  for (const o of await Promise.all(args.pages.split(',').map(x => once(browser, x)))) console.log(args.engine.padEnd(8), o); await browser.close(); })().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
