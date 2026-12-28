/**
 * The probe's ground truth: Playwright's own step tree for each test, as the reporter API hands it over, every category
 * kept (hook, fixture, test.step, expect, pw:api, test.attach), with parents implicit in the nesting. Also the order in
 * which the runner announced each step (onStepBegin). One JSON line per test into PROBE_DUMP.
 */
import type { Reporter, TestCase, TestResult, TestStep } from '@playwright/test/reporter'
import * as fs from 'node:fs'
import * as path from 'node:path'

const OUT = process.env.PROBE_DUMP ?? path.resolve(__dirname, '.logs', 'pw-tree.jsonl')
const KNOWN = new Set(['title', 'category', 'startTime', 'duration', 'location', 'error', 'steps', 'parent', 'attachments', 'annotations'])

interface Begin {
  title: string
  category: string
  startTime: string
  heardAt: string
  depth: number
}

class DumpReporter implements Reporter {
  private readonly begins = new Map<string, Begin[]>()
  private readonly extraKeys = new Map<string, Set<string>>()

  onBegin(): void {
    fs.mkdirSync(path.dirname(OUT), { recursive: true })
    fs.writeFileSync(OUT, '')
  }

  onStepBegin(test: TestCase, _result: TestResult, step: TestStep): void {
    let depth = 0
    for (let p = step.parent; p; p = p.parent) depth++
    const list = this.begins.get(test.id) ?? []
    list.push({ title: step.title, category: step.category, startTime: step.startTime.toISOString(), heardAt: new Date().toISOString(), depth })
    this.begins.set(test.id, list)
  }

  private node(step: TestStep): unknown {
    const keys = this.extraKeys.get(step.category) ?? new Set<string>()
    for (const k of Object.keys(step)) if (!KNOWN.has(k)) keys.add(k)
    this.extraKeys.set(step.category, keys)
    const anyStep = step as unknown as Record<string, unknown>
    return {
      title: step.title,
      category: step.category,
      startTime: step.startTime.toISOString(),
      duration: step.duration,
      line: step.location?.line,
      error: step.error?.message ? step.error.message.replace(/\u001b\[[0-9;]*m/g, '').split(/\r?\n/)[0] : undefined,
      box: anyStep.box,
      attachments: (step.attachments ?? []).map((a) => a.name),
      steps: step.steps.map((s) => this.node(s)),
    }
  }

  onTestEnd(test: TestCase, result: TestResult): void {
    const kronikolTestId = result.attachments.find((a) => a.name === 'kronikol-test-id')?.body?.toString('utf8').trim()
    const line = {
      title: test.title,
      titlePath: test.titlePath(),
      line: test.location.line,
      kronikolTestId,
      status: result.status,
      startTime: result.startTime.toISOString(),
      duration: result.duration,
      error: result.error?.message ? result.error.message.replace(/\u001b\[[0-9;]*m/g, '').split(/\r?\n/)[0] : undefined,
      attachments: result.attachments.map((a) => ({ name: a.name, contentType: a.contentType, path: a.path ? path.basename(a.path) : undefined })),
      steps: result.steps.map((s) => this.node(s)),
      stepBegins: this.begins.get(test.id) ?? [],
    }
    fs.appendFileSync(OUT, `${JSON.stringify(line)}\n`)
  }

  onEnd(): void {
    const keys: Record<string, string[]> = {}
    for (const [category, set] of this.extraKeys) keys[category] = [...set].sort()
    fs.appendFileSync(OUT, `${JSON.stringify({ stepObjectKeysBeyondThePublicOnes: keys })}\n`)
  }

  printsToStdio(): boolean {
    return false
  }
}

export default DumpReporter
