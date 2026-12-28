// How far apart do two processes on one machine read the same moment? Each fresh Node process is asked for its Date.now() over loopback; the
// asker's own clock brackets the answer, and the tightest brackets give the offset.
import net from 'node:net'; import { spawn } from 'node:child_process'
const ask = (port, n) => new Promise((ok, bad) => { const s = net.connect(port, '127.0.0.1'); s.setNoDelay(true); const out = []; let b
  s.on('connect', () => { b = [Date.now(), performance.now()]; s.write('?') }); s.on('error', bad)
  s.on('data', (d) => { const after = performance.now(), rtt = after - b[1], [now, fine] = JSON.parse(d); out.push({ rtt, fine: fine - (performance.timeOrigin + (b[1] + after) / 2), whole: now - b[0] })
    if (out.length >= n) { s.end(); ok(out) } else setTimeout(() => { b = [Date.now(), performance.now()]; s.write('?') }, 3) }) })
const kids = [], fineOwn = []
for (let i = 0; i < 1500; i++) fineOwn.push(performance.timeOrigin + performance.now() - Date.now())
fineOwn.sort((a, b) => a - b)
console.log(`this process: timeOrigin+now() minus Date.now(): ${fineOwn[0].toFixed(2)} to ${fineOwn.at(-1).toFixed(2)} ms`)
for (let k = 0; k < 6; k++) { kids.push(spawn(process.execPath, ['nowserver.mjs', String(47300 + k)], { stdio: 'ignore' })); await new Promise(r => setTimeout(r, 700)) }
await new Promise(r => setTimeout(r, 1500))
for (let k = 0; k < 6; k++) { try { const o = (await ask(47300 + k, 120)).sort((a, b) => a.rtt - b.rtt).slice(0, 25); const m = (f) => o.map(f).sort((a, b) => a - b)[12]
  console.log(`process ${k}: its Date.now() reads ${m(x => x.whole)} ms from this process's (median of the 25 quickest answers, ${o[0].rtt.toFixed(2)} ms round trip)`) } catch (e) { console.log(k, String(e)) } }
kids.forEach(k => k.kill())
