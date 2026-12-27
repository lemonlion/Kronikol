// lists every attempt's jobs of the given CI runs, in parallel, into ci/jobs/<run>-<attempt>.json
const fs = require('fs'), path = require('path'), { execFile } = require('child_process');
const sp = process.argv[2], from = +process.argv[3], to = +process.argv[4];
const runs = JSON.parse(fs.readFileSync(path.join(sp, 'ci-runs.json'), 'utf8')).filter(r => r.number >= from && r.number <= to);
const work = [];
for (const r of runs) for (let a = 1; a <= r.attempt; a++) work.push({ id: r.databaseId, a, n: r.number });
const gh = args => new Promise((res, rej) => execFile('gh', args, { maxBuffer: 1 << 28 }, (e, o, se) => e ? rej(new Error(se || e.message)) : res(o)));
(async () => {
  let i = 0, done = 0;
  await Promise.all(Array.from({ length: 12 }, async () => {
    while (i < work.length) {
      const w = work[i++];
      const f = path.join(sp, 'ci/jobs', `${w.id}-${w.a}.json`);
      if (fs.existsSync(f)) { done++; continue; }
      try { fs.writeFileSync(f, await gh(['api', `repos/lemonlion/Kronikol/actions/runs/${w.id}/attempts/${w.a}/jobs?per_page=100`])); done++; }
      catch (e) { console.log('ERR', w.n, w.id, w.a, e.message.slice(0, 200)); }
    }
  }));
  console.log(`${done} of ${work.length} attempts listed`);
})();
