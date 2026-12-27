// one line per CI job: the lined-up bench fact's outcome, duration and numbers
const fs = require('fs'), path = require('path');
const dir = path.join(process.argv[2], 'ci/logs');
const runs = new Map(JSON.parse(fs.readFileSync(path.join(process.argv[2], 'ci-runs.json'), 'utf8')).map(r => [String(r.number), r]));
const files = fs.readdirSync(dir).filter(f => /E2E_Remainder/.test(f)).sort((a, b) => parseInt(a) - parseInt(b));
const out = [];
for (const f of files) {
  const [num, att] = f.split('-'), r = runs.get(num);
  const text = fs.readFileSync(path.join(dir, f), 'utf8').split(/\r?\n/).map(l => l.replace(/^\S+Z /, ''));
  const i = text.findIndex(l => /(Passed|Failed) .*Lining_up_a_diagram_of_fifteen/.test(l));
  const o = { num: +num, att: +att, sha: r.headSha.slice(0, 8), at: r.createdAt.slice(5, 16), outcome: null };
  if (i >= 0) {
    const m = text[i].match(/(Passed|Failed) .*\[(.*)\]/);
    o.outcome = m[1]; o.dur = m[2];
    if (m[1] === 'Failed') {
      const chunk = text.slice(i, i + 40).join('\n');
      o.kinds = Object.fromEntries([...chunk.matchAll(/(lined up|not), (collapsed|truncated):\s+([\d, ]+) ms/g)].map(x => [`${x[1]}/${x[2]}`, x[3].split(',').map(Number)]));
      const s = chunk.match(/summed: (\d+) ms lined up, (\d+) ms not; stretch ([\d.]+)/);
      if (s) { o.withRow = +s[1]; o.without = +s[2]; o.stretch = +s[3]; }
    }
  } else o.outcome = 'not run';
  const sum = text.find(l => /^\s*(Total tests|Test Run)/.test(l)); o.sum = sum;
  out.push(o);
}
fs.writeFileSync(path.join(process.argv[2], 'fact-history.json'), JSON.stringify(out, null, 1));
for (const o of out) console.log(o.num, o.att, o.sha, o.at, o.outcome, o.dur || '', o.withRow ? `with ${o.withRow} without ${o.without} = ${((o.withRow / o.without - 1) * 100).toFixed(1)}% stretch ${o.stretch}` : '');
