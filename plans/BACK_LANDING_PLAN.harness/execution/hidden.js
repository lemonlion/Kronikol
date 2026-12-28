// What a report can tell of itself in a frame its page hides (display: none, visibility: hidden, zero size), in each engine.
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
(async () => {
  for (const e of (process.argv[2] || 'chromium').split(',')) {
    const b = await pw[e].launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1000, height: 700 } })).newPage();
    await p.setContent(`<iframe style="width:900px;height:600px;border:0" srcdoc="<body style='margin:0'><div id='a' style='height:3000px'>text</div></body>"></iframe>`);
    const f = p.frames()[1]; await f.waitForSelector('#a'); await f.evaluate(() => scrollTo(0, 500));
    const say = () => f.evaluate(() => JSON.stringify({ innerHeight, clientHeight: document.documentElement.clientHeight, y: scrollY, hits: document.elementsFromPoint(100, 100).length, rects: document.getElementById('a').getClientRects().length, top: document.getElementById('a').getBoundingClientRect().top, vis: document.visibilityState }));
    console.log(e.padEnd(9), 'shown          ', await say());
    for (const [n, css] of [['display none', 'display:none'], ['visibility', 'visibility:hidden'], ['height 0', 'height:0']]) {
      await p.evaluate(css => { const i = document.querySelector('iframe'); i.dataset.was = i.getAttribute('style'); i.style.cssText += ';' + css; }, css);
      await new Promise(r => setTimeout(r, 250));
      console.log(e.padEnd(9), n.padEnd(15), await say());
      await p.evaluate(() => { const i = document.querySelector('iframe'); i.setAttribute('style', i.dataset.was); }); await new Promise(r => setTimeout(r, 200));
    }
    await b.close();
  }
})().catch(e => { console.error(String(e).slice(0, 300)); process.exit(1); });
