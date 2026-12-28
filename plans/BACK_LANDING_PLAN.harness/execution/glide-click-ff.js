// A chip of the pinned bar's filters pressed with the mouse (down, 80 ms, up) while the page is still gliding from the wheel.
// node glide-click.js <engine> <variants> <mode: wheel|raf> [hold ms]
const L = require('./lib.js');
const [, , engine, vs = 'iold,inew', mode = 'raf', hold = '80'] = process.argv;
(async () => {
  const b = await L.launch(engine, engine === 'firefox' ? { firefoxUserPrefs: { 'general.smoothScroll': true, 'general.smoothScroll.mouseWheel': true, 'ui.prefersReducedMotion': 0, 'general.smoothScroll.mouseWheel.durationMinMS': 200, 'general.smoothScroll.mouseWheel.durationMaxMS': 400 } } : {});
  for (const v of vs.split(',')) for (let run = 0; run < 3; run++) {
    const p = await L.open(b, v, 'long');
    await p.mouse.click(4, 400);
    await p.mouse.move(640, 500); await p.mouse.wheel(0, 900); await L.still(p);
    await p.locator('.nav-filters-toggle').click();
    await L.sleep(400);
    const chip = p.locator(".filtering-box .tag-toggle[data-tag='area-12']");
    const bb = await chip.boundingBox();
    const inView = bb && bb.y > 0 && bb.y < 690;
    await p.evaluate(() => {
      const first = () => { const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom; const s = [...document.querySelectorAll('details.feature')].find(f => f.getBoundingClientRect().top >= bar); return [s, s && s.getBoundingClientRect().top]; };
      window.addEventListener('pointerdown', () => { window.__down = { y: scrollY, t: performance.now() }; }, true);
      window.addEventListener('click', () => { const [f, top] = first(); window.__f = f; window.__was = top; window.__clicked = { y: scrollY, t: performance.now(), name: f && f.querySelector('summary').textContent.trim().slice(0, 12) }; }, true);
      window.__log.length = 0;
    });
    await p.mouse.move(640, 600);
    if (mode === 'raf') await p.evaluate(() => { let n = 0; const t0 = performance.now(); (function glide() { scrollBy(0, 9); if (performance.now() - t0 < 600 && !window.__clicked) requestAnimationFrame(glide); })(); });
    else await p.mouse.wheel(0, 500);
    await p.mouse.move(bb.x + bb.width / 2, bb.y + bb.height / 2);
    const n = await L.count(p);
    await p.mouse.down(); await L.sleep(+hold); await p.mouse.up();
    await p.waitForFunction(() => decodeURIComponent(location.hash).includes('area-12'), null, { timeout: 8000 }).catch(() => console.log('  no filter entry', bb, inView));
    await L.still(p);
    const at = await p.evaluate(() => ({ down: window.__down, clicked: window.__clicked, was: window.__was, log: window.__log.slice(0, 12) }));
    await L.back(p); await L.still(p);
    const now = await p.evaluate(() => window.__f ? window.__f.getBoundingClientRect().top : null);
    console.log(`${engine} ${v} ${mode}: at the press y ${at.down && Math.round(at.down.y)}, at the click y ${at.clicked && Math.round(at.clicked.y)} (${at.clicked && at.clicked.name} at ${Math.round(at.was)}), after Back ${Math.round(now)}: OFF BY ${Math.round(now - at.was)}`);
    if (Math.abs(now - at.was) > 3 && run === 0) console.log('   ' + at.log.map(x => JSON.stringify(x)).join('\n   ').slice(0, 1500));
    await p.context().close();
  }
  await b.close();
})().catch(e => { console.error(e); process.exit(1); });
