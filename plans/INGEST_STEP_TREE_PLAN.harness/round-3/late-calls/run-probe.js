// The #240 late-call probe, one run: node run-probe.js <run name> [tap delay ms, default 3]
//
// Probe M's runner (pw-probe/run-probe.js) with three changes: Playwright 1.61.0 from Kronikol4J (its bundled Chromium,
// build 1228, is installed), a page the tap serves, and side files about the browser's requests.
//
// 1. Clears the reporter's per-run outputs (.logs/taps, .logs/attachments) and test-results. The reference reporter
//    truncates ui.ndjson at onBegin but only ever APPENDS to tests.jsonl, so a second run would pile onto the first.
// 2. Starts the tap: a plain Node HTTP server on 127.0.0.1 (loopback only), in THIS process, so it is a different
//    process from Playwright's runner, its worker and the browser, as a real tap is. For each call it appends two
//    Kronikol interaction NDJSON lines (Request when the request head arrives, Response just before the answer is
//    written), with the fields ProxyTap writes: testId from test-tracking-current-test-id, testName, callerName from
//    test-tracking-caller-name, traceId from test-tracking-trace-id, a fresh requestResponseId, ISO timestamps (ms,
//    Date's clock, the same clock Playwright's worker stamps steps with and the page's Date.now reads). The browser's
//    requests are recorded exactly as the request fixture's are. The fixture's OTLP root-span POST also lands here and
//    is counted in otlp-posts.ndjson, never as a call.
//    It serves: GET /page/... the probe page (PAGE_HTML), whose script sends the late calls; anything else a JSON body.
//    Side files (never read by ingest): request-heads.ndjson (per request: which tracking headers it carried, and for a
//    late call the time the page says it sent it: the x-probe-sent-at header of a fetch, the body of a beacon).
// 3. Runs @playwright/test 1.61.0 read-only from C:/Code/Kronikol4J/playwright/node_modules (first on NODE_PATH; the
//    sidekick node_modules second), with the transform cache inside this folder (PWTEST_CACHE_DIR). The browser is
//    Playwright's bundled Chromium headless shell: the config sets no channel and no executablePath.
// 4. Lists chrome-headless-shell.exe processes before and after the run (browsers-before.txt, browsers-after.txt).
// 5. Copies tests.jsonl, ui.ndjson and the raw step tree into runs/<run name>/.
const http = require('node:http')
const fs = require('node:fs')
const path = require('node:path')
const crypto = require('node:crypto')
const { spawn, execFileSync } = require('node:child_process')

const ROOT = __dirname
const PW_NODE_MODULES = 'C:/Code/Kronikol4J/playwright/node_modules'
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
const heads = path.join(runDir, 'request-heads.ndjson')
for (const f of [capture, otlp, heads]) fs.writeFileSync(f, '')
const append = (file, record) => fs.appendFileSync(file, `${JSON.stringify(record)}\n`)
const header = (req, name) => {
  const v = req.headers[name]
  return Array.isArray(v) ? v[0] : v
}

// The page. Its script reads the test from its path (/page/<test>/...) and each late call's cause from the fragment.
const PAGE_HTML = `<!doctype html>
<html>
<head><meta charset="utf-8"><title>late calls probe</title><link rel="icon" href="data:,"></head>
<body>
<input id="q" aria-label="Search">
<button id="poll">Start polling</button>
<script>
(() => {
  const test = location.pathname.split('/')[2]
  const cause = Object.fromEntries(new URLSearchParams(location.hash.slice(1)))
  const url = (kind, n) => '/late/' + test + '/' + (cause[kind] || 'unset') + '/' + test + '-' + kind + (n ? '-' + n : '')
  const send = (kind, n) => fetch(url(kind, n), { headers: { 'x-probe-sent-at': String(Date.now()) } }).catch(() => {})
  // (a) a debounced search: 150 ms after the last input event
  let timer = null
  document.getElementById('q').addEventListener('input', () => {
    clearTimeout(timer)
    timer = setTimeout(() => send('search'), 150)
  })
  // (b) a poll: every 200 ms, four times, from a click
  document.getElementById('poll').addEventListener('click', () => {
    let n = 0
    const id = setInterval(() => {
      n += 1
      send('poll', n)
      if (n === 4) clearInterval(id)
    }, 200)
  })
  // (c) an analytics beacon: 100 ms after load, only where the fragment names its cause
  if (cause.beacon) window.addEventListener('load', () => setTimeout(() => navigator.sendBeacon(url('beacon'), String(Date.now())), 100))
})()
</script>
</body>
</html>
`

