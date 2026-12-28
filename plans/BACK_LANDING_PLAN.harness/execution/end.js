// end.js --page <path of BackNav_R39_*.html> [--engine chromium] [--dpr 1]   R39 step by step: every hold and let go after the reload, with who did it
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').resolve(args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine || 'chromium'].launch({ headless: true });
  const c = await b.newContext({ viewport: { width: 1280, height: 700 }, deviceScaleFactor: +(args.dpr || 1) }), p = await c.newPage();
  const ready = async () => { await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 }); };
  const still = () => p.waitForFunction(() => { const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), l = window.__s; if (window._plantumlRendering || !l || l.k !== k) { window.__s = { k, t: now }; return false; } return now - l.t >= 800; }, null, { polling: 200, timeout: 60000 });
  await p.goto(url); await ready();
  const sid = await p.locator('details.scenario').nth(10).getAttribute('data-stable-id');
  await p.goto('about:blank'); await p.goto(url + '#sid-' + sid); await ready(); await p.mouse.click(4, 400);
  await p.waitForFunction(s => !!document.querySelector(`details.scenario[data-stable-id='${s}'] .plantuml-browser svg`), sid, { polling: 200, timeout: 60000 }); await still();
  const title = p.locator(`details.scenario[data-stable-id='${sid}'] > summary`), top = () => title.evaluate(s => [s.getBoundingClientRect().top, scrollY, document.documentElement.scrollHeight]);
  await title.evaluate(s => scrollBy(0, s.getBoundingClientRect().top - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom - 10)); await still();
  console.log('stood', await top(), 'entry', JSON.stringify(await p.evaluate(() => history.state.kronikol.scroll)));
  await p.addInitScript(() => {
    const log = window.__log = [], say = (what, more) => log.push(Math.round(performance.now()) + ' ' + what + ' y ' + scrollY + ' max ' + (document.documentElement.scrollHeight - innerHeight) + (more ? ' ' + more : ''));
    let v = null; Object.defineProperty(window, '_landing', { configurable: true, get: () => v, set: x => { if (x || v) say(x ? 'HOLD' : 'LET GO', (new Error().stack || '').split('\n').slice(2, 6).map(l => l.trim().replace(/\(?(file|about|blob):.*?:(\d+):\d+\)?$/, '$2')).join(' < ')); v = x; } });
    const add = window.addEventListener; window.__say = say;
    const tick = () => { if (document.querySelector && window.__drawn === undefined && document.querySelector('.plantuml-browser svg')) { window.__drawn = 1; say('a diagram is there'); } requestAnimationFrame(tick); }; requestAnimationFrame(tick);
    const at = () => (new Error().stack || '').split('\n').slice(3, 7).map(l => l.trim().replace(/\(?(file|about|blob):.*?:(\d+):\d+\)?$/, '$2')).join(' < ');
    const by = window.scrollBy; window.scrollBy = function () { const was = scrollY; by.apply(this, arguments); say('scrollBy ' + JSON.stringify([...arguments]), 'from ' + was + ' ' + at()); };
    const into = Element.prototype.scrollIntoView; Element.prototype.scrollIntoView = function () { const was = scrollY; into.apply(this, arguments); say('scrollIntoView', 'from ' + was + ' ' + at()); };
    const st = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollTop'); Object.defineProperty(Element.prototype, 'scrollTop', { configurable: true, get: st.get, set(v) { const was = scrollY; st.set.call(this, v); if (this === document.documentElement || this === document.body) say('scrollTop = ' + v, 'from ' + was + ' ' + at()); } });
    const each = () => { const y = scrollY; if (y !== window.__y) { say('frame'); window.__y = y; } requestAnimationFrame(each); }; requestAnimationFrame(each);
    new MutationObserver(() => {}).observe(document, { subtree: true, childList: true });
    const oa = CSSStyleDeclaration.prototype; const d = Object.getOwnPropertyDescriptor(oa, 'overflowAnchor'); if (d && d.set) Object.defineProperty(oa, 'overflowAnchor', { configurable: true, get: d.get, set(v) { d.set.call(this, v); say('overflowAnchor = ' + JSON.stringify(v), at()); } });
    // the first call after the scroll has changed, with its stack: what laid the page out as the browser moved it
    const rect = Element.prototype.getBoundingClientRect; let seen = 0;
    Element.prototype.getBoundingClientRect = function () { const r = rect.apply(this, arguments), y = scrollY; if (y !== seen) { say('seen in getBoundingClientRect', 'was ' + seen + ' anchor ' + getComputedStyle(document.documentElement).overflowAnchor + ' / body ' + getComputedStyle(document.body).overflowAnchor + ' ' + at()); seen = y; } return r; };
    const to = window.scrollTo; window.scrollTo = function (o) { const was = scrollY; to.apply(this, arguments); say('scrollTo ' + (o && o.top), 'from ' + was); };
  });
  if (args.css) await p.addInitScript(css => { const put = () => { if (!document.head || !document.querySelector('details.feature')) { requestAnimationFrame(put); return; } const s = document.createElement('style'); s.textContent = css; document.head.append(s); }; put(); }, args.css);
  await p.reload(); await ready();
  await p.evaluate(() => addEventListener('scroll', () => __say('scroll event')));
  await p.waitForFunction(s => !!document.querySelector(`details.scenario[data-stable-id='${s}'] .plantuml-browser svg`), sid, { polling: 200, timeout: 60000 }); await still();
  console.log((await p.evaluate(() => window.__log)).join('\n')); console.log('stands', await top()); await b.close();
})().catch(e => { console.log('ERROR', String(e).slice(0, 400)); process.exit(1); });
