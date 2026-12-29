// node before-load.js <engine>   a page written anew with document.open, as a compressed report is, whose own load event is still to
// come: which ways of going somewhere add an entry?
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), http = require('http');
const engine = process.argv[2];
const page = '<!DOCTYPE html><html><head><title>Page</title></head><body>loading</body></html>';
const server = http.createServer((q, r) => {
  if (q.url.startsWith('/slow')) { setTimeout(() => { r.setHeader('content-type', 'image/gif'); r.end(Buffer.from('R0lGODlhAQABAAAAACw=', 'base64')); }, 9000); return; }
  r.setHeader('content-type', 'text/html'); r.end(q.url === '/before' ? '<title>Before</title>before' : page);
});
server.listen(0, '127.0.0.1', async () => {
  const at = 'http://127.0.0.1:' + server.address().port, b = await pw[engine].launch({ headless: true });
  const again = () => { document.open(); document.write('<title>Page</title><p><a id="link" href="#b">to b</a> <button id="push">push</button></p><div style="height:3000px"></div><p id=b>b</p><div style="height:3000px"></div><img src="/slow.gif">'); document.close(); document.getElementById('push').onclick = () => history.pushState({ a: 1 }, '', '#b'); };
  const ways = {
    'location.hash by a timer': async p => { await p.evaluate(() => { setTimeout(() => { location.hash = '#b'; }, 700); }); },
    'pushState by a timer': async p => { await p.evaluate(() => { setTimeout(() => { history.pushState({ a: 1 }, '', '#b'); }, 700); }); },
    'pushState in a click': async p => { await p.mouse.click(...await mid(p, '#push')); },
    'a link clicked': async p => { await p.mouse.click(...await mid(p, '#link')); },
    'an address gone to (typed)': async p => { await p.goto(at + '/page#b', { waitUntil: 'commit' }); },
  };
  const mid = async (p, sel) => { const r = await p.locator(sel).boundingBox(); return [r.x + r.width / 2, r.y + r.height / 2]; };
  await Promise.all(Object.entries(ways).map(async ([name, go]) => {
    const p = await (await b.newContext()).newPage();
    await p.goto(at + '/before'); await p.goto(at + '/page'); await p.waitForTimeout(300);
    await p.evaluate(again); await p.waitForTimeout(300);
    const n = await p.evaluate(() => history.length);
    await go(p); await p.waitForTimeout(1200);
    const m = await p.evaluate(() => [history.length, document.readyState, location.hash]);
    await p.goBack({ waitUntil: 'commit' }).catch(e => console.log(name, String(e).slice(0, 80))); await p.waitForTimeout(700);
    console.log(`${engine.padEnd(8)} ${name.padEnd(28)} entries ${n} -> ${m[0]} (${m[1]}, ${m[2]})   Back shows ${await p.title()} ${new URL(p.url()).hash}`);
  }));
  await b.close(); server.close(); process.exit(0);
});
