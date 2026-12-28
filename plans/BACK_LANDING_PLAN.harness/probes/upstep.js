// One wheel step up from a jump into undrawn scenarios, traced: what grew, and did the browser make up for it?
// node upstep.js --engine firefox --pages diagrams.rel.html,diagrams.pad.html --runs 4
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const still = (p, ms) => p.waitForFunction(ms => { const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still; if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms; }, ms, { polling: 60, timeout: 40000 }).catch(() => { });
async function once(browser, page) {
  const p = await (await browser.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  try {
    await p.goto('file:///' + path.join(__dirname, 'pages', page).replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
    await still(p, 700); await p.mouse.move(640, 450);
    await p.evaluate(() => document.querySelectorAll('details.scenario')[14].scrollIntoView()); await still(p, 1500);
    await p.evaluate(() => {
      const all = [...document.querySelectorAll('details.scenario')], T = window.__T = [], t0 = performance.now(); let last = '';
      // the scenario in the middle, and every scenario's height: written down whenever any of it changes
      const mid = document.elementsFromPoint(innerWidth / 2, innerHeight / 2 + 60).map(e => e.closest('details.scenario')).find(Boolean); window.__mid = mid;
      (function tick() { const hs = all.map(s => Math.round(s.getBoundingClientRect().height)), row = { t: Math.round(performance.now() - t0), y: Math.round(scrollY), mid: Math.round(mid.getBoundingClientRect().top), hs }; const k = row.y + '|' + row.mid + '|' + hs.join(); if (k !== last) { T.push(row); last = k; } requestAnimationFrame(tick); })();
    });
    await p.mouse.wheel(0, -350); await p.waitForTimeout(600); await still(p, 1200);
    const T = await p.evaluate(() => ({ T: window.__T, name: window.__mid.querySelector('summary').textContent.trim().slice(0, 11), all: [...document.querySelectorAll('details.scenario')].indexOf(window.__mid) }));
    const out = []; for (let i = 1; i < T.T.length; i++) { const a = T.T[i - 1], b = T.T[i], grew = b.hs.map((h, k) => h !== a.hs[k] ? `${k + 1}:${a.hs[k]}>${h}` : '').filter(Boolean).join(' '); if (grew) out.push(`+${b.t} ms y ${a.y}>${b.y}, the middle one ${a.mid}>${b.mid}, ${grew}`); }
    const f = T.T[0], l = T.T[T.T.length - 1];
    return `${page} scenario in the middle ${T.all + 1}: top ${f.mid} > ${l.mid} for a wheel of 350${out.length ? '\n        ' + out.slice(0, 8).join('\n        ') : ''}`;
  } catch (e) { return page + ' ' + String(e).split('\n')[0]; } finally { await p.close(); }
}
(async () => { const browser = await pw[args.engine].launch({ headless: true });
  for (let r = 0; r < +(args.runs || 3); r++) for (const page of args.pages.split(',')) console.log(args.engine.padEnd(8), await once(browser, page)); await browser.close(); })().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
