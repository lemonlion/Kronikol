// The placeholder of a closed scenario: what the page's height and its drawing do with 150 px and with a row's own height.
// node rows.js --engine chromium --pages big-open.html,big-open.row.html
// Every feature is open (an author's choice, or Expand all). Wheels down a long report and up again, and counts what moved.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  for (const page of args.pages.split(',')) for (let run = 0; run < +(args.runs || 2); run++) {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 900 } }), p = await ctx.newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages-rel', page).replace(/\\/g, '/'));
    await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p);
    const out = await p.evaluate(async () => {
      const root = document.documentElement, frame = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }));
      await frame(); await frame();
      const h0 = root.scrollHeight, all = [...document.querySelectorAll('details.scenario')];
      // a jump into the middle: how many frames until nothing on the screen moves any more, and how far it moved
      const mid = all[Math.floor(all.length / 2)]; mid.scrollIntoView();
      let last = null, moved = 0, frames = 0, quiet = 0, t0 = performance.now();
      while (quiet < 4 && frames < 60) {
        await frame(); frames++;
        const seen = all.filter(s => { const r = s.getBoundingClientRect(); return r.bottom > 0 && r.top < innerHeight; }).map(s => [all.indexOf(s), Math.round(s.getBoundingClientRect().top)]);
        const key = JSON.stringify(seen); if (key === last) quiet++; else { quiet = 0; moved = frames; } last = key;
      }
      const jump = { frames: moved, ms: Math.round(performance.now() - t0), h: root.scrollHeight };
      // down the report a screen at a time, then up: the change of the page's height, and of what is read under a still scroll
      let slip = 0, slips = 0, worst = 0;
      for (const dir of [1, -1]) for (let i = 0; i < 14; i++) {
        scrollBy(0, dir * innerHeight * 0.8); const y = scrollY;
        const el = document.elementsFromPoint(innerWidth / 2, innerHeight / 2).map(e => e.closest('details.scenario')).find(Boolean); if (!el) continue;
        const a = el.getBoundingClientRect().top; await frame(); await frame(); await frame();
        const d = Math.abs(el.getBoundingClientRect().top - a); if (d > 1) { slips++; slip += d; worst = Math.max(worst, d); }
      }
      return { h0, jump, slips, slip: Math.round(slip), worst: Math.round(worst), h1: root.scrollHeight };
    });
    console.log(args.engine.padEnd(8), page.padEnd(20), `page ${out.h0} px as loaded; a jump to the middle still after ${out.jump.frames} frames (page ${out.jump.h}); 28 screens scrolled: what was read moved ${out.slips} times, ${out.slip} px in all, ${out.worst} at most; page ${out.h1} after`);
    await ctx.close();
  }
  await browser.close();
})().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
