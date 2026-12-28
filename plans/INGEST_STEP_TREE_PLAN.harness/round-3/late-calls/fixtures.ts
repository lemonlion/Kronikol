/**
 * PROBE ADAPTATION of C:/Code/sidekick-wt-routeload/tests/fixtures.ts (sha256 06c482c8..., kept beside this file as
 * fixtures.reference.ts.txt), second version: probe M's adapted fixture (sha256 a7071730...) with the page put back.
 *
 * Kept as the reference writes it: describeTest, the identity minting, the `kronikol-test-id` attachment, the fixture's
 * own `start` and `end` records, exportTestRootSpan, the annotations, the `request` fixture override (tracking headers
 * with `playwright` as the caller), and now also the auto fixture's `{ context, page }` dependency, its two `page.on(...)`
 * listeners and `context.setExtraHTTPHeaders(trackingHeaders(identity))`, at the reference's place (right after the
 * identity is minted, before the `kronikol-test-id` attachment), so the page's own requests carry the test's id, the
 * trace id and `web` as the caller to the tap.
 *
 * Still left out: `applyOfflineRoutes(context)` (the LaunchDarkly/Sentry intercepts; no route is set, so no request is
 * intercepted), the `screenshots`, `plainPage` and `anonymousPage` fixtures and `captureScreenshot`. `test` extends
 * `@playwright/test`'s own `test` instead of playwright-bdd's (no features here). The auto fixture keeps its name
 * `offlineRoutes`, so the `request` override below is unchanged.
 */
import { expect, type TestInfo } from '@playwright/test'
import { test as base } from '@playwright/test'
import { observability } from './config'
import { exportTestRootSpan, grafanaTraceUrl } from './otel'
import { isGeneratedSpec, readBddSpec } from './bdd-data'
import {
  appendTestRecord,
  mintTestIdentity,
  TEST_TRACKING_HEADERS,
  trackingHeaders,
  type TestIdentity,
} from './kronikol'

let activeIdentity: TestIdentity | null = null

export function currentIdentity(): TestIdentity | null {
  return activeIdentity
}

function describeTest(testInfo: TestInfo): { title: string; feature: string; featureDescription: string } {
  const fallbackFeature = testInfo.file.replace(/\\/g, '/').split('/tests/').pop() ?? testInfo.file

  if (!isGeneratedSpec(testInfo.file)) {
    return { title: testInfo.titlePath.join(' › '), feature: fallbackFeature, featureDescription: '' }
  }

  const spec = readBddSpec(testInfo.file)
  return {
    title: testInfo.title,
    feature: spec?.featureName ?? fallbackFeature,
    featureDescription: spec?.featureDescription ?? '',
  }
}

export const test = base.extend<{
  offlineRoutes: void
}>({
  request: async ({ offlineRoutes, playwright, baseURL, extraHTTPHeaders, ignoreHTTPSErrors, storageState }, use) => {
    void offlineRoutes
    const identity = activeIdentity
    const context = await playwright.request.newContext({
      baseURL,
      ignoreHTTPSErrors,
      storageState,
      extraHTTPHeaders: {
        ...(extraHTTPHeaders ?? {}),
        ...(identity ? { ...trackingHeaders(identity), [TEST_TRACKING_HEADERS.callerName]: 'playwright' } : {}),
      },
    })
    await use(context)
    await context.dispose()
  },
  offlineRoutes: [
    async ({ context, page }, use, testInfo) => {
      page.on('console', (message) => {
        if (message.type() === 'error') {
          console.log(`  [browser error] ${message.text()}`)
        }
      })
      page.on('pageerror', (error) => {
        console.log(`  [browser uncaught] ${error.message}`)
      })

      // PROBE: `await applyOfflineRoutes(context)` stood here in the reference; left out (no routes).

      const { title, feature, featureDescription } = describeTest(testInfo)
      const startedAt = Date.now()
      const identity = observability.enabled ? mintTestIdentity(title) : null
      activeIdentity = identity
      if (identity) {
        await context.setExtraHTTPHeaders(trackingHeaders(identity))
        await testInfo.attach('kronikol-test-id', { body: identity.testId, contentType: 'text/plain' })
        appendTestRecord({
          event: 'start',
          testId: identity.testId,
          testName: title,
          feature,
          featureDescription: featureDescription || undefined,
          timestamp: new Date().toISOString(),
        })
      }

      await use()

      activeIdentity = null
      if (identity) {
        const endedAt = Date.now()
        const status = testInfo.status ?? 'unknown'
        await exportTestRootSpan(
          { traceId: identity.testId, rootSpanId: identity.rootSpanId, traceparent: identity.traceparent },
          title,
          testInfo.file,
          startedAt,
          endedAt,
          status,
        )
        appendTestRecord({
          event: 'end',
          testId: identity.testId,
          testName: title,
          status,
          durationMs: endedAt - startedAt,
          error: testInfo.error?.message,
          timestamp: new Date().toISOString(),
        })
        testInfo.annotations.push({ type: 'grafana-trace', description: grafanaTraceUrl(identity.testId) })
        testInfo.annotations.push({
          type: 'kronikol-report',
          description: `.logs/kronikol/TestRunReport.html (scenario id ${identity.testId})`,
        })
      }
    },
    { auto: true },
  ],
})

export { expect }
