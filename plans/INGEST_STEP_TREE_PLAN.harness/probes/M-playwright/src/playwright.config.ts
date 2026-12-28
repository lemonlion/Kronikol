import { defineConfig } from '@playwright/test'
import { baseURL } from './tests/config'

/**
 * The #240 probe's config. The reference (C:/Code/sidekick-wt-routeload/tests/playwright.config.ts) is followed where it
 * bears on the tests file: one worker, no retries, not fully parallel, the Kronikol reporter registered by path, and the
 * same `use` artefact options. Left out: playwright-bdd (no features), globalSetup (the stack), the html/json/cucumber
 * reporters, projects (Desktop Chrome, storageState) and locale/timezone, all of which concern a browser the probe never
 * starts. `dump-reporter.ts` is the probe's own: it writes Playwright's raw step tree beside the run as ground truth.
 */
export default defineConfig({
  testDir: './tests',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 60_000,
  forbidOnly: true,
  // Per run (run-probe.js sets it), so the attachment paths a run's tests file names stay valid after the next run.
  outputDir: process.env.PROBE_OUTPUT_DIR ?? './test-results',
  reporter: [['list'], ['./tests/kronikol-reporter.ts'], ['./dump-reporter.ts']],
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
})
