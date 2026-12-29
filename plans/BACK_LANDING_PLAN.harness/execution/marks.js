// node marks.js <engine> <page>   Expand all after Collapse all: is the mark on, what does the card compute, and what does it count at, in the same task and in the frames after
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const [engine, page] = process.argv.slice(2);
(async () => {
  const b = await pw[engine].launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  await p.goto('file:///' + page.replace(/\\/g, '/')); await p.waitForFunction(() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100 });
  const press = (n, w) => p.evaluate(([n, w]) => document.querySelector(`.fold-btn.fold-${w}[data-fold="${n}"]`).click(), [n, w]);
  const wait = ms => new Promise(r => setTimeout(r, ms));
  await press('scenarios', 'expand'); await wait(300);
  await p.evaluate(async () => { const f = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })); for (let i = 0; i < 400 && scrollY + innerHeight < document.documentElement.scrollHeight - 2; i++) { scrollBy(0, innerHeight * 0.9); await f(); } scrollTo(0, 0); for (let i = 0; i < 6; i++) await f(); });
  await press('scenarios', 'collapse'); await wait(500);
  console.log(engine + '\n  ' + (await p.evaluate(async () => {
    const f = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), all = [...document.querySelectorAll('details.scenario')], c = all[120], out = [];
    const say = w => { const cs = getComputedStyle(c); out.push(w.padEnd(22) + ' marks ' + document.querySelectorAll('.kron-opened-at-once').length + ' | #120 ' + c.className.replace(/scenario/g, '').trim() + ' open ' + c.open + ' --kron-open-height ' + cs.getPropertyValue('--kron-open-height') + ' cis ' + cs.containIntrinsicSize + ' cv ' + cs.contentVisibility + ' height ' + c.getBoundingClientRect().height + ' | page ' + document.documentElement.scrollHeight); };
    const seen = []; document.addEventListener('contentvisibilityautostatechange', e => { if (e.target === c) seen.push(Math.round(performance.now()) + (e.skipped ? ' skipped' : ' laid out')); }, true);
    say('closed'); document.querySelector('.fold-btn.fold-expand[data-fold="scenarios"]').click(); say('in the press'); for (let i = 1; i < 5; i++) { await f(); say('frame ' + i); } await new Promise(r => setTimeout(r, 400)); say('later'); out.push('#120 told: ' + seen.join(', ')); return out;
  })).join('\n  ')); await b.close();
})().catch(e => { console.log(String(e).slice(0, 300)); process.exit(1); });
