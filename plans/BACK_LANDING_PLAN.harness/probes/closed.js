// How tall a closed scenario's content really is, across reports and widths: node closed.js file.html [file.html ...]
const path = require('path');
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
(async () => {
  const b = await pw.chromium.launch({ headless: true });
  for (const f of process.argv.slice(2)) for (const width of [1280, 390]) {
    const p = await b.newPage({ viewport: { width, height: 900 } });
    try {
      await p.goto('file:///' + path.resolve(f).replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached', timeout: 20000 }); await p.waitForTimeout(400);
      const r = await p.evaluate(() => {
        document.querySelectorAll('details.feature, details.rule').forEach(d => { d.open = true; });
        const out = {}, all = [...document.querySelectorAll('details.scenario')]; let n = 0;
        for (const s of all) {
          if (s.open) continue;
          s.style.contentVisibility = 'visible';
          const cs = getComputedStyle(s), h = s.getBoundingClientRect().height; if (!h) continue; n++;
          const k = (h - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom) - parseFloat(cs.borderBottomWidth) - parseFloat(cs.borderTopWidth)).toFixed(1);
          out[k] = (out[k] || 0) + 1;
        }
        return { n, all: all.length, fs: getComputedStyle(document.documentElement).getPropertyValue('--kron-fs-body').trim(), out };
      });
      console.log(path.basename(f).slice(0, 44).padEnd(45), String(width).padEnd(5), `closed ${r.n} of ${r.all}`, 'font', r.fs, JSON.stringify(r.out));
    } catch (e) { console.log(path.basename(f), width, String(e).split('\n')[0]); }
    await p.close();
  }
  await b.close();
})();
