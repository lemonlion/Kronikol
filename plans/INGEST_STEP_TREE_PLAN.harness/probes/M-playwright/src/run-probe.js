// The #240 Playwright probe, one run: node run-probe.js <run name> [tap delay ms, default 3]
//
// 1. Clears the reporter's per-run outputs (.logs/taps, .logs/attachments) and test-results. The reference reporter
//    truncates ui.ndjson at onBegin but only ever APPENDS to tests.jsonl, so a second run would pile onto the first.
// 2. Starts the tap: a plain Node HTTP server on 127.0.0.1 (loopback only), in THIS process, so it is a different
//    process from Playwright's runner and worker, as a real tap is. For each call it appends two Kronikol interaction
//    NDJSON lines (Request when the request head arrives, Response just before the answer is written), with the fields
//    ProxyTap writes: testId from test-tracking-current-test-id, testName, callerName from test-tracking-caller-name,
//    traceId from test-tracking-trace-id, a fresh requestResponseId, ISO timestamps (ms, Date.now's clock, the same
//    clock Playwright's worker stamps steps with). The fixture's OTLP root-span POST also lands here and is counted in
//    otlp-posts.ndjson, never as a call.
// 3. Runs @playwright/test 1.62.1 read-only from the sidekick folder (NODE_PATH), with the transform cache inside
//    pw-probe (PWTEST_CACHE_DIR). No browser is launched: the tests use the `request` fixture only.
// 4. Copies tests.jsonl, ui.ndjson and the raw step tree into runs/<run name>/.
const http = require('node:http')
const fs = require('node:fs')
const path = require('node:path')
const crypto = require('node:crypto')
const { spawn } = require('node:child_process')

const ROOT = __dirname
const SIDEKICK_NODE_MODULES = 'C:/Code/sidekick-wt-routeload/tests/node_modules'
const PORT = 47240
const run = process.argv[2]
const delayMs = Number(process.argv[3] ?? 3)
if (!run) throw new Error('usage: node run-probe.js <run name> [delay ms]')

const runDir = path.join(ROOT, 'runs', run)
fs.rmSync(runDir, { recursive: true, force: true })
fs.mkdirSync(runDir, { recursive: true })
for (const dir of [path.join(ROOT, '.logs', 'taps'), path.join(ROOT, '.logs', 'attachments'), path.join(ROOT, 'test-results')]) {
  fs.rmSync(dir, { recursive: true, force: true })
}

const capture = path.join(runDir, 'tap-interactions.ndjson')
const otlp = path.join(runDir, 'otlp-posts.ndjson')
fs.writeFileSync(capture, '')
fs.writeFileSync(otlp, '')
const append = (file, record) => fs.appendFileSync(file, `${JSON.stringify(record)}\n`)
const header = (req, name) => {
  const v = req.headers[name]
  return Array.isArray(v) ? v[0] : v
}

const server = http.createServer((req, res) => {
  const requestAt = new Date()
  const chunks = []
  req.on('data', (c) => chunks.push(c))
  req.on('end', () => {
    if (req.url.startsWith('/v1/traces')) {
      append(otlp, { at: requestAt.toISOString(), bytes: Buffer.concat(chunks).length })
      res.writeHead(202)
      res.end()
      return
    }
    const base = {
      method: req.method,
      uri: `http://127.0.0.1:${PORT}${req.url}`,
      serviceName: 'probe-api',
      callerName: header(req, 'test-tracking-caller-name') ?? 'unknown',
      testId: header(req, 'test-tracking-current-test-id') ?? '',
      testName: header(req, 'test-tracking-current-test-name'),
      traceId: header(req, 'test-tracking-trace-id'),
      requestResponseId: crypto.randomUUID(),
    }
    append(capture, { type: 'Request', ...base, timestamp: requestAt.toISOString() })
    setTimeout(() => {
      const body = JSON.stringify({ ok: true, path: req.url })
      append(capture, { type: 'Response', ...base, statusCode: '200', timestamp: new Date().toISOString() })
      res.writeHead(200, { 'content-type': 'application/json' })
      res.end(body)
    }, delayMs)
  })
})

server.listen(PORT, '127.0.0.1', () => {
  const env = {
    ...process.env,
    NODE_PATH: SIDEKICK_NODE_MODULES,
    PWTEST_CACHE_DIR: path.join(ROOT, '.pw-cache'),
    BASE_URL: `http://127.0.0.1:${PORT}/`,
    PROBE_DUMP: path.join(runDir, 'pw-tree.jsonl'),
    PROBE_OUTPUT_DIR: path.join(runDir, 'test-results'),
    FORCE_COLOR: '0',
  }
  const out = fs.openSync(path.join(runDir, 'playwright-output.txt'), 'w')
  const cli = path.join(SIDEKICK_NODE_MODULES, '@playwright', 'test', 'cli.js')
  const child = spawn(process.execPath, [cli, 'test', '-c', path.join(ROOT, 'playwright.config.ts')], {
    cwd: ROOT,
    env,
    stdio: ['ignore', out, out],
  })
  child.on('exit', (code) => {
    server.close()
    for (const f of ['tests.jsonl', 'ui.ndjson']) {
      const p = path.join(ROOT, '.logs', 'taps', f)
      if (fs.existsSync(p)) fs.copyFileSync(p, path.join(runDir, f))
    }
    fs.writeFileSync(path.join(runDir, 'run-info.json'), `${JSON.stringify({ run, delayMs, playwrightExit: code, node: process.version }, null, 1)}\n`)
    console.log(`run ${run}: playwright exited ${code}; outputs in ${runDir}`)
  })
})
