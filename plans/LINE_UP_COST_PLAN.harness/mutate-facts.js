// The proofs of plan section 6: the line-up facts run on the code as it is, and on page scripts broken one way at a time.
//   node mutate-facts.js <worktree> <scratch folder> <log> <how many at once> <name[*times]> ...
//   node mutate-facts.js C:/Code/Kronikol-234 C:/tmp/k234 faults.txt 3 all          every fault once, and the code as it is
//   node mutate-facts.js C:/Code/Kronikol-234 C:/tmp/k234 ten.txt 4 none*10         ten times on the code as it is
// Build the E2E project in Release first. The worktree's sources are only read: a fault is built in a copy of src/Kronikol in
// the scratch folder, and each run has a copy of the built test project of its own (hard links, but for Kronikol.dll), since two
// runs in one folder would write the same pages.
const fs = require('fs'), path = require('path'), { spawn } = require('child_process');
const [wt, scratch, log, atOnce, ...asked] = process.argv.slice(2);
const RS = 'src/Kronikol/Reports/plantuml-browser-render-script.js', CN = 'src/Kronikol/Reports/collapsible-notes-script.js';
const FAULTS = [
  ['none', RS, '', '', 'the code as it is'],
  ['memo-off', RS, "outline = _lineUps.get(key);", "outline = null;", 'the outline drawn again on every toggle'],
  ['second-pass', RS, "return off > 1 ? lineUpFrom(", "return off > -1 ? lineUpFrom(", 'every part drawn twice on every toggle'],
  ['row-unstable', RS, "out.push((out.length ? '& ' : '') + names[i]", "if (!out.length) out.push(\"' \" + Math.random()); out.push((out.length > 1 ? '& ' : '') + names[i]", 'the row differs each time, so no part is ever in the cache'],
  ['slow-script', RS, "var key = fragments.join('\\u0000'),", "for (var _t = performance.now(); performance.now() - _t < 100;); var key = fragments.join('\\u0000'),", '100 ms of script more on every toggle'],
  ['outline-whole', RS, "if (!keep[k]) return;", "", 'the outline holds every message of the diagram'],
  ['outline-tenth', RS, "if (!keep[k]) return;", "if (!keep[k] && k % 10) return;", 'the outline holds every tenth message as well'],
  ['late-placing', CN, "                            zoomAfter(container, zoom);\n                            installNoteScroll(container, scroll, newSource);\n                            if (fragList.every(", "                            zoomAfter(container, zoom);\n                            if (partsLineUp) newEls.forEach(function(p) { p.style.marginLeft = '1px'; p.offsetWidth; p.style.marginLeft = ''; });\n                            installNoteScroll(container, scroll, newSource);\n                            if (fragList.every(", 'lined-up parts placed once shown, each laid out again'],
  ['late-sizing', CN, "if (window._sizeHiddenParts) window._sizeHiddenParts(container, newEls, zoom);", "", 'the 5.7.3 fix taken out: parts sized a frame after they show'],
];
const jobs = (asked.includes('all') ? FAULTS.map(f => f[0]) : asked).flatMap(a => {
  const [name, times] = a.split('*');
  if (!FAULTS.some(f => f[0] === name)) throw new Error('no fault called ' + name);
  return Array.from({ length: +(times || 1) }, (_, i) => ({ name, run: i + 1, of: +(times || 1) }));
});
const E2E = path.join(wt, 'tests/Kronikol.Tests.EndToEnd'), BUILT = path.join(E2E, 'bin/Release/net10.0');
const say = s => { fs.appendFileSync(log, s + '\n'); console.log(s); };
const run = (exe, args, cwd, env, limit) => new Promise(done => {
  const p = spawn(exe, args, { cwd, env: { ...process.env, ...env } });
  let out = '', late = false;
  const timer = setTimeout(() => { late = true; p.kill(); }, limit);
  p.stdout.on('data', d => out += d); p.stderr.on('data', d => out += d);
  p.on('close', code => { clearTimeout(timer); done({ code: late ? 'stopped after ' + limit / 1000 + ' s' : code, out }); });
});
// a pool of `atOnce` workers over a list
const each = async (list, work) => { let next = 0; await Promise.all(Array.from({ length: Math.min(+atOnce, list.length) }, async (_, w) => { while (next < list.length) await work(list[next++], w); })); };

