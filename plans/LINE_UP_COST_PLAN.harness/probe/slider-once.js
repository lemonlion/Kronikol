// What a toggle of a diagram in parts would take if its one slider were made again once, after its last part, not once a part.
// Two copies of a page in one browser, toggled in turn. node slider-once.js <plain page> <seconds>
const { open, med, chromium } = require('./lib.js'), fs = require('fs'), os = require('os'), path = require('path');
const [file, secs] = process.argv.slice(2);
(async () => {
  const was = "requestAnimationFrame(function() { if (window._addZoomButton) window._addZoomButton(el); });";
  const html = fs.readFileSync(file, 'utf8'); if (html.split(was).length !== 2) throw new Error('the call is there ' + (html.split(was).length - 1) + ' times');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'k234-')), once = path.join(dir, 'once.html');
  fs.writeFileSync(once, html.replace(was, () => "var waits = el._kPaintOwner && el._kPaintOwner._kPaintWaits; if (!(waits > 1)) " + was));
  const browser = await chromium.launch(), a = await open(file, { browser, width: 1920, height: 1080 }), b = await open(once, { browser, width: 1920, height: 1080, probe: false }), rows = [];
  for (const s of ['collapsed', 'truncated']) { await a.toggle(s); await b.toggle(s); }
  const level = p => p.page.evaluate(() => { const c = document.querySelector("[data-diagram-type='plantuml']"), s = c.querySelector(':scope > .diagram-zoom-controls .diagram-zoom-slider'); return [s && s.min, s && s.value, c.querySelectorAll('.diagram-zoom-controls').length, Array.from(c.querySelectorAll(':scope > .puml-fragment > svg')).map(x => Math.round(x.getBoundingClientRect().width)).join(',')].join(' | '); });
  const t0 = Date.now(); let k = 0, same = true;
  while (Date.now() - t0 < +secs * 1000) for (const s of ['collapsed', 'truncated']) { const r = {}; for (const w of k++ % 2 ? ['a', 'b'] : ['b', 'a']) r[w] = await (w === 'a' ? a : b).toggle(s); same = same && await level(a) === await level(b); rows.push({ s, ...r }); }
  for (const s of ['collapsed', 'truncated']) { const v = rows.filter(r => r.s === s), m = (w, f) => med(v.map(r => r[w][f])); console.log(`${path.basename(file)} ${s}, ${v.length} pairs: toggle ${m('a', 'fact').toFixed(0)} ms as it is, ${m('b', 'fact').toFixed(0)} with one (${(100 * (med(v.map(r => r.b.fact / r.a.fact)) - 1)).toFixed(0)}% by pairs) | main-thread CPU ${m('a', 'cpu').toFixed(0)} and ${m('b', 'cpu').toFixed(0)} ms (${(100 * (med(v.map(r => r.b.cpu / r.a.cpu)) - 1)).toFixed(0)}%) | layouts ${m('a', 'layouts')} and ${m('b', 'layouts')}`); }
  console.log(`${path.basename(file)}: the slider and every part's width the same after every toggle: ${same}; stretch ${(await a.stretch()).toFixed(2)}`);
  await a.close(); await b.close(); await browser.close(); fs.rmSync(dir, { recursive: true, force: true });
})().catch(e => { console.error(String(e).slice(0, 300)); process.exit(1); });
