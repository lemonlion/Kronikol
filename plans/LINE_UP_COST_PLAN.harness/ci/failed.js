// every test that failed the E2E (Remainder) lane since 5.7.0, with the first line of its message
const fs = require('fs'), path = require('path'), dir = path.join(process.argv[2], 'ci/logs'), by = {};
let jobs = 0, red = 0;
for (const f of fs.readdirSync(dir).filter(f => /E2E_Remainder/.test(f))) {
  const t = fs.readFileSync(path.join(dir, f), 'utf8').split(/\r?\n/).map(l => l.replace(/^\S+Z /, '')); jobs++; let any = false;
  t.forEach((l, i) => { const m = l.match(/^\s+Failed (Kronikol\.\S+?)(\(.*\))?\s+\[(.*)\]\s*$/); if (!m) return; any = true;
    const n = m[1].split('.').slice(-2).join('.'); (by[n] = by[n] || []).push(`${f.split('-').slice(0, 2).join('.')}: ${(t[i + 2] || '').trim().slice(0, 170)}`); });
  if (any) red++;
}
console.log(`${jobs} jobs, ${red} with a failed test`);
for (const [n, v] of Object.entries(by).sort((a, b) => b[1].length - a[1].length)) { console.log(`${v.length}x ${n}`); v.slice(0, 2).forEach(x => console.log('     ' + x)); }
