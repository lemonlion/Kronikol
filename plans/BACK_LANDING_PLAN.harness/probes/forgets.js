// A bare page, none of the report's code: does an element drawn once and skipped again keep the size it was drawn at?
// node forgets.js --engine webkit [--read 0]   --read 1: a script reads a box shortly after each scroll, as any page might
const path = require('path'), fs = require('fs');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = path.join(__dirname, 'pages', 'forgets.html');
fs.writeFileSync(file, `<!DOCTYPE html><title>contain-intrinsic-size: auto</title><style>body{margin:0}section{content-visibility:auto;contain-intrinsic-size:auto 150px}div{height:20px}</style>
${[...Array(400).keys()].map(i => `<section id="s${i}"><div>${i}</div></section>`).join('')}`);
(async () => {
  const b = await pw[args.engine].launch({ headless: true }), p = await b.newPage({ viewport: { width: 900, height: 700 } });
  for (const read of args.read ? [+args.read] : [0, 1]) {
    await p.goto('file:///' + file.replace(/\\/g, '/'));
    const r = await p.evaluate(async read => {
      const drawn = new Set(), again = new Set(), forgot = new Set();
      // as the browser says it skips one drawn before: the height it counts at now (20 px where it was remembered)
      document.addEventListener('contentvisibilityautostatechange', e => { if (!e.skipped) drawn.add(e.target); else if (drawn.has(e.target)) { again.add(e.target); if (e.target.getBoundingClientRect().height > 21) forgot.add(e.target.id); } }, true);
      // a script of the page's own that reads one box a moment after each scroll, and on a timer after that
      if (read) addEventListener('scroll', () => { for (const ms of [0, 8, 20, 40, 80, 150]) setTimeout(() => document.body.getBoundingClientRect(), ms); });
      for (const y of [6000, 14000, 22000, 9000, 17000, 3000]) { scrollTo(0, y); await new Promise(r => setTimeout(r, 400)); }
      await new Promise(r => setTimeout(r, 400));
      const out = [...again].filter(s => !s.checkVisibility || !s.firstElementChild.checkVisibility({ contentVisibilityAuto: true }));
      const lost = out.filter(s => s.getBoundingClientRect().height > 21);
      return { drawn: drawn.size, skippedAgain: out.length, lost: lost.length, forgot: forgot.size, ids: [...forgot].slice(0, 8).join(' ') };
    }, read);
    console.log((args.engine + (args.pkg ? ' (newer)' : '')).padEnd(16), read ? 'a script reads a box after each scroll' : 'no script reads anything            ', `drawn ${r.drawn}, skipped again ${r.skippedAgain}, back at 150 px as it was skipped: ${r.forgot}, at the end: ${r.lost}`, r.ids);
  }
  await b.close();
})().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
