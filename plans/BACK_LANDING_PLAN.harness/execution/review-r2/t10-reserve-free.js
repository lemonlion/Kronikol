// A reload with the reader far down a scenario of three diagrams; one notch of the wheel; then nobody touches the page. Does it move?
// usage: node t10 <engine> <dir>
const { open, url, ready, frames, sleep, settled } = require('./lib');
const [,, engine, dir, touch] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine);
  const T0 = Date.now();
  try {
    await page.goto(url(dir, 'multi'));
    await ready(page);
    const sel = i => `#scenario-scenario-05 .plantuml-browser:nth-of-type(${i})`;
    // down the scenario's three diagrams, each drawn as it is reached
    for (let i = 0; i < 3; i++) {
      for (let k = 0; k < 60; k++) {
        const done = await page.evaluate(i => { const b = document.querySelectorAll('#scenario-scenario-05 .plantuml-browser')[i]; const off = b.getBoundingClientRect().top - 200; if (Math.abs(off) > 2) window.scrollTo(0, scrollY + off); return b.dataset.rendered === '1' && Math.abs(off) <= 2; }, i);
        if (done) break;
        await sleep(400);
      }
    }
    for (let k = 0; k < 20; k++) {
      const off = await page.evaluate(() => { const b = document.querySelectorAll('#scenario-scenario-05 .plantuml-browser')[2]; const off = b.getBoundingClientRect().top + 300; if (Math.abs(off) > 2) window.scrollTo(0, scrollY + off); return off; });
      await sleep(400);
      if (k > 3 && Math.abs(off) <= 2) break;
    }
    await sleep(800);
    const read = () => page.evaluate(() => { const b = [...document.querySelectorAll('#scenario-scenario-05 .plantuml-browser')]; return { y: Math.round(scrollY), h: b.map(x => Math.round(x.getBoundingClientRect().height)), drawn: b.map(x => +!!x.querySelector('svg')), min: b.map(x => x.style.minHeight || '-'), d3top: Math.round(b[2].getBoundingClientRect().top), held: typeof _landing !== 'undefined' && !!_landing }; });
    console.log(engine, dir, 'before the reload ', JSON.stringify(await read()));
    await page.reload();
    await ready(page);
    const tr = Date.now();
    await page.waitForFunction(() => document.querySelectorAll('#scenario-scenario-05 .plantuml-browser')[2].dataset.rendered === '1', null, { polling: 200, timeout: 40000 }).catch(() => console.log('d3 not drawn'));
    await sleep(1500);
    console.log(engine, dir, 'after the reload  ', JSON.stringify(await read()));
    if (touch !== 'no') { await page.mouse.move(700, 500); await page.mouse.wheel(0, 60); await sleep(1200); }
    let last = await read();
    console.log(engine, dir, 'a notch of the wheel', JSON.stringify(last));
    while (Date.now() - tr < 66000 && Date.now() - T0 < 112000) {
      await sleep(400);
      const now = await read();
      if (now.d3top !== last.d3top || JSON.stringify(now.min) !== JSON.stringify(last.min)) console.log(engine, dir, ((Date.now() - tr) / 1000).toFixed(1) + ' s after the reload, untouched:', JSON.stringify(now), 'the diagram being read moved', now.d3top - last.d3top, 'px');
      last = now;
    }
    console.log(engine, dir, 'end', JSON.stringify(last), errors);
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
