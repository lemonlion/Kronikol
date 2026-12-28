const all = JSON.parse(require('fs').readFileSync(process.argv[2])).filter(x => !x.error);
const want = process.argv[3] === 'ok' ? r => Math.abs(r.off) <= 2 : r => Math.abs(r.off) > 2;
const r = all.filter(want)[+(process.argv[4] || 0)]; if (!r) { console.log('none'); process.exit(); }
console.log('off', r.off, 'put', JSON.stringify(r.put), 'real', r.real);
for (const e of r.trace.ev) if (e[0] > r.scroll - 450 && e[0] < r.down + 40) console.log(String((e[0] - r.scroll).toFixed(0)).padStart(6), e.slice(1).map(x => String(x)).join(' ').replace(/"id":"[^"]*",?/, '').slice(0, 330));
