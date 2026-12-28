'use strict'
// Markdown tables from the compare-*.json files: counts per run and per variant, and each difference with its shape.
// A difference that is not F7 itself is "nested in an F7 call" only when the capture shows it on the F7 call's trace,
// made between that call's request and its response.
// node scripts/table.js <label>=<compare json> ...
const fs = require('node:fs')
const path = require('node:path')

const GATE = path.resolve(__dirname, '..')
const ndjson = file => fs.readFileSync(file, 'utf8').split('\n').filter(l => l.trim()).map(l => JSON.parse(l))
const short = id => id.slice(0, 8)

function classify (run) {
  const capture = ndjson(path.join(GATE, run.run, 'capture', 'interactions-1.ndjson'))
  const req = id => capture.find(r => r.type === 'Request' && r.requestResponseId === id)
  const resp = id => capture.find(r => r.type === 'Response' && r.requestResponseId === id)
  const f7 = run.differ.filter(d => d.shapes.includes('F7'))
  return run.differ.map(d => {
    const own = d.shapes.filter(s => s !== 'F8')
    const background = d.shapes.includes('F8')
    let why
    if (own.includes('F7')) why = 'F7: request in its step\'s first millisecond; 5.35.0 reads the step before'
    else {
      const me = req(d.id)
      const parent = f7.find(p => p.scenario === d.scenario && req(p.id).activityTraceId === me.activityTraceId &&
        Date.parse(req(p.id).timestamp) <= Date.parse(me.timestamp) && Date.parse(me.timestamp) <= Date.parse(resp(p.id).timestamp))
      why = parent ? `nested in F7 call ${short(parent.id)} (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call` : 'OTHER'
    }
    return { ...d, own: own.length ? own.join('+') : 'none', background, why, trace: short(req(d.id).activityTraceId) }
  })
}

const variants = process.argv.slice(2).map(a => { const [label, file] = a.split('='); return { label, data: JSON.parse(fs.readFileSync(path.join(GATE, file), 'utf8')) } })
const out = []
out.push('| Variant | Run | Calls captured | Left out by both | Compared | Same | Differ | F7 | Nested in an F7 call | F11 | Other | 5.35.0 read none (F8 fault) | New build off its window |')
out.push('|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|')
const tables = []
for (const v of variants) {
  const tot = { captured: 0, left: 0, compared: 0, same: 0, differ: 0, f7: 0, nested: 0, f11: 0, other: 0, none: 0, miss: 0 }
  for (const run of v.data.runs) {
    const rows = classify(run)
    if (run.onlyOld.length || run.onlyNew.length) throw new Error(`${run.run}: the tools kept different calls`)
    const c = {
      captured: run.captureCalls, left: run.captureCalls - run.compared,
      compared: run.compared, same: run.same, differ: rows.length,
      f7: rows.filter(r => r.own.includes('F7')).length,
      nested: rows.filter(r => r.why.startsWith('nested')).length,
      f11: rows.filter(r => r.own.includes('F11')).length,
      other: rows.filter(r => r.why === 'OTHER').length,
      none: run.rows.filter(r => r.old == null).length,
      miss: run.windowMisses.length
    }
    for (const k of Object.keys(tot)) tot[k] += c[k]
    out.push(`| ${v.label} | ${run.run.replace('runs/', '')} | ${c.captured} | ${c.left} | ${c.compared} | ${c.same} | ${c.differ} | ${c.f7} | ${c.nested} | ${c.f11} | ${c.other} | ${c.none} | ${c.miss} |`)
    tables.push(...rows.map(r => ({ variant: v.label, run: run.run.replace('runs/', ''), ...r })))
  }
  out.push(`| **${v.label}** | **all ${v.data.runs.length}** | **${tot.captured}** | **${tot.left}** | **${tot.compared}** | **${tot.same}** | **${tot.differ}** | **${tot.f7}** | **${tot.nested}** | **${tot.f11}** | **${tot.other}** | **${tot.none}** | **${tot.miss}** |`)
}
console.log(out.join('\n'))
for (const label of new Set(tables.map(t => t.variant))) {
  console.log(`\n### Differences: ${label}\n`)
  console.log('| # | Run | Scenario | Call | Request id | Trace | Request | Response | Step it was made in: window [start, end) | Into step | 5.35.0 | New | Own shape | Background row | Why 5.35.0 reads it differently |')
  console.log('|---:|---|---|---|---|---|---|---|---|---:|---|---|---|---|---|')
  tables.filter(t => t.variant === label).forEach((t, i) => console.log(
    `| ${i + 1} | ${t.run} | ${t.scenario} (attempt ${t.attempt}) | ${t.call.replace(/http:\/\/127\.0\.0\.1:\d+/, 'http://127.0.0.1:<port>')} | ${short(t.id)} | ${t.trace} | ${t.request} | ${t.response} | ${t.step} | +${t.msAfterStepStart} ms | ${t.old ?? 'none'} | ${t.new ?? 'none'} | ${t.own} | ${t.background ? 'yes (F20 guess)' : 'no'} | ${t.why} |`))
}
