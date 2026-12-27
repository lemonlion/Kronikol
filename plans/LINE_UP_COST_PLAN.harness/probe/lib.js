// Opens the lined-up bench's report in the suite's own Chromium and toggles it, reading for each toggle what the fact reads
// (its interval) and what it does not: main-thread CPU time, layouts, engine drawings, the time inside the line-up functions.
const path = require('path'), fs = require('fs');
const PW = process.env.PW_PACKAGE || path.join(require('os').homedir(), '.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const { chromium } = require(PW);

const INIT = probeOn => `(function () {
  window.__bench = { longTasks: [], probe: [], lu: {} };
  try { new PerformanceObserver(l => l.getEntries().forEach(e => window.__bench.longTasks.push({ start: e.startTime, duration: e.duration }))).observe({ type: 'longtask', buffered: true }); } catch (e) { }
  ${probeOn ? `try { var w = new Worker(URL.createObjectURL(new Blob(["function spin(){var t0=performance.now();var x=0;for(var i=0;i<12000000;i++)x+=Math.sqrt(i);postMessage(performance.now()-t0+(x<0?1:0));setTimeout(spin,250);}spin();"], { type: 'text/javascript' }))); w.onmessage = e => window.__bench.probe.push(e.data); } catch (e) { }` : ''}
})();`;

// wraps the line-up functions the toggle calls through window, so that their calls and own time are counted
const WRAP = `() => {
  const lu = window.__bench.lu = { calls: {}, ms: 0, aside: 0 };
  for (const n of ['_lineUpParts', '_lineUpCheck', '_lineUpPlace']) {
    const f = window[n]; if (!f) continue; lu.calls[n] = 0;
    window[n] = function () {
      lu.calls[n]++; const t = performance.now(), r = f.apply(this, arguments); lu.ms += performance.now() - t;
      return r;
    };
  }
  const render = window.plantuml.render;
  window.plantuml.render = function (lines, id, o) { if (o && o.aside) lu.aside++; return render.apply(this, arguments); };
}`;

const TOGGLE = `(details) => new Promise(done => {
  const c = document.querySelector("[data-diagram-type='plantuml']"), before = c.querySelector(':scope > .puml-fragment > svg');
  const t = performance.now();
  const check = () => {
    const parts = Array.from(c.querySelectorAll(':scope > .puml-fragment'));
    if (!c._noteRendering && !document.contains(before) && parts.length && parts.every(p => p.querySelector(':scope > svg')))
      requestAnimationFrame(() => { const fact = performance.now() - t; const ch = new MessageChannel(); ch.port1.onmessage = () => done({ fact, painted: performance.now() - t }); ch.port2.postMessage(0); });
    else setTimeout(check, 5);
  };
  window._setReportDetails(details);
  check();
})`;

async function open(file, { probe = true, init = [], width = 1280, height = 720, browser = null, throttle = 0 } = {}) {
  const own = !browser;
  browser = browser || await chromium.launch({ headless: true });
  const context = await browser.newContext({ viewport: { width, height } });
  const page = await context.newPage();
  page.on('pageerror', e => console.log('PAGE ERROR', String(e).slice(0, 200)));
  await page.addInitScript(INIT(probe));
  for (const s of init) await page.addInitScript(s);
  const cdp = await context.newCDPSession(page);
  await cdp.send('Performance.enable', { timeDomain: 'threadTicks' });
  if (throttle) await cdp.send('Emulation.setCPUThrottlingRate', { rate: throttle });
  await page.goto('file:///' + path.resolve(file).replace(/\\/g, '/'));
  await page.waitForSelector('details.feature', { timeout: 60000 });
  await page.evaluate(() => { document.querySelector('details.feature').open = true; document.querySelector('details.scenario').open = true; window._renderDiagramsInContainer(document.body); });
  await page.waitForFunction(() => {
    const c = document.querySelector("[data-diagram-type='plantuml']");
    if (!c || c._noteRendering) return false;
    const parts = Array.from(c.querySelectorAll(':scope > .puml-fragment'));
    return (parts.length ? parts : [c]).every(b => b.querySelector(':scope > svg')) && !!c.querySelector(':scope > .diagram-zoom-controls .diagram-zoom-slider');
  }, null, { timeout: 180000, polling: 100 });
  await page.evaluate(eval(WRAP));
  const settle = (quiet = 500) => page.waitForFunction(q => { const t = window.__bench.longTasks, now = performance.now(), last = t.length ? t[t.length - 1].start + t[t.length - 1].duration : 0; return now - last > q; }, quiet, { timeout: 120000, polling: 100 });
  const metrics = async () => Object.fromEntries((await cdp.send('Performance.getMetrics')).metrics.map(m => [m.name, m.value]));
  const counters = () => page.evaluate(() => { const r = window.__kronikolRender || {}; return { renders: r.renders || 0, hits: r.cacheHits || 0, luMs: window.__bench.lu.ms, aside: window.__bench.lu.aside, calls: Object.assign({}, window.__bench.lu.calls), pass: (document.querySelector("[data-diagram-type='plantuml']")._lineUp || {}).pass || 0 }; });
  const toggle = async state => {
    await settle();
    const c0 = await counters(), m0 = await metrics();
    const t = await page.evaluate(eval(TOGGLE), state);
    const m1 = await metrics();
    await settle();
    const m2 = await metrics(), c1 = await counters();
    const d = (a, b, k) => (b[k] - a[k]) * 1000;
    return { fact: t.fact, painted: t.painted,
      cpu: d(m0, m2, 'TaskDuration'), script: d(m0, m2, 'ScriptDuration'), layout: d(m0, m2, 'LayoutDuration'), style: d(m0, m2, 'RecalcStyleDuration'),
      cpuAtFact: d(m0, m1, 'TaskDuration'), layoutAtFact: d(m0, m1, 'LayoutDuration'),
      layouts: m2.LayoutCount - m0.LayoutCount, styles: m2.RecalcStyleCount - m0.RecalcStyleCount,
      renders: c1.renders - c0.renders, aside: c1.aside - c0.aside, luMs: c1.luMs - c0.luMs, calls: Object.fromEntries(Object.keys(c1.calls).map(k => [k, c1.calls[k] - c0.calls[k]])), pass: c1.pass };
  };
  const lineUp = on => page.evaluate(v => { window.__kronikolLineUp = v ? undefined : false; }, on);
  const stretch = async () => { const p = await page.evaluate(() => window.__bench.probe); const s = [...p].sort((a, b) => a - b); return s.length ? s[s.length >> 1] / 20 : 1; };
  return { browser, context, page, cdp, toggle, settle, lineUp, metrics, counters, stretch, close: async () => { await context.close(); if (own) await browser.close(); } };
}
const half = v => { const s = [...v].sort((a, b) => a - b), n = Math.ceil(s.length / 2); return s.slice(0, n).reduce((a, b) => a + b, 0) / n; };
const med = v => { const s = [...v].sort((a, b) => a - b); return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2; };
const mean = v => v.reduce((a, b) => a + b, 0) / v.length;
const sd = v => { const m = mean(v); return Math.sqrt(v.reduce((a, b) => a + (b - m) ** 2, 0) / Math.max(1, v.length - 1)); };
module.exports = { open, half, med, mean, sd, chromium };
