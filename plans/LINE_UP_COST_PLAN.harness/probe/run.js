// node run.js <page> <rounds> <name> [aa]: the fact's protocol (one uncounted round, then the ways alternating), every reading kept
const { open, half, med } = require('./lib.js');
const [file, rounds, name, aa] = process.argv.slice(2);
(async () => {
  const t0 = Date.now(), p = await open(file), rows = [];
  for (let r = 0; r <= +rounds; r++) for (const up of r % 2 === 0 ? [true, false] : [false, true]) {
    await p.lineUp(aa ? true : up);
    for (const s of ['collapsed', 'truncated']) rows.push({ r, up, s, ...(await p.toggle(s)) });
  }
  const stretch = await p.stretch(); await p.close();
  const v = rows.filter(x => x.r > 0), of = (up, s, k) => v.filter(x => x.up === up && x.s === s).map(x => x[k]);
  const stat = k => ['collapsed', 'truncated'].reduce((a, s) => a + half(of(true, s, k)), 0) / ['collapsed', 'truncated'].reduce((a, s) => a + half(of(false, s, k)), 0) - 1;
  const without = ['collapsed', 'truncated'].reduce((a, s) => a + half(of(false, s, 'fact')), 0), st = Math.min(5, Math.max(1, stretch));
  const excess = stat('fact'), old = .05 + 34 * st / without, now = .05 * st + 34 * st / without;
  const m = (up, k) => med(v.filter(x => x.up === up).map(x => x[k])), pr = x => (x * 100).toFixed(1) + '%';
  const uniq = (up, k) => [...new Set(v.filter(x => x.up === up).map(x => x[k]))].sort((a, b) => a - b).join('/');
  console.log(`${name.padEnd(16)} fact ${pr(excess).padStart(6)} (5% budget ${pr(old)} ${excess > old ? 'FAIL' : 'pass'}, today's ${pr(now)} ${excess > now ? 'FAIL' : 'pass'}, stretch ${st.toFixed(2)}) | to rest: cpu ${pr(stat('cpu')).padStart(6)} layout ${pr(stat('layout')).padStart(6)} | lined/plain renders ${uniq(true, 'renders')} | ${uniq(false, 'renders')}, outlines ${uniq(true, 'aside')}, pass ${uniq(true, 'pass')}, layouts ${uniq(true, 'layouts')} | ${uniq(false, 'layouts')} | own ${m(true, 'luMs').toFixed(1)} ms of ${m(true, 'fact').toFixed(0)} = ${pr(med(v.filter(x => x.up).map(x => x.luMs / x.fact)))} | ${((Date.now() - t0) / 1000).toFixed(0)} s`);
})().catch(e => { console.error(name, String(e).slice(0, 300)); process.exit(1); });
