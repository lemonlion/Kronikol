// Collapse all with the closed scenarios laid out from then on (a class on the root), against as built.
// node collapse4.js --engine chromium --page X.html [--order features-first]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  for (const [name, css, first] of [['as built', '', false], ['as built', '', true], ['laid out', 1, false], ['laid out', 1, true]]) {
    const p = await (await browser.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages', args.page).replace(/\\/g, '/'));
    await p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
    const out = await p.evaluate(async ([css, first]) => {
      if (css) { const s = new CSSStyleSheet(); s.replaceSync('.kron-refolded .scenario:not([open]) { content-visibility: visible }'); document.adoptedStyleSheets = [...document.adoptedStyleSheets, s]; }
      const root = document.documentElement, frame = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }));
      const fold = (n, k) => document.querySelector(`button.fold-${k}[data-fold='${n}']`).click();
      const res = { sheets: document.adoptedStyleSheets.length + '+' + document.styleSheets.length };
      fold('scenarios', 'expand'); await frame(); await frame();
      for (let i = 0; i < 400 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, innerHeight * 0.9); await frame(); }
      res.open = root.scrollHeight;
      if (first) { fold('features', 'collapse'); await frame(); await frame(); }
      if (css) root.classList.add('kron-refolded');
      fold('scenarios', 'collapse'); scrollTo(0, 0); await frame(); await frame();
      if (first) { fold('features', 'expand'); await frame(); await frame(); }
      res.closed = root.scrollHeight; let worst = 0;
      for (let i = 0; i < 12; i++) {
        scrollBy(0, innerHeight * 0.8);
        const el = document.elementsFromPoint(innerWidth / 2, innerHeight / 2).map(e => e.closest('details.scenario')).find(Boolean); if (!el) continue;
        const a = el.getBoundingClientRect().top; await frame(); await frame(); await frame(); worst = Math.max(worst, Math.abs(el.getBoundingClientRect().top - a));
      }
      res.worst = Math.round(worst); return res;
    }, [css, first]);
    console.log(args.engine.padEnd(8), name.padEnd(10), (first ? 'features closed first' : 'scenarios closed').padEnd(22), JSON.stringify(out)); await p.close();
  }
  await browser.close();
})().catch(e => { console.error(args.engine, String(e).slice(0, 400)); process.exit(1); });
