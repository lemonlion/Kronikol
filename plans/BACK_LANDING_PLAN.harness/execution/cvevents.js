// cvevents.js --page <report> [--engine e]   which scenarios the browser says it has laid out (contentvisibilityautostatechange), against those whose noted height is that of an open one once all are closed
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').resolve(args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine || 'chromium'].launch(), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  // on the document, with the first listener the report's own scripts put there (document.open drops what was there before)
  await p.addInitScript(() => { window.__ev = []; const add = EventTarget.prototype.addEventListener;
    const hear = e => { const s = e.target; if (s.classList && s.classList.contains('scenario')) { window.__ev.push([s.id, e.skipped ? 1 : 0, s.open ? 1 : 0]); if (!e.skipped) s.__drawn = true; } };
    EventTarget.prototype.addEventListener = function () { if (this === document) add.call(document, 'contentvisibilityautostatechange', hear, true); return add.apply(this, arguments); }; });
  await p.goto(url); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 }); await p.waitForTimeout(600);
  const out = await p.evaluate(async () => {
    const painted = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), root = document.documentElement;
    const press = (n, up) => [...document.querySelectorAll('.fold-btn[data-fold="' + n + '"]')].find(b => b.classList.contains('fold-expand') === up).click();
    const sum = () => { const e = window.__ev.splice(0), n = (s, o) => e.filter(x => x[1] === s && x[2] === o).length; return `laid out open ${n(0, 1)} closed ${n(0, 0)}, skipped open ${n(1, 1)} closed ${n(1, 0)}`; };
    const res = { support: 'oncontentvisibilityautostatechange' in window, load: sum() };
    press('scenarios', true); for (let i = 0; i < 6; i++) await painted(); res.expanded = sum();
    for (let i = 0; i < 12; i++) { scrollBy(0, innerHeight * .9); await painted(); await painted(); } for (let i = 0; i < 6; i++) await painted(); res.scrolled = sum();
    const all = [...document.querySelectorAll('details.scenario')]; all.forEach(s => s.removeAttribute('open')); for (let i = 0; i < 4; i++) await painted();
    const tall = all.filter(s => s.getBoundingClientRect().height > 60), drawn = all.filter(s => s.__drawn);
    res.closed = `${all.length} scenarios, ${tall.length} count at more than a line, ${drawn.length} said to be laid out, ${tall.filter(s => !s.__drawn).length} tall ones not said`; return res;
  });
  console.log((args.engine || 'chromium').padEnd(9), JSON.stringify(out)); await b.close();
})().catch(e => { console.log('ERROR', String(e).slice(0, 300)); process.exit(1); });
