'use strict'
// Pairs the step readings of published 5.35.0 and the new build, call by call, for one or more runs of the Jest
// harness. Readings come from the query verbs only (scenarios, interactions, http, steps); never the report files.
// A query row carries no timestamp, so each row is joined to its capture record by the scenario's test id, the
// call's trace and span (printed by `query http`), method and URI, which gives the request id and both times.
//
// node scripts/compare.js <variant> <runDir>...   (variant: the suffix of the out folders, '' for out-old/out-new)
const { execFileSync } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')

const GATE = path.resolve(__dirname, '..')
const TOOLS = {
  old: '<scratch>/impl/tool-5.35.0/kronikol.exe',
  new: 'C:/Code/Kronikol-240r/src/Kronikol.Tool/bin/Debug/net10.0/Kronikol.Tool.exe'
}

function query (tool, args) {
  return execFileSync(TOOLS[tool], ['query', ...args], {
    cwd: GATE, env: { ...process.env, KRONIKOL_HISTORY: 'off' }, encoding: 'utf8', maxBuffer: 64 << 20
  })
}
const json = (tool, args) => JSON.parse(query(tool, [...args, '--json', '--max-bytes', '0']))

const ms = iso => (iso ? Date.parse(iso) : null)
const clock = t => (t == null ? '-' : new Date(t).toISOString().slice(11, 23))
const ndjson = file => fs.readFileSync(file, 'utf8').split('\n').filter(l => l.trim()).map(l => JSON.parse(l))

/** Each tool's reading of every call: scenario, request id, stepPath (interactions) and the step http names. */
function readings (tool, out, capture) {
  const rows = []
  for (const sc of json(tool, ['scenarios', out]).items) {
    // The step paths of this scenario, by step text, from `query steps` (b0/b1 for Background rows, 0/1 otherwise).
    const pathOf = {}
    for (const line of query(tool, ['steps', out, sc.address, '--max-bytes', '0']).split('\n')) {
      const m = /^ {2}(b?\d+(?:\.\d+)*) {2,}(\S.*?)(?: {2,}\S.*)?$/.exec(line.trimEnd())
      if (m) pathOf[m[2]] = m[1]
    }
    for (const it of json(tool, ['interactions', out, sc.address]).items) {
      const http = query(tool, ['http', out, it.address, '--max-bytes', '0'])
      const tr = /^trace ([0-9a-f]+) span ([0-9a-f]+)/m.exec(http)
      const inStep = /^in step \S+?\/(\S+)/m.exec(http)
      const matches = capture.filter(r => r.type === 'Request' && r.testId === sc.id && r.method === it.method && r.uri === it.uri &&
        (!tr || (r.activityTraceId === tr[1] && r.activitySpanId === tr[2])))
      if (matches.length !== 1) throw new Error(`${tool} ${out} ${it.address}: ${matches.length} capture requests match`)
      const req = matches[0]
      const resp = capture.find(r => r.type === 'Response' && r.requestResponseId === req.requestResponseId)
      rows.push({
        scenario: sc.address, testId: sc.id, name: sc.scenario, attempt: sc.attempt, address: it.address,
        id: req.requestResponseId, method: it.method, uri: it.uri, service: it.service,
        stepPath: it.stepPath ?? null, httpStep: inStep ? inStep[1] : null, pathOf,
        reqMs: ms(req.timestamp), respMs: resp ? ms(resp.timestamp) : null
      })
    }
  }
  return rows
}

/** The tests file's steps of one test's attempt, as windows: [start, start + durationMs), a 0 ms step its instant. */
function windows (tests, testId, attempt) {
  return tests.filter(r => r.event === 'step' && r.testId === testId && r.attempt === attempt)
    .map(r => ({ text: `${r.keyword} ${r.text}`, start: ms(r.timestamp), end: ms(r.timestamp) + (r.durationMs ?? 0), durationMs: r.durationMs }))
    .sort((a, b) => a.start - b.start)
}

/** The plan's rule (6.3 items 1 and 3, no depth here): the latest-started window holding t, else the last step before. */
function stepAt (steps, t) {
  const holding = steps.filter(s => (s.durationMs === 0 ? t === s.start : s.start <= t && t < s.end))
  if (holding.length) return { step: holding[holding.length - 1], how: 'window' }
  const before = steps.filter(s => s.start <= t)
  return before.length ? { step: before[before.length - 1], how: 'after its window (rule 3)' } : { step: null, how: 'before every step' }
}

