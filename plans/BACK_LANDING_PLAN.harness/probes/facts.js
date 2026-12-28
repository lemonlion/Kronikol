// Platform facts, on a bare page of tall blocks: node facts.js <engine>
const path = require('path'), fs = require('fs');
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.join(__dirname, 'pages', f).replace(/\\/g, '/');
fs.writeFileSync(path.join(__dirname, 'pages', 'bare.html'), `<!DOCTYPE html><title>bare</title><body style="margin:0">${[...Array(40).keys()].map(i => `<div id="b${i}" style="height:300px">block ${i} <a id="a${i}" href="#b30">to 30</a></div>`).join('')}
<script>history.scrollRestoration='manual'; window.log=[]; history.replaceState({n:0},'');
addEventListener('popstate',e=>log.push(['popstate',Math.round(scrollY),JSON.stringify(e.state)]));
addEventListener('hashchange',()=>log.push(['hashchange',Math.round(scrollY)]));
addEventListener('scroll',()=>log.push(['scroll',Math.round(scrollY)]));
addEventListener('pagehide',()=>{ try { history.replaceState({n:'written in pagehide'},''); } catch(e) {} });
addEventListener('visibilitychange',()=>{ if (document.visibilityState==='hidden') sessionStorage.hid='1'; });</script>`);
(async () => {
  const e = process.argv[2], b = await pw[e].launch({ headless: true }), p = await b.newPage({ viewport: { width: 900, height: 600 } });
  const say = (...a) => console.log(e.padEnd(8), ...a);
  await p.goto(file('bare.html')); await p.mouse.click(5, 100);
  // a traversal: two entries, scrolled apart; where does the page stand as popstate fires?
  await p.evaluate(() => { scrollTo(0, 2000); history.pushState({ n: 1 }, '', '#x'); scrollTo(0, 7000); log.length = 0; });
  await p.waitForTimeout(200); await p.evaluate(() => { log.length = 0; }); await p.goBack(); await p.waitForTimeout(300);
  say('Back from y 7000, manual restoration:', JSON.stringify(await p.evaluate(() => log)));
  // a fragment navigation by a native link
  await p.evaluate(() => { scrollTo(0, 1500); }); await p.waitForTimeout(200); await p.evaluate(() => { log.length = 0; });
  await p.locator('#a5').click(); await p.waitForTimeout(400);
  say('native link to #b30 (at 9000) from y 1500:', JSON.stringify(await p.evaluate(() => log)));
  // the state written in pagehide, after a reload and after a return from another page
  await p.evaluate(() => history.replaceState({ n: 'written before' }, '')); await p.reload(); say('state after a reload:', await p.evaluate(() => JSON.stringify(window.first = history.state)), '(the page itself writes {n:0} as it loads)');
  await b.close();
  // read before the page's own write
  fs.writeFileSync(path.join(__dirname, 'pages', 'bare2.html'), `<!DOCTYPE html><title>bare2</title><p>x</p><script>window.found=JSON.stringify(history.state);
addEventListener('pagehide',()=>{ history.replaceState({n:'written in pagehide'},''); });</script>`);
  const b2 = await pw[e].launch({ headless: true }), q = await b2.newPage(); await q.goto(file('bare2.html')); await q.mouse.click(5, 50);
  await q.evaluate(() => history.replaceState({ n: 'written before' }, '')); await q.reload(); say('after a reload the page finds', await q.evaluate(() => found));
  await q.evaluate(() => history.replaceState({ n: 'written before' }, '')); await q.goto(file('other.html')); await q.goBack(); await q.waitForTimeout(200); say('after a return by Back it finds', await q.evaluate(() => found));
  await b2.close();
})();
