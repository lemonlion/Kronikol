// What lining up holds a toggle back by, read where it arises: the time in its functions and the wait on its promise (which
// has the outline's drawing in it when there is one). New states (never drawn) and states drawn before, on one page.
const { open, med } = require('./lib.js');
const [file, name, rounds] = process.argv.slice(2);
(async () => {
  const p = await open(file, { init: [] });
  await p.page.evaluate(() => {
    const lu = window.__own = { ms: 0, wait: 0, outlines: [] };
    for (const n of ['_lineUpParts', '_lineUpCheck', '_lineUpPlace']) {
      const f = window[n];
      window[n] = function () {
        const t = performance.now(), r = f.apply(this, arguments); lu.ms += performance.now() - t;
        if (n !== '_lineUpParts' || !r) return r;
        const t1 = performance.now(); return r.then(x => { lu.wait += performance.now() - t1; return x; });
      };
    }
    const render = window.plantuml.render;
    window.plantuml.render = function (lines, id, o) { if (o && o.aside) lu.outlines.push(lines.length); return render.apply(this, arguments); };
  });
  const own = () => p.page.evaluate(() => { const o = window.__own, r = { ms: o.ms, wait: o.wait, outlines: o.outlines }; window.__own.ms = window.__own.wait = 0; window.__own.outlines = []; return r; });
  const rows = [];
  await own();
  for (let r = 0; r <= +rounds; r++) for (const s of ['collapsed', 'truncated']) { const t = await p.toggle(s); rows.push({ r, s, ...t, own: await own() }); }
  const show = (k, v) => console.log(`${name} ${k}: ${v.map(x => `${x.s[0]} own ${x.own.ms.toFixed(1)}+${x.own.wait.toFixed(1)} of ${x.fact.toFixed(0)} ms (${((x.own.ms + x.own.wait) / x.fact * 100).toFixed(2)}%) renders ${x.renders} outlines [${x.own.outlines}] pass ${x.pass} layouts ${x.layouts}`).join('; ')}`);
  show('first', rows.filter(x => x.r === 0)); const back = rows.filter(x => x.r > 0); show('back', back.slice(0, 4));
  console.log(`${name} back: own share median ${(med(back.map(x => (x.own.ms + x.own.wait) / x.fact)) * 100).toFixed(2)}%, worst ${(Math.max(...back.map(x => (x.own.ms + x.own.wait) / x.fact)) * 100).toFixed(2)}%, stretch ${(await p.stretch()).toFixed(2)}`);
  await p.close();
})().catch(e => { console.error(name, String(e).slice(0, 300)); process.exit(1); });
