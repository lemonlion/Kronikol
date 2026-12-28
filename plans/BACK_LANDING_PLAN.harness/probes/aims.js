// What a #sid- link's landing is aimed at: every scrollIntoView the page makes on the way, with the card's top and height
// before and after it, then the card and the one above it once the page is still.
// node aims.js --engine webkit --pages pages-rel [--page diagrams.html] [--name 12]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, args.pages, f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const still = (p, ms = 1200) => p.waitForFunction(ms => {
  const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__still;
  if (window._plantumlRendering || !l || l.k !== k) { window.__still = { k, t: now }; return false; } return now - l.t >= ms;
}, ms, { polling: 100, timeout: 60000 });
const LABEL = `Scenario ${args.name || '12'}`;
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 700 } }), p = await ctx.newPage(), url = file(args.page || 'diagrams.html');
  await p.goto(url); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
  const sid = await p.evaluate(l => [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.trim().startsWith(l)).getAttribute('data-stable-id'), LABEL);
  await p.goto(file('before.html'));
  await ctx.addInitScript(() => {
    if (window.__aims) return; window.__aims = [];
    const t0 = performance.now(), own = Element.prototype.scrollIntoView;
    Element.prototype.scrollIntoView = function (o) {
      const card = this.closest('details.scenario') || this, a = card.getBoundingClientRect(), y0 = Math.round(scrollY);
      const r = own.call(this, o), b = card.getBoundingClientRect();
      window.__aims.push({ t: Math.round(performance.now() - t0), what: this.tagName + '.' + String(this.className).split(' ')[0], block: o && o.block, y: y0 + '>' + Math.round(scrollY), top: Math.round(a.top) + '>' + Math.round(b.top), height: Math.round(a.height) + '>' + Math.round(b.height) });
      return r;
    };
  });
  await p.goto(url + '#sid-' + sid); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
  await p.waitForTimeout(1500); await still(p);
  const out = await p.evaluate(sid => {
    const s = document.querySelector(`details.scenario[data-stable-id="${sid}"]`), a = s.previousElementSibling, of = e => { const r = e.getBoundingClientRect(); return { top: Math.round(r.top), height: Math.round(r.height), drawn: e.querySelectorAll('.plantuml-browser svg').length + ' of ' + e.querySelectorAll('.plantuml-browser').length, laidOut: e.checkVisibility ? (e.querySelector('.plantuml-browser') || e.querySelector('summary')).checkVisibility({ contentVisibilityAuto: true }) : '?' }; };
    return { aims: window.__aims, card: of(s), above: of(a) };
  }, sid);
  console.log(args.engine, args.pages, args.page || 'diagrams.html');
  out.aims.forEach(a => console.log('   ', JSON.stringify(a)));
  console.log('    still: card', JSON.stringify(out.card), 'above', JSON.stringify(out.above));
  await browser.close();
})().catch(e => { console.log(args.engine, args.pages, String(e).split('\n')[0]); process.exit(1); });
