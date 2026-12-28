const pw = require(process.argv[2]);
(async () => { const b = await pw.webkit.launch({ headless: true }), p = await b.newPage({ viewport: { width: 900, height: 600 } });
  await p.setContent('<body style="margin:0">' + [...Array(30).keys()].map(i => `<div id="b${i}" style="height:300px">b${i}</div>`).join(''));
  const r = await p.evaluate(async () => { scrollTo(0, 3000); await new Promise(r => setTimeout(r, 200)); const y0 = scrollY; document.getElementById('b2').style.height = '800px'; await new Promise(r => setTimeout(r, 300)); return { supports: CSS.supports('overflow-anchor', 'auto'), y0, y1: scrollY, ua: navigator.userAgent.match(/Version\/[\d.]+/)[0] }; });
  console.log(b.version(), JSON.stringify(r)); await b.close(); })();
