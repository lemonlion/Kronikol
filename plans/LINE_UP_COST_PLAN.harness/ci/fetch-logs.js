// downloads the logs of every attempt's job whose name matches, in parallel, into ci/logs/<number>-<attempt>-<slug>.log
const fs = require('fs'), path = require('path'), { execFile } = require('child_process');
const sp = process.argv[2], re = new RegExp(process.argv[3]), max = +process.argv[4] || 16, budgetMs = (+process.argv[5] || 100) * 1000;
const runs = JSON.parse(fs.readFileSync(path.join(sp, 'ci-runs.json'), 'utf8'));
const byId = new Map(runs.map(r => [String(r.databaseId), r]));
const work = [];
for (const f of fs.readdirSync(path.join(sp, 'ci/jobs'))) {
  const [id, a] = f.replace('.json', '').split('-'), r = byId.get(id);
  for (const j of JSON.parse(fs.readFileSync(path.join(sp, 'ci/jobs', f), 'utf8')).jobs)
    if (re.test(j.name) && j.conclusion !== 'cancelled' && j.conclusion !== 'skipped')
      work.push({ job: j.id, out: path.join(sp, 'ci/logs', `${r.number}-${a}-${j.name.replace(/[^A-Za-z0-9]+/g, '_')}.log`), attempt: j.run_attempt });
}
const t0 = Date.now(), have = work.filter(w => fs.existsSync(w.out)).length;
const todo = work.filter(w => !fs.existsSync(w.out));
let i = 0, ok = 0, err = {};
(async () => {
  await Promise.all(Array.from({ length: max }, async () => {
    while (i < todo.length && Date.now() - t0 < budgetMs) {
      const w = todo[i++];
      await new Promise(res => execFile('gh', ['api', `repos/lemonlion/Kronikol/actions/jobs/${w.job}/logs`], { maxBuffer: 1 << 29 }, (e, o, se) => {
        if (e) { const k = (se || e.message).slice(0, 90); err[k] = (err[k] || 0) + 1; } else { fs.writeFileSync(w.out, o); ok++; }
        res();
      }));
    }
  }));
  console.log(`${work.length} jobs match, ${have} already here, ${ok} fetched now, ${work.length - have - ok} left`, err, `${((Date.now() - t0) / 1000).toFixed(0)} s`);
})();
