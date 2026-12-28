// the zoom slider of the last diagram, with the page's end in the window: does the point it keeps stay? (the released page)
const path = require('path'), pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
(async () => { const b = await pw[process.argv[2]].launch({ headless: true });
  for (const css of ['', '.kron-nav-status { overflow-anchor: none !important }']) { const p = await b.newPage({ viewport: { width: 1280, height: 700 } }), u = file('b10-released.html');
    const settled = () => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 20 });
    await p.goto(u); await settled(); const sid = await p.locator('details.scenario', { hasText: 'Diagram below' }).first().getAttribute('data-stable-id');
    await p.goto(file('before.html')); await p.goto(u + '#sid-' + sid); await settled(); if (css) await p.addStyleTag({ content: css });
    const box = p.locator(`details.scenario[data-stable-id='${sid}'] .plantuml-browser`).first(); await box.locator('svg').first().waitFor(); await p.waitForTimeout(700);
    await p.evaluate(() => scrollTo(0, 1e6)); await p.waitForTimeout(400);
    const out = await p.evaluate(async sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`), sl = s.querySelector('.diagram-zoom-slider'), svg = s.querySelector('.plantuml-browser svg'); if (!sl) return 'no slider';
      const frames = n => new Promise(r => { (function f() { n-- ? requestAnimationFrame(f) : r(); })(); }), y = innerHeight / 2, L = [];
      const at = () => { const r = svg.getBoundingClientRect(); return (y - r.top) / r.height; }; const f0 = at();
      for (const v of [80, 60, 50, 70, 100]) { sl.value = v; sl.dispatchEvent(new Event('input', { bubbles: true })); await frames(4); L.push(v + '%: ' + Math.round((at() - f0) * svg.getBoundingClientRect().height) + ' px, y ' + Math.round(scrollY) + ' of ' + (document.documentElement.scrollHeight - innerHeight)); }
      return L.join('; '); }, sid);
    console.log(process.argv[2], css ? 'status line none' : 'as released    ', out); await p.close(); } await b.close(); })();
