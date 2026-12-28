// What does the merged report's Components tab draw under a filter? node components.js <report.html> <hash> [<hash>...]
const { chromium } = require('C:/Code/Kronikol4J/playwright/node_modules/playwright-core');
const [file, ...hashes] = process.argv.slice(2);
(async () => {
  const browser = await chromium.launch();
  try {
    await Promise.all(hashes.map(async (hash, i) => {
      const page = await browser.newPage({ viewport: { width: 1400, height: 900 } });
      const t0 = Date.now();
      await page.goto('file:///' + file + (hash === '-' ? '#tab=components' : '#' + hash));
      const read = () => page.evaluate(() => {
        const host = document.getElementById('component-diagram');
        const svg = host && host.querySelector('.plantuml-browser svg');
        const source = host && host.querySelector('.plantuml-browser') && host.querySelector('.plantuml-browser').getAttribute('data-plantuml');
        const note = host && host.querySelector('.filtered-note-text');
        const shown = [...document.querySelectorAll('details.scenario')].filter(e => e.style.display !== 'none').length;
        return svg ? { note: note ? note.textContent : null, shown, source, box: svg.getAttribute('viewBox') || (svg.getAttribute('width') + 'x' + svg.getAttribute('height')) } : null;
      });
      await page.waitForFunction(() => { const s = document.querySelector('#component-diagram .plantuml-browser svg'); return !!s; }, null, { timeout: 60000, polling: 200 });
      // settled: no drawing on its way and the source unchanged for two seconds
      await page.waitForFunction(() => {
        const el = document.querySelector('#component-diagram .plantuml-browser');
        const busy = !!el.querySelector('[id*="-render-tmp-"]');
        const now = el.getAttribute('data-plantuml');
        if (busy || window.__src !== now) { window.__src = now; window.__at = performance.now(); return false; }
        return performance.now() - window.__at > 2000;
      }, null, { timeout: 60000, polling: 200 });
      const r = await read();
      const lines = (r.source || '').split('\n').map(l => l.trim());
      const nodes = lines.map(l => /^(?:rectangle|database|collections|queue|hexagon) "(?:\*\*)?([^"*\\]+)/.exec(l)).filter(Boolean).map(m => m[1]);
      const edges = lines.filter(l => /-\[?.*->|-->/.test(l) && / : "/.test(l));
      console.log(`#${hash}\n  scenarios shown: ${r.shown}  drawn: ${nodes.length} components, ${edges.length} connections  box ${r.box}  ${Date.now() - t0} ms\n  components: ${nodes.join(', ')}\n  note: ${r.note}\n  ` + edges.slice(0, 4).join('\n  '));
      if (process.env.SHOT) await page.locator('#component-diagram').screenshot({ path: `${process.env.SHOT}-${i}.png` });
    }));
  } finally { await browser.close(); }
})().catch(e => { console.error(String(e).slice(0, 600)); process.exitCode = 1; });