const server = http.createServer((req, res) => {
  const requestAt = new Date()
  const chunks = []
  req.on('data', (c) => chunks.push(c))
  req.on('end', () => {
    const body = Buffer.concat(chunks)
    if (req.url.startsWith('/v1/traces')) {
      append(otlp, { at: requestAt.toISOString(), bytes: body.length })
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
    const sentAt = header(req, 'x-probe-sent-at') ?? (req.url.startsWith('/late/') && body.length ? body.toString('utf8') : undefined)
    append(heads, {
      uri: req.url,
      method: req.method,
      requestResponseId: base.requestResponseId,
      arrivedAt: requestAt.toISOString(),
      sentAt: sentAt ? new Date(Number(sentAt)).toISOString() : undefined,
      contentType: header(req, 'content-type'),
      tracking: {
        testId: Boolean(header(req, 'test-tracking-current-test-id')),
        testName: Boolean(header(req, 'test-tracking-current-test-name')),
        callerName: header(req, 'test-tracking-caller-name'),
        traceId: Boolean(header(req, 'test-tracking-trace-id')),
        traceparent: Boolean(header(req, 'traceparent')),
      },
      userAgent: header(req, 'user-agent'),
    })
    setTimeout(() => {
      const isPage = req.url.startsWith('/page/')
      const answer = isPage ? PAGE_HTML : JSON.stringify({ ok: true, path: req.url })
      append(capture, { type: 'Response', ...base, statusCode: '200', timestamp: new Date().toISOString() })
      res.writeHead(200, { 'content-type': isPage ? 'text/html; charset=utf-8' : 'application/json' })
      res.end(answer)
    }, delayMs)
  })
})

const browsers = () => {
  try {
    return execFileSync('tasklist', ['/FI', 'IMAGENAME eq chrome-headless-shell.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' })
  } catch (e) {
    return `tasklist failed: ${e.message}\n`
  }
}
const version = (pkg) => JSON.parse(fs.readFileSync(path.join(PW_NODE_MODULES, pkg, 'package.json'), 'utf8')).version

server.listen(PORT, '127.0.0.1', () => {
  fs.writeFileSync(path.join(runDir, 'browsers-before.txt'), browsers())
  const env = {
    ...process.env,
    NODE_PATH: [PW_NODE_MODULES, SIDEKICK_NODE_MODULES].join(path.delimiter),
    PWTEST_CACHE_DIR: path.join(ROOT, '.pw-cache'),
    BASE_URL: `http://127.0.0.1:${PORT}/`,
    PROBE_DUMP: path.join(runDir, 'pw-tree.jsonl'),
    PROBE_OUTPUT_DIR: path.join(runDir, 'test-results'),
    FORCE_COLOR: '0',
  }
  const out = fs.openSync(path.join(runDir, 'playwright-output.txt'), 'w')
  const cli = path.join(PW_NODE_MODULES, '@playwright', 'test', 'cli.js')
  const startedAt = new Date().toISOString()
  const child = spawn(process.execPath, [cli, 'test', '-c', path.join(ROOT, 'playwright.config.ts')], {
    cwd: ROOT,
    env,
    stdio: ['ignore', out, out],
  })
  child.on('exit', (code) => {
    server.close()
    fs.writeFileSync(path.join(runDir, 'browsers-after.txt'), browsers())
    for (const f of ['tests.jsonl', 'ui.ndjson']) {
      const p = path.join(ROOT, '.logs', 'taps', f)
      if (fs.existsSync(p)) fs.copyFileSync(p, path.join(runDir, f))
    }
    const info = {
      run,
      delayMs,
      playwrightExit: code,
      node: process.version,
      runnerPid: child.pid,
      startedAt,
      endedAt: new Date().toISOString(),
      packages: { '@playwright/test': version('@playwright/test'), playwright: version('playwright'), 'playwright-core': version('playwright-core') },
    }
    fs.writeFileSync(path.join(runDir, 'run-info.json'), `${JSON.stringify(info, null, 1)}\n`)
    console.log(`run ${run}: playwright exited ${code}; outputs in ${runDir}`)
  })
})
