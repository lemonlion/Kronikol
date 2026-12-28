// does WebKit's observer report a box that comes on screen by its min-height, after a load? node io.js <engine> <page> [nudge]
const path = require('path'); const [, , engine, page] = process.argv;
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
(async () => {
  const b = await pw[engine].launch({ headless: true }), p = await b.newPage({ viewport: { width: 1280, height: 700 } });
  const settled = () => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20, timeout: 60000 });
  // every observer the page makes, and what each is told about the third diagram
  await p.addInitScript(() => { const Real = window.IntersectionObserver, L = window.__io = []; const t0 = performance.now(); let n = 0;
    window.IntersectionObserver = function (cb, o) { const id = ++n; return new Real(function (es, ob) { es.forEach(e => { if (e.target.id === 'puml-2') L.push([Math.round(performance.now() - t0), 'obs' + id, (o && o.rootMargin) || '', e.isIntersecting, Math.round(e.boundingClientRect.top) + ' h' + Math.round(e.boundingClientRect.height)]); }); return cb.apply(this, arguments); }, o); };
    window.IntersectionObserver.prototype = Real.prototype; });
  await p.goto(file(page)); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled();
  const sid = await p.locator('details.scenario').nth(2).getAttribute('data-stable-id');
  await p.goto(file('before.html')); await p.goto(file(page) + '#sid-' + sid); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(); await p.mouse.click(4, 400);
  const drawn = () => p.evaluate(() => { const b = document.getElementById('puml-2'), r = b.getBoundingClientRect(); return `top ${Math.round(r.top)} h ${Math.round(r.height)} svg ${!!b.querySelector('svg')} queued ${b.dataset.queued}`; });
  await p.waitForTimeout(3000); console.log(engine, 'by its link, 3 s:', await drawn(), JSON.stringify(await p.evaluate(() => window.__io.slice(-3))));
  await p.evaluate(() => { const b = document.getElementById('puml-2'), r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height / 2 - innerHeight / 2); }); await p.waitForTimeout(900);
  await p.reload(); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForTimeout(3000);
  console.log(engine, 'reloaded inside it, 3 s:', await drawn(), JSON.stringify(await p.evaluate(() => window.__io)));
  await p.mouse.move(640, 400); await p.mouse.wheel(0, 40); await p.waitForTimeout(2000); console.log(engine, 'after a turn of the wheel:', await drawn(), JSON.stringify(await p.evaluate(() => window.__io.slice(-2))));
  await b.close();
})();
