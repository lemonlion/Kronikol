const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), path = require('path');
const [, , dir, engine] = process.argv, file = f => 'file:///' + path.join(__dirname, '..', dir, f).replace(/\\/g, '/');
(async () => {
  const b = await pw[engine || 'chromium'].launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  const nav = n => p.waitForFunction(n => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > n, n, { polling: 30, timeout: 60000 });
  await p.goto(file('diagrams.html')); await nav(0);
  const sid = await p.locator('details.scenario').nth(7).getAttribute('data-stable-id');
  await p.addInitScript(() => {
    const L = window.__log = []; const say = s => L.push(Math.round(performance.now()) + ' ' + s);
    addEventListener('pointerdown', () => { say('pointerdown, held ' + !!window._landing); if (window.__grow) window.__grow(); }, true);
    addEventListener('click', () => say('click, held ' + !!window._landing), true); addEventListener('scroll', () => say('scroll ' + scrollY + ' held ' + !!window._landing), true);
    for (const f of ['pushState', 'replaceState']) { const real = History.prototype[f]; History.prototype[f] = function (s) { say(f + ' ' + JSON.stringify(s && s.kronikol && s.kronikol.scroll)); return real.apply(this, arguments); }; }
    const Watch = window.IntersectionObserver; window.IntersectionObserver = class extends Watch { constructor(tell, o) { super((e, w) => { if (window.__left) tell(e, w); }, o); } };
  });
  await p.goto(file('before.html')); await p.goto(file('diagrams.html') + '#sid-' + sid); await nav(0);
  const title = p.locator(`details.scenario[data-stable-id='${sid}'] > summary`), top = () => title.evaluate(s => Math.round(s.getBoundingClientRect().top * 10) / 10);
  const was = await top();
  await title.evaluate(s => { const above = s.parentElement.previousElementSibling; window.__grow = () => { above.style.paddingBottom = '300px'; }; window.__log.push('--- press'); });
  await p.locator('#tab-timeline').click(); await p.waitForTimeout(700);
  await p.evaluate(() => window.__log.push('--- Back')); await p.goBack(); await p.waitForTimeout(1200);
  console.log(dir, 'was', was, 'now', await top()); console.log((await p.evaluate(() => window.__log.slice(window.__log.indexOf('--- press')))).join('\n').slice(0, 1800)); await b.close();
})().catch(e => { console.log(String(e).slice(0, 300)); process.exit(1); });