async function build(name, worker) {
  const [, file, a, b] = FAULTS.find(f => f[0] === name), src = path.join(scratch, 'src' + worker);
  if (!fs.existsSync(src)) {
    fs.cpSync(path.join(wt, 'src/Kronikol'), path.join(src, 'src/Kronikol'), { recursive: true, filter: f => !/[\\/](bin|obj)([\\/]|$)/.test(f.slice(path.join(wt, 'src/Kronikol').length)) });
    for (const f of ['Directory.Build.props', 'global.json', 'LICENSE', 'icon.png', 'nuget-readme.md', 'THIRD-PARTY-NOTICES.md']) fs.copyFileSync(path.join(wt, f), path.join(src, f));
  }
  const before = fs.readFileSync(path.join(wt, file), 'utf8'), n = before.split(a).length - 1;
  if (n !== 1) return `its text is there ${n} times`;
  fs.writeFileSync(path.join(src, file), before.replace(a, () => b));
  const r = await run('dotnet', ['build', path.join(src, 'src/Kronikol/Kronikol.csproj'), '-c', 'Release', '-f', 'net10.0', '-v', 'q', '--nologo'], src, {}, 600000);
  fs.writeFileSync(path.join(src, file), before);
  if (r.code) return 'does not build\n' + r.out.split('\n').filter(l => /error/.test(l)).slice(0, 3).join('\n');
  fs.copyFileSync(path.join(src, 'src/Kronikol/bin/Release/net10.0/Kronikol.dll'), path.join(scratch, name + '.dll'));
}

// the built test project once more, by hard links; what a run writes is left out
function slot(worker) {
  const to = path.join(E2E, `bin/Slot${process.pid}-${worker}`, 'net10.0');
  fs.rmSync(path.dirname(to), { recursive: true, force: true });
  const link = (from, into) => {
    fs.mkdirSync(into, { recursive: true });
    for (const e of fs.readdirSync(from, { withFileTypes: true })) {
      if (/^(PlaywrightOutput|Reports|TestResults)$/.test(e.name)) continue;
      const a = path.join(from, e.name), b = path.join(into, e.name);
      if (e.isDirectory()) link(a, b); else if (e.name !== 'Kronikol.dll') fs.linkSync(a, b);
    }
  };
  link(BUILT, to);
  return to;
}

(async () => {
  fs.mkdirSync(scratch, { recursive: true });
  const broken = [...new Set(jobs.map(j => j.name))].filter(n => n !== 'none'), bad = {}, t0 = Date.now();
  await each(broken, async (name, w) => { const why = await build(name, w); if (why) { bad[name] = why; say(`${name}: ${why}`); } });
  if (broken.length) say(`${broken.length - Object.keys(bad).length} faults built [${((Date.now() - t0) / 1000).toFixed(0)} s]`);
  const slots = [];
  let red = 0;
  await each(jobs.filter(j => !bad[j.name]), async ({ name, run: k, of }, w) => {
    const dir = slots[w] || (slots[w] = slot(w)), start = Date.now();
    fs.copyFileSync(name === 'none' ? path.join(BUILT, 'Kronikol.dll') : path.join(scratch, name + '.dll'), path.join(dir, 'Kronikol.dll'));
    const r = await run(path.join(dir, 'Kronikol.Tests.EndToEnd.exe'), ['-method', '*LinedUpPartsTests.*', '-method', '*shows_its_parts_lined_up_in_the_first_frame*', '-noLogo', '-showLiveOutput'],
      dir, { KRONIKOL_HISTORY: 'off', KRONIKOL_KEEP_RUNS: 'off' }, 900000);
    const lines = r.out.split(/\r?\n/), text = [`${name}${of > 1 ? ` ${k} of ${of}` : ''} (${FAULTS.find(f => f[0] === name)[4]}): ${(lines.find(l => /Total: \d+/.test(l)) || 'no summary: ' + r.code).trim()} [${((Date.now() - start) / 1000).toFixed(0)} s]`];
    lines.forEach((l, i) => {
      const m = l.match(/^\s+Kronikol\.Tests\.EndToEnd\.(\S+?)(\(.*)? \[FAIL\]/);
      if (!m) return;
      red++;
      const why = lines.slice(i + 1, i + 60).findIndex(x => /Stack Trace:/.test(x)), body = lines.slice(i + 1, i + 1 + (why < 0 ? 6 : why)).map(x => x.trim());
      // Assert.All says how many items failed and then why each did: the first reason is enough
      text.push('    FAILED ' + m[1].split('.').pop(), '        ' + body[0].slice(0, 260), ...body.slice(1).filter(x => /^Error:/.test(x)).slice(0, 1).map(x => '        ' + x.slice(0, 260)));
    });
    lines.filter(l => /drawn before,|rows\. New, /.test(l)).filter((l, i, all) => all.indexOf(l) === i).slice(0, 5).forEach(l => text.push('    ' + l.replace(/^.*?\[OUTPUT\]\s*/, '').trim().slice(0, 200)));
    say(text.join('\n'));
  });
  slots.forEach((_, w) => fs.rmSync(path.join(E2E, `bin/Slot${process.pid}-${w}`), { recursive: true, force: true }));
  say(`done: ${jobs.length} runs, ${red} facts failed [${((Date.now() - t0) / 1000).toFixed(0)} s]`);
})();
