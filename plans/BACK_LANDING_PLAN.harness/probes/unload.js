// Which last write of history.state is there after a reload, and after a return from another page: node unload.js <engine>
// One page per event, so no write covers another. A real click first, as a browser may ignore a page never touched.
const path = require('path'), fs = require('fs');
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const dir = path.join(__dirname, 'pages-unload'); fs.mkdirSync(dir, { recursive: true });
const file = f => 'file:///' + path.join(dir, f).replace(/\\/g, '/');
const events = ['beforeunload', 'pagehide', 'visibilitychange'];
fs.writeFileSync(path.join(dir, 'other.html'), '<!DOCTYPE html><title>other</title><p>other</p>');
for (const e of events) fs.writeFileSync(path.join(dir, e + '.html'), `<!DOCTYPE html><title>${e}</title><p>x</p><script>window.found=JSON.stringify(history.state); window.persisted=null;
addEventListener('pageshow',v=>{ persisted=v.persisted; });
${e === 'visibilitychange' ? 'document' : 'window'}.addEventListener('${e}',()=>{ ${e === 'visibilitychange' ? "if (document.visibilityState==='hidden') " : ''}history.replaceState({n:'written in ${e}'},''); });</script>`);
(async () => {
  const engine = process.argv[2], b = await pw[engine].launch({ headless: true });
  for (const e of events) {
    const p = await b.newPage(); await p.goto(file(e + '.html')); await p.mouse.click(5, 50);
    const got = [];
    for (let i = 0; i < 3; i++) { await p.evaluate(() => history.replaceState({ n: 'before' }, '')); await p.reload(); got.push(await p.evaluate(() => found)); await p.mouse.click(5, 50); }
    const back = [];
    for (let i = 0; i < 2; i++) { await p.evaluate(() => history.replaceState({ n: 'before' }, '')); await p.goto(file('other.html')); await p.goBack(); back.push(await p.evaluate(() => JSON.stringify(history.state) + (persisted ? ' (kept whole)' : ''))); await p.mouse.click(5, 50); }
    console.log(engine.padEnd(8), e.padEnd(17), 'reload:', [...new Set(got)].join(' | '), ' return:', [...new Set(back)].join(' | '));
    await p.close();
  }
  await b.close();
})().catch(e => { console.log(process.argv[2], String(e).split('\n')[0]); process.exit(1); });
