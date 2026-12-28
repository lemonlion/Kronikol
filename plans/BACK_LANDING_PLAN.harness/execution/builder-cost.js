// typing in the search builder, released against changed: readings taken, and how long each keydown holds the page
const L = require('./lib.js');
const engine = process.argv[2], fixes = (process.argv[3] || 'big-open').split(','), vs = (process.argv[4] || 'iold,inew').split(',');
(async () => {
  const b = await L.launch(engine);
  for (const f of fixes) for (const v of vs) {
    const p = await L.open(b, v, f);
    await L.sleep(500);
    await p.mouse.click(4, 400);
    await p.mouse.move(640, 400); await p.mouse.wheel(0, 1500); await L.still(p);
    await p.keyboard.press('/');
    await p.waitForFunction(() => { const d = document.getElementById('search-dialog'); return d && d.open; }, null, { timeout: 10000 });
    await L.sleep(1500);
    await p.evaluate(() => { window.__log.length = 0; window.__ev = [];
      // from the browser's own time stamp of the key to the end of its handling on the page
      const inp = document.getElementById('search-input');
      inp.addEventListener('keydown', e => { const t = e.timeStamp; window.__ev.push(Math.round(performance.now() - t)); });
    });
    const text = 'milk scenario';
    await p.keyboard.type(text, { delay: 120 });
    await L.sleep(300);
    const r = await p.evaluate(() => ({ notes: window.__log.filter(x => x.k === 'note').map(x => x.ms), ev: window.__ev }));
    const sum = a => Math.round(a.reduce((x, y) => x + y, 0));
    console.log(`${engine} ${f} ${v}: ${text.length} keys, ${r.notes.length} readings, ${sum(r.notes)} ms in all; keydown to its handler, ms: ${r.ev.join(' ')}`);
    await p.context().close();
  }
  await b.close();
})().catch(e => { console.error(e); process.exit(1); });
