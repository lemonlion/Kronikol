// who scrolls the window after a landing at the foot of a short page: node who.js <engine> <page> <name>
const path = require('path'), [, , engine, page, name] = process.argv, pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
(async () => { const b = await pw[engine].launch({ headless: true }), p = await b.newPage({ viewport: { width: 1280, height: 700 } }), u = file(page);
  const settled = () => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20 });
  await p.addInitScript(() => { const L = window.__who = [], now = () => Math.round(performance.now());
    for (const k of ['scrollTo', 'scrollBy']) { const r = window[k]; window[k] = function (a, c) { const y = scrollY; const v = r.apply(this, arguments); L.push([now(), k, 'from ' + Math.round(y) + ' to ' + Math.round(scrollY), (new Error().stack || '').split('\n').slice(2, 6).map(s => s.trim().split(/[ @]/)[engine_is_v8 ? 1 : 0]).join('<')]); return v; }; }
    const r2 = Element.prototype.scrollIntoView; Element.prototype.scrollIntoView = function () { const y = scrollY; const v = r2.apply(this, arguments); L.push([now(), 'scrollIntoView', 'from ' + Math.round(y) + ' to ' + Math.round(scrollY)]); return v; };
    const f = HTMLElement.prototype.focus; HTMLElement.prototype.focus = function (o) { const y = scrollY; const v = f.apply(this, arguments); L.push([now(), 'focus ' + (this.id || this.className || this.tagName), JSON.stringify(o || null) + ' from ' + Math.round(y) + ' to ' + Math.round(scrollY)]); return v; };
  }); await p.addInitScript('window.engine_is_v8 = ' + (engine === 'chromium'));
  await p.goto(u); await settled(); const sid = await p.locator('details.scenario', { hasText: name }).first().getAttribute('data-stable-id');
  await p.goto(file('before.html')); await p.goto(u + '#sid-' + sid); await settled();
  await p.evaluate(sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`), L = window.__who; let k = ''; addEventListener('scroll', () => L.push([Math.round(performance.now()), 'scroll event', 'y ' + Math.round(scrollY)]));
    (function tick() { const n = 'title ' + Math.round(s.getBoundingClientRect().top) + ' y ' + Math.round(scrollY) + ' max ' + (document.documentElement.scrollHeight - innerHeight); if (n !== k) { L.push([Math.round(performance.now()), 'frame', n]); k = n; } requestAnimationFrame(tick); })(); }, sid);
  await p.waitForTimeout(3500); for (const l of await p.evaluate(() => window.__who)) console.log(engine.padEnd(8), l.join(' | ')); await b.close(); })();
