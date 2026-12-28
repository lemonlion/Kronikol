// the short runs' timeline: node shows.js out/x.json [index] ; without an index, the run whose last move came latest after its note
const all = JSON.parse(require('fs').readFileSync(process.argv[2])).filter(x => !x.error);
const r = process.argv[3] ? all[+process.argv[3]] : all.slice().sort((a, b) => (b.move - b.note) - (a.move - a.note))[0];
const rows = [...r.trace.ev.map(e => [e[0], 'ev', e.slice(1).join(' ')]), ...r.trace.fr.map(f => [f[0], 'fr', `y ${f[1]} top ${f[2]} | ${f[3]}`])].sort((a, b) => a[0] - b[0]);
console.log('off', r.off, 'put', JSON.stringify(r.put), 'real', r.real, 'scroll', r.scroll, 'note', r.note, 'move', r.move, 'down', r.down);
for (const [t, k, s] of rows) if (t > r.scroll - 700 && t < r.down + 30) console.log(String(t).padStart(8), k, s.replace(/"id":"[^"]*",?/, '').slice(0, 210));
