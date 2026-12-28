// A window at the end of a page that shrinks and then grows inside the window: what does the engine do with the scroll?
const pw = require(process.argv[3] || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), engine = process.argv[2];
(async () => { const b = await pw[engine].launch({ headless: true });
  for (const how of ['as it is', 'none on html', 'none on body', 'none on html and body', 'none on html, shrink first']) {
    const p = await b.newPage({ viewport: { width: 900, height: 600 } });
    await p.setContent('<body style="margin:0"><div style="height:500px" id="a">a</div><details open id="t"><summary id="s" style="height:40px">title</summary><div id="d" style="height:500px">diagram</div></details><p id="foot" style="height:60px;margin:0">foot</p></body>');
    const r = await p.evaluate(async how => {
      const frames = n => new Promise(r => { (function f() { n-- ? requestAnimationFrame(f) : r(); })(); }), S = document.getElementById('s'), D = document.getElementById('d'), out = [];
      const say = t => out.push(t + ': y ' + Math.round(scrollY) + ' title ' + Math.round(S.getBoundingClientRect().top) + ' max ' + (document.documentElement.scrollHeight - innerHeight));
      const off = () => { if (/html/.test(how)) document.documentElement.style.overflowAnchor = 'none'; if (/body/.test(how)) document.body.style.overflowAnchor = 'none'; };
      scrollTo(0, 400); if (!/shrink first/.test(how)) off(); await frames(3); say('at 400');
      D.style.height = '250px'; await frames(3); if (/shrink first/.test(how)) off(); say('shrunk'); await frames(2);
      D.style.height = '1022px'; await frames(3); say('grown'); return out.join('   ');
    }, how);
    console.log(engine.padEnd(8), how.padEnd(28), r); await p.close();
  } await b.close(); })();
