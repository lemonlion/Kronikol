// what the eight failing runs' own toggles say: the statistic, its bootstrap spread, and a paired reading
const fs = require('fs'), path = require('path');
const h = JSON.parse(fs.readFileSync(path.join(process.argv[2], 'fact-history.json'), 'utf8'));
const fails = h.filter(o => o.kinds && Object.keys(o.kinds).length === 4);
const states = ['collapsed', 'truncated'];
const half = v => { const s = [...v].sort((a, b) => a - b), n = Math.ceil(s.length / 2); return s.slice(0, n).reduce((a, b) => a + b, 0) / n; };
const stat = k => (half(k['lined up/collapsed']) + half(k['lined up/truncated'])) / (half(k['not/collapsed']) + half(k['not/truncated'])) - 1;
let seed = 7; const rnd = () => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648;
const pct = x => (x * 100).toFixed(1).padStart(6) + '%';
const med = v => { const s = [...v].sort((a, b) => a - b); return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2; };
console.log('run  excess  stretch | bootstrap sd of the statistic, 5th..95th | paired per round (sum of both states): median, mean, rounds slower | spread within a kind (max/min)');
const all = [];
for (const o of fails) {
  const k = o.kinds, B = 4000, bs = [];
  for (let b = 0; b < B; b++) {
    const r = Array.from({ length: 7 }, () => Math.floor(rnd() * 7)); // rounds resampled whole, so a round's pairing is kept
    bs.push(stat(Object.fromEntries(Object.entries(k).map(([n, v]) => [n, r.map(i => v[i])]))));
  }
  bs.sort((a, b) => a - b);
  const m = bs.reduce((a, b) => a + b, 0) / B, sd = Math.sqrt(bs.reduce((a, b) => a + (b - m) ** 2, 0) / B);
  const w = Array.from({ length: 7 }, (_, i) => k['lined up/collapsed'][i] + k['lined up/truncated'][i]);
  const n = Array.from({ length: 7 }, (_, i) => k['not/collapsed'][i] + k['not/truncated'][i]);
  const ratios = w.map((x, i) => x / n[i] - 1);
  all.push(...ratios.map((r, i) => ({ r, round: i + 1, first: (i + 1) % 2 === 0 ? 'lined' : 'plain' })));
  const spread = Object.values(k).map(v => (Math.max(...v) / Math.min(...v)).toFixed(2)).join(' ');
  console.log(`${o.num}.${o.att} ${pct(stat(k))}   ${o.stretch}   | sd ${pct(sd)}  ${pct(bs[B * .05 | 0])} .. ${pct(bs[B * .95 | 0])} | ${pct(med(ratios))} ${pct(ratios.reduce((a, b) => a + b, 0) / 7)}  ${ratios.filter(r => r > 0).length}/7 | ${spread} | ${ratios.map(pct).join('')}`);
}
console.log('\nper-round ratios pooled over the failing runs:', all.length, 'rounds; median', pct(med(all.map(a => a.r))), 'mean', pct(all.reduce((a, b) => a + b.r, 0) / all.length));
for (const f of ['lined', 'plain']) { const v = all.filter(a => a.first === f).map(a => a.r); console.log(`  rounds with ${f} first: n ${v.length} median ${pct(med(v))} mean ${pct(v.reduce((a, b) => a + b, 0) / v.length)}`); }
for (let r = 1; r <= 7; r++) { const v = all.filter(a => a.round === r).map(a => a.r); console.log(`  round ${r}: median ${pct(med(v))}  ${v.map(pct).join('')}`); }
