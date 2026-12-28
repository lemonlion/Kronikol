// Two kinds of clock over some minutes: four Node processes' Date.now() and .NET's UtcNow, each against this process's fine clock.
import net from 'node:net'; import { spawn } from 'node:child_process'
const secs = Number(process.argv[2]), kids = [0, 1, 2, 3].map(k => spawn(process.execPath, ['nowserver.mjs', String(47320 + k), String(secs + 20)], { stdio: 'ignore' }))
const tap = spawn('./bin/Release/net10.0/clock.exe', ['47330'], { stdio: 'ignore' }); await new Promise(r => setTimeout(r, 4000))
const conns = await Promise.all([0, 1, 2, 3].map(k => new Promise((ok) => { const s = net.connect(47320 + k, '127.0.0.1', () => { s.setNoDelay(true); ok(s) }) })))
const one = (s) => new Promise((ok) => { const p = performance.now(); s.once('data', (d) => { const a = performance.now(); ok({ rtt: a - p, mid: (p + a) / 2, now: JSON.parse(d)[0] }) }); s.write('?') })
const dot = async () => { const p = performance.now(); const { at } = await (await fetch('http://127.0.0.1:47330/now')).json(); const a = performance.now(); return { rtt: a - p, mid: (p + a) / 2, now: at } }
const seen = { node0: [], node1: [], node2: [], node3: [], dotnet: [], me: [] }, t0 = Date.now()
while (Date.now() - t0 < secs * 1000) {
  const best = async (f) => { let b = null; for (let i = 0; i < 8; i++) { const x = await f(); if (!b || x.rtt < b.rtt) b = x } return b }
  const base = performance.timeOrigin; for (let k = 0; k < 4; k++) { const b = await best(() => one(conns[k])); seen['node' + k].push(b.now + 0.5 - (base + b.mid)) }
  const d = await best(dot); seen.dotnet.push(d.now - (base + d.mid)); const p = performance.now(); seen.me.push(Date.now() + 0.5 - (base + p))
  await new Promise(r => setTimeout(r, 1500))
}
const s = (a) => { const b = [...a].sort((x, y) => x - y); return `${b[0].toFixed(1)} to ${b.at(-1).toFixed(1)}, median ${b[b.length >> 1].toFixed(1)}` }
console.log(`${seen.me.length} samples in ${secs} s; each clock minus this process's timeOrigin + now(), in ms`); for (const k in seen) console.log(`  ${k.padEnd(7)} ${s(seen[k])}`)
const spread = seen.me.map((_, i) => { const v = ['node0', 'node1', 'node2', 'node3', 'dotnet', 'me'].map(k => seen[k][i]); return Math.max(...v) - Math.min(...v) }).sort((a, b) => a - b)
console.log(`  furthest apart at one moment: median ${spread[spread.length >> 1].toFixed(1)}, 90th centile ${spread[Math.floor(spread.length * .9)].toFixed(1)}, most ${spread.at(-1).toFixed(1)} ms`)
kids.forEach(k => k.kill()); tap.kill(); process.exit(0)
