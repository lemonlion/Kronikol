import { defineConfig } from '@playwright/test'
import { baseURL } from './tests/config'

/**
 * The #240 late-call probe's config: probe M's (pw-probe/playwright.config.ts) with the browser named. The reference
 * (C:/Code/sidekick-wt-routeload/tests/playwright.config.ts) is followed where it bears on the tests file: one worker,
 * no retries, not fully parallel, the Kronikol reporter registered by path, and the same `use` artefact options. Left
 * out: playwright-bdd (no features), globalSetup (the stack), the html/json/cucumber reporters, projects (Desktop
 * Chrome, storageState) and locale/timezone. `dump-reporter.ts` is the probe's own: it writes Playwright's raw step tree
 * beside the run as ground truth.
 *
 * The browser: Playwright's own bundled Chromium (for 1.61.0, build 1228's headless shell), headless. No `channel` and
 * no `executablePath`, here or anywhere: an installed Chrome or Edge on a fresh profile locks the owner out of Windows.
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
    browserName: 'chromium',
    headless: true,
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
})
