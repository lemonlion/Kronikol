// what moves the window to the page's end as the last diagram is drawn: the same page with one thing taken away at a time
const path = require('path'), pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
const ways = { 'as it is (html none)': '', 'status line none': '.kron-nav-status { overflow-anchor: none !important }', 'every other body child none': 'body > :not(.kron-nav-status) { overflow-anchor: none !important }' };
(async () => { const b = await pw.chromium.launch({ headless: true });
  await Promise.all(Object.entries(ways).map(async ([name, css]) => { const p = await b.newPage({ viewport: { width: 1280, height: 700 } }), u = file(process.argv[2]);
    const settled = () => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20 });
    await p.goto(u); await settled(); const sid = await p.locator('details.scenario', { hasText: 'Diagram below' }).first().getAttribute('data-stable-id');
    await p.goto(file('before.html')); await p.goto(u + '#sid-' + sid); await settled();
    if (css) await p.addStyleTag({ content: css });
    const r = await p.evaluate(async sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`), L = []; let k = '', end = performance.now() + 3500;
      const active = () => { const a = document.activeElement; return a ? a.tagName + '.' + (a.className.baseVal || a.className || a.id) : ''; };
      while (performance.now() < end) { const n = 'title ' + Math.round(s.getBoundingClientRect().top) + ' y ' + Math.round(scrollY) + ' max ' + (document.documentElement.scrollHeight - innerHeight); if (n !== k) { L.push(n); k = n; } await new Promise(r => requestAnimationFrame(r)); }
      return L.join('  >  ') + '   html ' + getComputedStyle(document.documentElement).overflow + '/' + getComputedStyle(document.documentElement).overflowAnchor + ' body ' + getComputedStyle(document.body).overflow + '/' + getComputedStyle(document.body).overflowAnchor; }, sid);
    console.log(name.padEnd(24), r); await p.close(); })); await b.close(); })();
