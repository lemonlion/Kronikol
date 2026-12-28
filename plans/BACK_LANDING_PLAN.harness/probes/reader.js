// The reader moves right after a landing, while the diagrams above it are still being drawn: nothing pulls them back.
// node reader.js --engine chromium --page diagrams.both.html
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20, timeout: 60000 });
const still = (p, ms = 1200) => p.waitForFunction(ms => { const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still; if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms; }, ms, { polling: 100, timeout: 60000 });
const top = p => p.evaluate(() => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith('Scenario 12')); return Math.round(s.getBoundingClientRect().top); });
async function once(browser, what) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage(), url = file(args.page);
  try {
    await p.goto(file('before.html')); await p.goto(url); await settled(p); await p.mouse.click(4, 400);
    const sid = await p.evaluate(() => [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith('Scenario 12')).getAttribute('data-stable-id'));
    await p.goto(file('before.html')); await p.goto(url + '#sid-' + sid); await settled(p); await p.mouse.move(640, 500);
    const a = await top(p); let want;
    if (what === 'wheel') { await p.mouse.wheel(0, 900); want = 'the wheel took it up by 900'; }
    if (what === 'key') { await p.keyboard.press('PageDown'); want = 'PageDown took it up a page'; }
    if (what === 'found') { await p.evaluate(() => { const s = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith('Scenario 05')); s.scrollIntoView(); window.__found = s; }); want = 'scenario 05 on screen'; }
    if (what === 'back') { await p.goBack(); return `back: ${await p.title()}`; }
    await p.waitForTimeout(250); const b = await top(p); await still(p); const c = await top(p);
    const f = what === 'found' ? await p.evaluate(() => Math.round(window.__found.getBoundingClientRect().top)) : null;
    return `${what}: title at ${a}, after it ${b}, once drawn ${c}${f !== null ? ', scenario 05 at ' + f : ''}  ${Math.abs(c - a) < 40 ? 'PULLED BACK' : 'not pulled back'} (${want})`;
  } catch (e) { return what + ' ' + String(e).split('\n')[0]; } finally { await ctx.close().catch(() => { }); }
}
(async () => { const browser = await pw[args.engine].launch({ headless: true });
  for (const o of await Promise.all(['wheel', 'key', 'found', 'back'].map(w => once(browser, w)))) console.log(args.engine.padEnd(8), args.page.padEnd(20), o); await browser.close(); })();
