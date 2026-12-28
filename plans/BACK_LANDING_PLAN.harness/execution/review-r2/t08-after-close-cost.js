// Ordinary actions on 2,000 scenarios with the features open: before and after the filter box has closed the one scenario it had opened
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, how] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine, { noEngine: true });
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    await sleep(800);
    // features open, all at once, as a reader's page with them open (no fold button used)
    await page.evaluate(() => document.querySelectorAll('details.feature').forEach(f => f.setAttribute('open', '')));
    await sleep(800); await frames(page, 3);
    const timed = (body) => page.evaluate(body => new Promise(done => {
      const f = new Function(body), t = performance.now();
      f();
      const sync = performance.now() - t;
      requestAnimationFrame(() => setTimeout(() => done([Math.round(sync), Math.round(performance.now() - t)]), 0));
    }), body);
    const set = v => `var s=document.getElementById('searchbar'); s.value=${JSON.stringify(v)}; run_search_scenarios();`;
    async function round(label) {
      const r = { narrow: [], wide: [], empty: [], openOne: [], closeOne: [] };
      for (let i = 0; i < 4; i++) {
        r.narrow.push(await timed(set('feature:050')));  await sleep(120);     // a feature's scenarios
        r.wide.push(await timed(set('scenario')));       await sleep(120);     // every scenario
        r.empty.push(await timed(set('')));              await sleep(120);
        r.openOne.push(await timed(`document.querySelectorAll('details.scenario')[3].setAttribute('open','')`)); await sleep(120);
        r.closeOne.push(await timed(`document.querySelectorAll('details.scenario')[3].removeAttribute('open')`)); await sleep(120);
      }
      const med = a => a.map(x => x[1]).sort((x, y) => x - y)[Math.floor(a.length / 2)];
      console.log(engine, dir, label, Object.keys(r).map(k => k + ' ' + med(r[k]) + ' ms (' + r[k].map(x => x[1]).join(' ') + ')').join(', '));
    }
    await round('before');
    // one match: the filter opens it; emptied, the filter closes it
    const name = await page.evaluate(() => document.querySelectorAll('details.scenario')[1234].querySelector('.copy-scenario-name').getAttribute('data-scenario-name'));
    await timed(set('"' + name + '"')); await sleep(300);
    const n = await page.evaluate(() => [...document.querySelectorAll('details.scenario')].filter(s => s.style.display !== 'none').length);
    await timed(set('')); await sleep(500);
    console.log('  filter that matched', n, 'typed and emptied; class on the page:', await page.evaluate(() => document.documentElement.className));
    await round('after ');
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
