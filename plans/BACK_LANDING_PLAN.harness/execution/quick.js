// node quick.js <engine> <page> <rounds> <n>   Collapse all and, a frame on, Expand all, over and over: which scenarios count at another height than they had, and what was said of them
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const [engine, page, rounds, n] = process.argv.slice(2);
(async () => { const b = await pw[engine].launch({ headless: true });
  await Promise.all([...Array(+n)].map(async (_, k) => { const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + page.replace(/\\/g, '/')); await p.waitForFunction(() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100 });
    console.log(engine, k, (await p.evaluate(async rounds => {
      const f = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), root = document.documentElement, all = [...document.querySelectorAll('details.scenario')], name = c => c.querySelector('summary').textContent.match(/\d+\.\d/)[0], press = w => document.querySelector(`.fold-btn.fold-${w}[data-fold="scenarios"]`).click(), out = [];
      let fr = 0; (function tick() { fr++; requestAnimationFrame(tick); })();
      const T = new Map(all.map(c => [c, []])), say = (c, w) => T.get(c).push('f' + fr + ' ' + w);
      document.addEventListener('contentvisibilityautostatechange', e => { if (T.has(e.target)) say(e.target, e.skipped ? 'SKIP' : 'LAID'); }, true);
      new MutationObserver(ms => ms.forEach(m => say(m.target, m.attributeName === 'open' ? (m.target.open ? 'open' : 'closed') : '[' + (m.target.className.match(/kron-\w+/g) || []).join() + ']'))).observe(document.getElementById('report-content') || document.body, { subtree: true, attributes: true, attributeFilter: ['class', 'open'] });
      press('expand'); for (let i = 0; i < 4; i++) await f(); for (let i = 0; i < 400 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, innerHeight * .5); await f(); await f(); } scrollTo(0, 0); for (let i = 0; i < 8; i++) await f();
      const h0 = root.scrollHeight, was = all.map(c => c.getBoundingClientRect().height); out.push('open ' + h0);
      for (let r = 0; r < rounds; r++) { all.forEach(c => T.set(c, [])); press('collapse'); await f(); const still = document.querySelectorAll('.kron-closed-at-once').length; press('expand'); await new Promise(r => setTimeout(r, 700));
        const bad = all.map((c, i) => [c, i]).filter(([c, i]) => Math.abs(c.getBoundingClientRect().height - was[i]) > 2);
        out.push(`round ${r}: ${still} still laid out at the press; ${root.scrollHeight - h0} px off` + bad.slice(0, 5).map(([c]) => '\n      ' + name(c) + ' h ' + Math.round(c.getBoundingClientRect().height) + ' given ' + c._openHeight + ' class ' + c.className.replace(/scenario/g, '').trim() + ': ' + T.get(c).join(', ')).join('')); }
      return out;
    }, +rounds)).join('\n    ')); await p.context().close(); }));
  await b.close(); })().catch(e => { console.log(String(e).slice(0, 300)); process.exit(1); });
