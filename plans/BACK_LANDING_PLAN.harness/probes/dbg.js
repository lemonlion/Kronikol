// what a reload does, step by step: node dbg.js <engine> <page> <part>
const path = require('path'); const [, , engine, page, part, sidN] = process.argv;
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
(async () => {
  const b = await pw[engine].launch({ headless: true }), p = await b.newPage({ viewport: { width: 1280, height: 700 } });
  p.on('pageerror', e => console.log('PAGE ERROR', String(e).slice(0, 200)));
  const settled = () => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20, timeout: 60000 });
  await p.goto(file(page)); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled();
  const sid = await p.locator('details.scenario').nth(2).getAttribute('data-stable-id');
  await p.goto(file('before.html')); await p.goto(file(page) + (sidN === '0' ? '' : '#sid-' + sid)); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(); await p.mouse.click(4, 400);
  const box = p.locator('.plantuml-browser').nth(2); await box.evaluate(b => b.scrollIntoView()); await p.waitForFunction(() => !!document.querySelectorAll('.plantuml-browser')[2].querySelector('svg'), null, { polling: 100 }); await p.waitForTimeout(1500);
  await box.evaluate((b, part) => { const r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height * part - innerHeight / 2); }, +part); await p.waitForTimeout(900);
  console.log('before', await p.evaluate(() => JSON.stringify({ y: scrollY, s: history.state.kronikol.scroll, box: Math.round(document.querySelectorAll('.plantuml-browser')[2].getBoundingClientRect().top) })));
  await p.addInitScript(() => { const T = window.__log = []; const t0 = performance.now(); const st = window.scrollTo; window.scrollTo = function (a, b) { const y = scrollY; const r = st.apply(this, arguments); T.push([Math.round(performance.now() - t0), 'scrollTo', typeof a === 'object' ? Math.round(a.top) : b, 'from', Math.round(y), 'to', Math.round(scrollY), 'max', document.documentElement.scrollHeight - innerHeight]); return r; }; });
  await p.reload(); await p.locator('details.feature').first().waitFor({ state: 'attached' });
  const look = () => p.evaluate(() => { const b = document.querySelectorAll('.plantuml-browser')[2], r = b.getBoundingClientRect(); return JSON.stringify({ nav: document.documentElement.getAttribute('data-kron-nav'), y: Math.round(scrollY), max: Math.round(document.documentElement.scrollHeight - innerHeight), top: Math.round(r.top), h: Math.round(r.height), min: b.style.minHeight, svg: !!b.querySelector('svg'), drawing: !!window._plantumlRendering, held: typeof _landing === 'undefined' ? 'n/a' : !!_landing }); });
  for (let i = 0; i < 14; i++) { await p.waitForTimeout(i ? 350 : 0); console.log(await look(), await p.evaluate(() => { const b = document.querySelectorAll('.plantuml-browser')[2]; return 'queued ' + b.dataset.queued + ' text ' + (b.textContent || '').trim().slice(0, 40); })); }
  console.log(JSON.stringify(await p.evaluate(() => window.__log.slice(0, 14)))); await b.close();
})();
