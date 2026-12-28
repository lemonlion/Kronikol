// the run's timeline from arming to the click and from Back to the reading
const r = JSON.parse(require('fs').readFileSync(process.argv[2])).filter(x => x.trace)[+(process.argv[3] || 0)];
const click = r.at.t, pop = (r.trace.ev.find(e => e[1] === 'popstate') || [1e9])[0];
const rows = [...r.trace.ev.map(e => [e[0], 'ev', e.slice(1).join(' ')]), ...r.trace.fr.map(f => [f[0], 'fr', `y ${f[1]} top ${f[2]} | ${f[3]}`])].sort((a, b) => a[0] - b[0]);
console.log('off', r.off, 'later', r.offLater, 'saved', JSON.stringify(r.saved), 'atClick', r.at.place.at, r.at.place.dy, 'click at', click, 'back at', pop);
for (const [t, k, s] of rows) if ((t > click - 1600 && t < click + 400) || (t > pop - 20 && t < pop + 900)) console.log(String(t).padStart(8), k, s.slice(0, 230));
