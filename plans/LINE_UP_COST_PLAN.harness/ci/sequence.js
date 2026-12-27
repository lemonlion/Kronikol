// the failing runs' toggles in the order they ran: each against the median of its own state (both ways together)
const fs = require('fs'), path = require('path');
const h = JSON.parse(fs.readFileSync(path.join(process.argv[2], 'fact-history.json'), 'utf8')).filter(o => o.kinds && Object.keys(o.kinds).length === 4);
const med = v => { const s = [...v].sort((a, b) => a - b); return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2; };
const cols = [];
for (let r = 1; r <= 7; r++) for (const up of r % 2 === 0 ? [true, false] : [false, true]) for (const st of ['collapsed', 'truncated']) cols.push({ r, up, st });
console.log('run     ' + cols.map(c => `${c.r}${c.up ? 'L' : 'p'}${c.st[0]}`.padStart(5)).join(''));
const rel = [];
for (const o of h) {
  const m = Object.fromEntries(['collapsed', 'truncated'].map(s => [s, med([...o.kinds['lined up/' + s], ...o.kinds['not/' + s]])]));
  const row = cols.map(c => o.kinds[`${c.up ? 'lined up' : 'not'}/${c.st}`][c.r - 1] / m[c.st]);
  rel.push(row);
  console.log(`${o.num}.${o.att} ` + row.map(x => x.toFixed(2).padStart(5)).join(''));
}
console.log('median  ' + cols.map((_, i) => med(rel.map(r => r[i])).toFixed(2).padStart(5)).join(''));
// how alike the runs' load patterns are: the mean correlation of each run's sequence with the others' median
const corr = (a, b) => { const n = a.length, ma = a.reduce((x, y) => x + y) / n, mb = b.reduce((x, y) => x + y) / n; let sab = 0, sa = 0, sb = 0; for (let i = 0; i < n; i++) { sab += (a[i] - ma) * (b[i] - mb); sa += (a[i] - ma) ** 2; sb += (b[i] - mb) ** 2; } return sab / Math.sqrt(sa * sb); };
rel.forEach((r, k) => { const others = cols.map((_, i) => med(rel.filter((_, j) => j !== k).map(x => x[i]))); console.log(`${h[k].num}.${h[k].att} correlation with the other runs' median sequence: ${corr(r, others).toFixed(2)}`); });
