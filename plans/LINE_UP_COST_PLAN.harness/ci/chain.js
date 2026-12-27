// per run: how many tests run at once, each collection's chain, and what ends the lane
const fs = require('fs'), path = require('path');
const sp = process.argv[2], tests = process.argv[3], dir = path.join(sp, 'ci/logs');
const coll = {};
for (const f of fs.readdirSync(tests).filter(f => f.endsWith('.cs'))) {
  const t = fs.readFileSync(path.join(tests, f), 'utf8');
  for (const m of t.matchAll(/((?:\[[^\n]*\]\s*)*)public (?:sealed |abstract |partial )*class (\w+)/g)) { const c = m[1].match(/Collection\((?:PlaywrightCollections\.)?(\w+)/); if (c) coll[m[2]] = c[1]; }
}
const dur = s => { let t = 0; for (const m of s.matchAll(/(\d+)\s*(ms|h|m|s)\b/g)) t += +m[1] * { ms: 1, s: 1000, m: 60000, h: 3600000 }[m[2]]; return t; };
const med = v => { const s = [...v].sort((a, b) => a - b); return s[s.length >> 1]; };
const out = [];
for (const f of fs.readdirSync(dir).filter(f => /E2E_Remainder/.test(f))) {
  const num = +f.split('-')[0]; if (num < 1343) continue;
  const v = [];
  for (const l of fs.readFileSync(path.join(dir, f), 'utf8').split(/\r?\n/)) {
    const m = l.match(/^(\S+Z)\s+(Passed|Failed)\s+(Kronikol\.\S+?)(\(.*\))?\s+\[(.*)\]\s*$/);
    if (m) { const end = Date.parse(m[1]), d = dur(m[5]), p = m[3].split('.'); v.push({ cls: p[p.length - 2], name: p[p.length - 1], start: end - d, end, d }); }
  }
  const t0 = Math.min(...v.map(t => t.start)), t1 = Math.max(...v.map(t => t.end)), by = {};
  for (const t of v) { const c = coll[t.cls] || t.cls; (by[c] = by[c] || { d: 0, first: Infinity, last: 0, n: 0 }); by[c].d += t.d; by[c].n++; by[c].first = Math.min(by[c].first, t.start); by[c].last = Math.max(by[c].last, t.end); }
  out.push({ run: f.split('-').slice(0, 2).join('.'), len: (t1 - t0) / 60000, avg: v.reduce((a, t) => a + t.d, 0) / (t1 - t0), by, t0, bench: v.find(t => /^Lining_up/.test(t.name)) });
}
const last = out[out.length - 1];
console.log(`run ${last.run}: ${last.len.toFixed(1)} min, ${last.avg.toFixed(1)} tests at once on average. Collections by time:`);
for (const [c, b] of Object.entries(last.by).sort((a, b) => b[1].d - a[1].d).slice(0, 10)) console.log(`  ${c.padEnd(34)} ${b.n} tests, ${(b.d / 60000).toFixed(1)} min of tests, runs from ${((b.first - last.t0) / 60000).toFixed(1)} to ${((b.last - last.t0) / 60000).toFixed(1)} min`);
const cs = ['Zoom', 'Notes', 'Search', 'Diagrams', 'Reports', 'Scenarios', 'Mobile'];
console.log(`\n${out.length} runs from 1343 on, medians: lane ${med(out.map(o => o.len)).toFixed(1)} min, ${med(out.map(o => o.avg)).toFixed(1)} at once; chain minutes: ` + cs.map(c => `${c} ${med(out.map(o => (o.by[c] || { d: 0 }).d / 60000)).toFixed(1)} (ends ${med(out.map(o => o.by[c] ? (o.by[c].last - o.t0) / 60000 : 0)).toFixed(1)})`).join(', '));
console.log(`the bench is ${med(out.map(o => 100 * o.bench.d / o.by.Zoom.d)).toFixed(0)}% of the Zoom collection's time`);
