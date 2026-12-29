// feat.js --page <long report> [--engine e]   features opened, scrolled through and closed all at once with the report's own buttons: how tall is the page, and how tall is it really?
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').resolve(args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine || 'chromium'].launch(), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  await p.goto(url); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 });
  const out = await p.evaluate(async () => {
    const painted = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), root = document.documentElement;
    const press = (n, up) => { const b = [...document.querySelectorAll('.fold-btn[data-fold="' + n + '"]')].find(b => b.classList.contains('fold-expand') === up); b.click(); };
    press('features', true); await painted(); await painted();
    for (let i = 0; i < 400 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, innerHeight * .9); await painted(); }
    scrollTo(0, 0); for (let i = 0; i < 6; i++) await painted();
    const open = root.scrollHeight; press('features', false); for (let i = 0; i < 6; i++) await painted();
    const closed = root.scrollHeight; document.querySelectorAll('details.feature').forEach(f => { f.style.contentVisibility = 'visible'; }); await painted();
    return { open, closed, really: root.scrollHeight };
  });
  console.log(args.engine || 'chromium', JSON.stringify(out)); await b.close();
})().catch(e => { console.log('ERROR', String(e).slice(0, 300)); process.exit(1); });