const [variant, ...runDirs] = process.argv.slice(2)
const suffix = variant ? `-${variant}` : ''
const report = { variant: variant || 'gate', runs: [] }
for (const runDir of runDirs) {
  const dir = path.resolve(GATE, runDir)
  const capture = ndjson(path.join(dir, 'capture', 'interactions-1.ndjson'))
  const tests = ndjson(path.join(dir, 'capture', 'tests.ndjson'))
  const byTool = {}
  for (const tool of ['old', 'new']) byTool[tool] = readings(tool, path.join(runDir, `out-${tool}${suffix}`), capture)
  const calls = new Set(capture.map(r => r.requestResponseId))
  const keyOf = r => `${r.testId}|${r.id}`
  const oldBy = new Map(byTool.old.map(r => [keyOf(r), r]))
  const newBy = new Map(byTool.new.map(r => [keyOf(r), r]))
  const run = {
    run: runDir, captureCalls: calls.size, oldCalls: byTool.old.length, newCalls: byTool.new.length,
    onlyOld: [...oldBy.keys()].filter(k => !newBy.has(k)), onlyNew: [...newBy.keys()].filter(k => !oldBy.has(k)),
    compared: 0, same: 0, differ: [], windowMisses: [], httpDisagrees: [], rows: []
  }
  for (const [k, o] of oldBy) {
    const n = newBy.get(k)
    if (!n) continue
    run.compared++
    const steps = windows(tests, n.testId, n.attempt)
    const judged = n.respMs == null ? n.reqMs : n.reqMs == null ? n.respMs : Math.min(n.reqMs, n.respMs)
    const at = judged == null ? { step: null, how: 'no timestamp' } : stepAt(steps, judged)
    const expected = at.step ? n.pathOf[at.step.text] ?? `? ${at.step.text}` : null
    const idx = at.step ? steps.indexOf(at.step) : -1
    const shapes = []
    // F7: judged in the millisecond its step starts, and 5.35.0 read the step before.
    if (at.step && judged === at.step.start && idx > 0 && o.stepPath === o.pathOf[steps[idx - 1].text]) shapes.push('F7')
    // F8: made during a Background step (a row the ingest lists as bN).
    if (expected && /^b\d/.test(expected) && at.how === 'window') shapes.push('F8')
    // F11: the request has no timestamp, its response has one.
    if (n.reqMs == null && n.respMs != null) shapes.push('F11')
    const row = {
      scenario: n.scenario, name: n.name, attempt: n.attempt, call: `${n.method} ${n.uri}`, service: n.service, id: n.id,
      request: clock(n.reqMs), response: clock(n.respMs), judgedAt: clock(judged),
      step: at.step ? `${at.step.text} [${clock(at.step.start)}, ${clock(at.step.end)})` : at.how,
      expected, old: o.stepPath, new: n.stepPath, msAfterStepStart: at.step ? judged - at.step.start : null, shapes
    }
    run.rows.push(row)
    if (o.stepPath === n.stepPath) run.same++
    else run.differ.push(row)
    if (n.stepPath !== expected) run.windowMisses.push(row)
    for (const r of [o, n]) if (r.httpStep !== r.stepPath) run.httpDisagrees.push({ tool: r === o ? 'old' : 'new', address: r.address, stepPath: r.stepPath, http: r.httpStep })
  }
  report.runs.push(run)
}
const outFile = path.join(GATE, `compare-${report.variant}.json`)
fs.writeFileSync(outFile, JSON.stringify(report, null, 2))
for (const run of report.runs) {
  console.log(`${run.run}: capture ${run.captureCalls} calls; 5.35.0 ${run.oldCalls}, new ${run.newCalls}; compared ${run.compared}: same ${run.same}, differ ${run.differ.length}; ` +
    `only-5.35.0 ${run.onlyOld.length}, only-new ${run.onlyNew.length}; new build off its window ${run.windowMisses.length}; http/stepPath disagreements ${run.httpDisagrees.length}`)
  for (const r of run.rows) {
    console.log(`  ${r.scenario} a${r.attempt} ${r.call.padEnd(44)} req ${r.request} resp ${r.response} | ${r.step} +${r.msAfterStepStart}ms | expected ${r.expected} old ${r.old} new ${r.new} ${r.old === r.new ? '' : '<< ' + (r.shapes.join('+') || 'OTHER')}`)
  }
}
console.log(`written ${outFile}`)
