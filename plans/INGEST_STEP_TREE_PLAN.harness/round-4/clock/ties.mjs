// Which step owns a call stamped in the millisecond one step ends and the next begins? Steps are written as Date.now() at each end; calls by the
// .NET service (UtcNow). Flat steps back to back, one awaited call each (/a, which makes /b).
const port = process.argv[2], modes = process.argv.slice(3).map(m => [m + ' ms of work', Number(m), 500])
const get = async (p) => (await fetch(`http://127.0.0.1:${port}${p}`)).json()
for (let i = 0; i < 100; i++) await get('/a')
for (const [label, d, n] of modes) {
  const rows = []
  for (let i = 0; i < n; i++) { const start = Date.now(); const r = await get(`/a?d=${d}`); rows.push({ start, end: Date.now(), ...r }) }
  const f = Math.floor
  let atEnd = 0, atEndWhole = 0, atStart = 0, atStartWhole = 0, shared = 0, calls = 0
  for (let i = 0; i < n; i++) for (const [q, p] of [[rows[i].aReq, rows[i].aRes], [rows[i].bReq, rows[i].bRes]]) {
    calls++
    const { start, end } = rows[i], prevEnd = i ? rows[i - 1].end : -1, nextStart = i + 1 < n ? rows[i + 1].start : -1
    if (f(q) >= end && nextStart === end) { atEnd++; if (f(p) <= end) atEndWhole++ }        // its own step ended in that ms, and the next began in it
    if (f(q) === start && prevEnd === start) { atStart++; if (f(p) === start) atStartWhole++ } // its own step began in the ms the one before ended
  }
  const dur = rows.map(r => r.end - r.start).sort((a, b) => a - b), pc = (k) => `${k} (${(100 * k / calls).toFixed(1)}%)`
  console.log(`${label.padEnd(13)} ${n} steps, ${calls} calls, median step ${dur[n >> 1]} ms`)
  console.log(`  in a shared millisecond: owned by the step that ended ${pc(atEnd)}, of which the whole call lies in it ${atEndWhole}; by the step that began ${pc(atStart)}, whole call in it ${atStartWhole}`)
  const outside = rows.reduce((k, r) => k + [r.aReq, r.bReq].filter(q => f(q) < r.start || f(q) > r.end).length, 0)
  if (outside) console.log(`  outside its step altogether, by the clocks: ${outside}`)
  const next = atEnd, prev = atStart, pair = (atEnd - atEndWhole) + atStartWhole
  console.log(`  wrong if such a call reads: the step that began (R1) ${pc(next)}; the step that ended ${pc(prev)}; by its pair ${pc(pair)}`)
}
await fetch(`http://127.0.0.1:${port}/stop`)
