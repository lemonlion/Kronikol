// node endjump.js <engine> <dir of pages> <page> [tries]   read open, Collapse all, Expand all, then the End key: frame by frame, which cards near the end count at another height than they have, and what was said of them
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), path = require('path');
const [engine, dir, page, tries] = process.argv.slice(2);
(async () => { const b = await pw[engine].launch({ headless: true });
  for (let k = 0; k < +(tries || 1); k++) { const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + path.resolve(dir, page + '.html').replace(/\\/g, '/')); await p.waitForFunction(() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100 });
    await p.evaluate(async () => {
      const f = window.__f = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), root = document.documentElement, press = w => document.querySelector(`.fold-btn.fold-${w}[data-fold="scenarios"]`).click(), wait = ms => new Promise(r => setTimeout(r, ms));
      press('expand'); for (let i = 0; i < 4; i++) await f(); for (let i = 0; i < 400 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, innerHeight * .5); await f(); await f(); } scrollTo(0, 0); for (let i = 0; i < 8; i++) await f();
      const all = window.__all = [...document.querySelectorAll('details.scenario')]; window.__was = all.map(c => c.getBoundingClientRect().height);
      press('collapse'); await wait(500); press('expand'); await wait(500);
      const T = window.__T = [], name = c => c.querySelector('summary').textContent.match(/\d+\.\d/)[0]; let fr = 0;
      document.addEventListener('contentvisibilityautostatechange', e => { if (all.includes(e.target)) T.push(`f${fr} ${name(e.target)} ${e.skipped ? 'SKIP' : 'LAID'}`); }, true);
      new MutationObserver(ms => ms.forEach(m => { if (all.includes(m.target) && !m.target.classList.contains('kron-opened-at-once') && (m.oldValue || '').includes('kron-opened-at-once')) T.push(`f${fr} ${name(m.target)} mark off, counts ${Math.round(m.target.getBoundingClientRect().height)} insight ${m.target.firstElementChild.checkVisibility({ contentVisibilityAuto: true })}`); })).observe(document.body, { subtree: true, attributes: true, attributeFilter: ['class'], attributeOldValue: true });
      (function tick() { fr++; T.push(`f${fr} height ${root.scrollHeight} y ${Math.round(scrollY)}`); if (fr < 40) requestAnimationFrame(tick); })();
    });
    await p.mouse.click(8, 420); await p.keyboard.press('End'); await new Promise(r => setTimeout(r, 1200));
    console.log(engine, k, 'short of the end by', await p.evaluate(() => Math.round(document.documentElement.scrollHeight - innerHeight - scrollY)));
    const t = await p.evaluate(() => window.__T); let last = ''; console.log('   ' + t.filter(x => { const y = x.replace(/^f\d+ /, ''); const keep = !(x.includes('height') && y === last); if (x.includes('height')) last = y; return keep; }).slice(0, 46).join('\n   ')); await p.context().close(); }
  await b.close(); })().catch(e => { console.log(String(e).slice(0, 300)); process.exit(1); });
