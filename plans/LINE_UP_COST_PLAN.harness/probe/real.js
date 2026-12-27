// every diagram in parts of a report, as the page draws it: its rows, its outline's rows, and what lining up holds a toggle
// back by. node real.js <page> [max diagrams]
const path = require('path'), PW = process.env.PW_PACKAGE || path.join(require('os').homedir(), '.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const { chromium } = require(PW);
(async () => {
  const [file, max = 6] = process.argv.slice(2), b = await chromium.launch(), page = await b.newPage({ viewport: { width: 1400, height: 900 } });
  page.on('pageerror', e => console.log('PAGE ERROR', String(e).slice(0, 160)));
  await page.goto('file:///' + path.resolve(file).replace(/\\/g, '/'));
  await page.waitForSelector('details.feature', { timeout: 60000 });
  await page.evaluate(() => {
    const w = window.__w = { own: 0, outlines: [], n: 0 };
    for (const n of ['_lineUpParts', '_lineUpCheck', '_lineUpPlace']) { const f = window[n]; if (!f) continue; window[n] = function () { const t = performance.now(), r = f.apply(this, arguments); w.own += performance.now() - t; if (n !== '_lineUpParts' || !r) return r; const t1 = performance.now(); return r.then(x => { w.own += performance.now() - t1; return x; }); }; }
    const hook = () => { const p = window.plantuml; if (!p || p.__w) return; const f = p.render; p.render = function (lines, id, o) { if (o && o.aside) w.outlines.push([lines.length, performance.now(), id]); return f.apply(this, arguments); }; p.__w = 1; };
    hook(); setInterval(hook, 5);
  });
  // the longest diagrams, by their source
  const ids = await page.evaluate(n => { document.querySelectorAll('details.feature,details.scenario').forEach(d => d.open = true); return Array.from(document.querySelectorAll("[data-diagram-type='plantuml']")).filter(c => c.clientWidth > 0).map(c => [c.id, (c.getAttribute('data-plantuml') || c.getAttribute('data-plantuml-z') || '').length]).sort((a, b) => b[1] - a[1]).slice(0, n).map(x => x[0]); }, +max);
  for (const id of ids) {
    const r = await page.evaluate(async id => {
      const c = document.getElementById(id), w = window.__w, wait = ms => new Promise(r => setTimeout(r, ms));
      c.scrollIntoView(); if (window._renderDiagramsInContainer) window._renderDiagramsInContainer(c.closest('details.scenario') || document.body);
      const drawn = () => { const p = Array.from(c.querySelectorAll(':scope > .puml-fragment')); return !c._noteRendering && (p.length ? p : [c]).every(b => b.querySelector(':scope > svg')); };
      for (let k = 0; k < 600 && !drawn(); k++) await wait(50); await wait(300);
      const parts = c.querySelectorAll(':scope > .puml-fragment').length; if (parts < 2) return { parts };
      const out = { parts, rows: (c._noteOriginalSource || c.getAttribute('data-plantuml')).split('\n').length, outlines: w.outlines.map(o => o[0]), lined: !!(c._lineUp && c._lineUp.row), toggles: [] };
      for (const s of ['collapsed', 'truncated', 'expanded', 'collapsed', 'truncated', 'expanded']) {
        w.own = 0; w.outlines.length = 0; const before = c.querySelector(':scope > .puml-fragment > svg'), t = performance.now(), r0 = window.__kronikolRender.renders;
        window._setReportDetails(s);
        for (let k = 0; k < 3000 && (!drawn() || document.contains(before)); k++) await wait(5);
        const ms = performance.now() - t; await wait(600);
        out.toggles.push(`${s[0]} own ${w.own.toFixed(0)} of ${ms.toFixed(0)} ms = ${(100 * w.own / ms).toFixed(1)}%, outline rows [${w.outlines.map(o => o[0])}], renders ${window.__kronikolRender.renders - r0}, pass ${c._lineUp ? c._lineUp.pass : '-'}, parts ${c.querySelectorAll(':scope > .puml-fragment').length}`);
      }
      return out;
    }, id);
    if (r.parts < 2) { console.log(id, 'drawn in one'); continue; }
    console.log(`${id}: ${r.parts} parts, ${r.rows} rows, lined up ${r.lined}, first outline rows [${r.outlines}]`); r.toggles.forEach(t => console.log('   ' + t));
  }
  await b.close();
})().catch(e => { console.error(String(e).slice(0, 400)); process.exit(1); });
