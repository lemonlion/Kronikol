// what ran beside the lined-up bench on CI: from each "Passed X [d]" line's end time and duration
const fs = require('fs'), path = require('path');
const dir = path.join(process.argv[2], 'ci/logs');
const files = fs.readdirSync(dir).filter(f => /E2E_Remainder/.test(f)).sort((a, b) => parseInt(a) - parseInt(b));
const dur = s => { let t = 0; for (const m of s.matchAll(/(\d+)\s*(ms|h|m|s)\b/g)) t += +m[1] * { ms: 1, s: 1000, m: 60000, h: 3600000 }[m[2]]; return t; };
const med = v => { const s = [...v].sort((a, b) => a - b); return s[s.length >> 1]; };
const rows = [];
for (const f of files) {
  const tests = [];
  let first = null, last = null;
  for (const l of fs.readFileSync(path.join(dir, f), 'utf8').split(/\r?\n/)) {
    const m = l.match(/^(\S+Z)\s+(Passed|Failed)\s+(Kronikol\.\S+?)(\(.*\))?\s+\[(.*)\]\s*$/);
    if (!m) continue;
    const end = Date.parse(m[1]), d = dur(m[5]);
    tests.push({ name: m[3].split('.').slice(-2).join('.'), cls: m[3].split('.').slice(-2)[0], start: end - d, end, d });
  }
  const b = tests.find(t => /Lining_up_a_diagram_of_fifteen/.test(t.name));
  if (!b) continue;
  const t0 = Math.min(...tests.map(t => t.start)), t1 = Math.max(...tests.map(t => t.end));
  // mean number of other tests running at once while the fact ran
  let overlap = 0; const beside = {};
  for (const t of tests) { if (t === b) continue; const o = Math.min(t.end, b.end) - Math.max(t.start, b.start); if (o > 0) { overlap += o; beside[t.cls] = (beside[t.cls] || 0) + o; } }
  // the lane's length with every test, and the end of the class chain the fact is in (the Zoom collection runs one at a time)
  rows.push({ run: f.split('-').slice(0, 2).join('.'), n: tests.length, laneMin: (t1 - t0) / 60000, factMin: b.d / 60000, at: (b.start - t0) / 60000, endAt: (b.end - t0) / 60000, beside: overlap / b.d,
    top: Object.entries(beside).sort((x, y) => y[1] - x[1]).slice(0, 7).map(([k, v]) => `${k} ${(v / 1000).toFixed(0)}s`).join(', '), work: tests.reduce((a, t) => a + t.d, 0) / 60000 });
}
console.log('run      tests lane(min) fact(min) starts-at others-beside');
for (const r of rows.filter((_, i) => i % 6 === 0 || i > rows.length - 6)) console.log(r.run.padEnd(8), r.n, r.laneMin.toFixed(1).padStart(6), r.factMin.toFixed(1).padStart(8), r.at.toFixed(1).padStart(8), r.beside.toFixed(1).padStart(8), '|', r.top.slice(0, 190));
console.log(`\n${rows.length} runs: lane median ${med(rows.map(r => r.laneMin)).toFixed(1)} min, max ${Math.max(...rows.map(r => r.laneMin)).toFixed(1)}; fact median ${med(rows.map(r => r.factMin)).toFixed(1)} min (${(100 * med(rows.map(r => r.factMin / r.laneMin))).toFixed(0)}% of the lane); others beside it median ${med(rows.map(r => r.beside)).toFixed(1)}; fact share of all test minutes ${(100 * med(rows.map(r => r.factMin / r.work))).toFixed(1)}%`);
fs.writeFileSync(path.join(process.argv[2], 'lane.json'), JSON.stringify(rows, null, 1));
