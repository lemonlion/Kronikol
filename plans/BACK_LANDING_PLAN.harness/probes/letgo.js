// What in letting a landing go moves the page?  node letgo.js --page <file>
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.resolve(f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
(async () => {
  const b = await pw.chromium.launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage(), url = file(args.page);
  await p.goto(url); await settled(p); const sid = await p.evaluate(() => document.querySelector('a.step-attachment').closest('details.scenario').getAttribute('data-stable-id'));
  const steps = {
    'let_go_of_landing()': () => { let_go_of_landing(); },
    'the anchoring back on': () => { document.documentElement.style.overflowAnchor = ''; },
    'the card auto': () => { const c = document.querySelector('a.step-attachment').closest('details.scenario'); c.style.contentVisibility = ''; },
    'the card auto at its height': () => { const c = document.querySelector('a.step-attachment').closest('details.scenario'); c.style.containIntrinsicSize = 'auto ' + (c.getBoundingClientRect().height - 25) + 'px'; c.style.contentVisibility = ''; },
    'the card auto at its height, anchoring still off': () => { const c = document.querySelector('a.step-attachment').closest('details.scenario'); let_go = null; c.style.containIntrinsicSize = 'auto ' + (c.getBoundingClientRect().height - 25) + 'px'; c.style.contentVisibility = ''; document.body.getBoundingClientRect(); },
  };
  for (const [name, fn] of Object.entries(steps)) {
    await p.goto(file('pages/before.html')); await p.goto(url + '#sid-' + sid); await settled(p); await p.waitForTimeout(500);
    const r = await p.evaluate(async f => {
      const c = document.querySelector('a.step-attachment').closest('details.scenario'), at = () => 'y ' + scrollY.toFixed(1) + ' card ' + c.getBoundingClientRect().height.toFixed(1) + ' page ' + document.documentElement.scrollHeight + ' after ' + (c.nextElementSibling ? c.nextElementSibling.getBoundingClientRect().height.toFixed(1) : '-');
      const out = [at()]; eval('(' + f + ')()'); out.push(at()); for (let i = 0; i < 3; i++) { await new Promise(r => requestAnimationFrame(r)); out.push(at()); } return out;
    }, fn.toString());
    console.log(name.padEnd(50), r.join('  >  '));
  }
  await b.close();
})().catch(e => { console.log(String(e).split('\n')[0]); process.exit(1); });
