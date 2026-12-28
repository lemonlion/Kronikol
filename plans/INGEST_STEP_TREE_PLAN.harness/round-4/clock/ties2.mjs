const port = process.argv[2], n = Number(process.argv[3]), modes = process.argv.slice(4).map(Number), f = Math.floor
const get = async (p) => (await fetch(`http://127.0.0.1:${port}${p}`)).json()
for (let i = 0; i < 200; i++) await get('/a')
for (const d of modes) {
  const rows = []
  for (let i = 0; i < n; i++) { const start = Date.now(); const r = await get(`/a?d=${d}`); rows.push({ start, end: Date.now(), ...r }) }
  let calls = 0, ended = 0, endedWhole = 0, began = 0, beganWhole = 0, outside = 0
  for (let i = 0; i < n; i++) for (const [q, p] of [[rows[i].aReq, rows[i].aRes], [rows[i].bReq, rows[i].bRes]]) {
    calls++; const { start, end } = rows[i], prevEnd = i ? rows[i - 1].end : -1, next = i + 1 < n ? rows[i + 1].start : -1
    if (f(q) > end || f(q) < start) outside++
    if (f(q) === end && next === end) { ended++; if (f(p) <= end) endedWhole++ }
    if (f(q) === start && prevEnd === start) { began++; if (f(p) === start) beganWhole++ }
  }
  const dur = rows.map(r => r.end - r.start).sort((a, b) => a - b), pc = (k) => `${k} (${(100 * k / calls).toFixed(1)}%)`
  console.log(`${process.argv[5 + modes.length] ?? ''}${d} ms of work, ${n} steps of ${dur[f(n / 10)]}/${dur[f(n / 2)]}/${dur[f(n * .9)]} ms (p10/median/p90), ${calls} calls`)
  console.log(`   in a shared millisecond: the ended step's ${pc(ended)}, sent and answered in it ${endedWhole}; the begun step's ${pc(began)}, sent and answered in it ${beganWhole}; outside its step by the clocks ${outside}`)
  console.log(`   misread: as built ${pc(ended)}; by the answer ${pc(ended - endedWhole + beganWhole)}; as 5.35.2 (calls above the bar) ${pc(began)}`)
}
await fetch(`http://127.0.0.1:${port}/stop`).catch(() => {})
