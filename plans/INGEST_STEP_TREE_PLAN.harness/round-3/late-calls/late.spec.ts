import type { APIRequestContext, Page } from '@playwright/test'
import { test } from './fixtures'

/**
 * #240 late-call probe (INGEST_STEP_TREE_PLAN.md §10, "Calls no step awaits"). Three kinds of call reach the tap:
 *
 * - Awaited, through the `request` fixture: GET /t/<test>/<true step path>/<label>, as in probe M.
 * - Awaited, the page itself: GET /page/<test>/<step path of the goto>/<test>-page, which goto awaits (load).
 * - Late, sent by the page's own script, which no step awaits: GET (POST for the beacon) /late/<test>/<cause>/<label>,
 *   <cause> being the true step path of the action that set the call off. The test declares each cause in the page
 *   URL's fragment, which is never sent to the tap:
 *     search=<path>  a debounced search: a fetch 150 ms after the last input event, set off by fill
 *     poll=<path>    a poll: a fetch every 200 ms, four times, set off by click
 *     beacon=<path>  an analytics beacon: navigator.sendBeacon 100 ms after load, set off by goto
 *
 * Every step that sets a late call off returns as soon as its action has; the next step waits (page.waitForTimeout) and
 * makes an awaited call of its own. Paths are numbered as a report that read the tree right numbers rows; make_case.py
 * checks each against Playwright's own tree (dump-reporter.ts).
 */
const call = (request: APIRequestContext, t: string, at: string, label: string) => request.get(`/t/${t}/${at}/${label}`)
const open = (page: Page, t: string, at: string, causes: string) => page.goto(`/page/${t}/${at}/${t}-page#${causes}`)

// The late search (cause 1) lands in the next sibling, 2; the beacon (cause 0) lands two siblings on, in 2 as well,
// unless the fill takes long enough for it to land in 1.
test('l1 late calls land in a later sibling', async ({ page, request }) => {
  await test.step('Open the page', async () => {
    await open(page, 'l1', '0', 'beacon=0&search=1')
  })
  await test.step('Type a search', async () => {
    await page.fill('#q', 'kronikol')
  })
  await test.step('Wait, then call', async () => {
    await page.waitForTimeout(400)
    await call(request, 'l1', '2', 'l1-own')
  })
})

// The beacon (cause 1, the last step) lands after the last step has ended, while the test body still runs.
test('l2 a late beacon lands after the last step', async ({ page, request }) => {
  await test.step('Call first', async () => {
    await call(request, 'l2', '0', 'l2-own')
  })
  await test.step('Open the page', async () => {
    await open(page, 'l2', '1', 'beacon=1')
  })
  await page.waitForTimeout(400) // no step runs: the beacon lands here
})

// The poll is set off in a nested step (1.0). Poll 1 lands in its next nested sibling (1.1), polls 2 and 3 in the next
// top-level step (2), poll 4 after the last step. The call in 1.1 is awaited and made after the click.
test('l3 a poll set off in a nested step', async ({ page, request }) => {
  await test.step('Open the page', async () => {
    await open(page, 'l3', '0', 'poll=1.0')
  })
  await test.step('Start polling', async () => {
    await test.step('Click start', async () => {
      await page.click('#poll')
    })
    await test.step('Wait, then call', async () => {
      await page.waitForTimeout(300)
      await call(request, 'l3', '1.1', 'l3-own-1')
    })
  })
  await test.step('Wait, then call again', async () => {
    await page.waitForTimeout(400)
    await call(request, 'l3', '2', 'l3-own-2')
  })
  await page.waitForTimeout(400) // no step runs: poll 4 lands here
})

// The search is set off at the top level (0) and lands in a child (1.0) of the next step.
test('l4 a late search lands in a child of the next step', async ({ page, request }) => {
  await test.step('Open and type', async () => {
    await open(page, 'l4', '0', 'search=0')
    await page.fill('#q', 'kronikol')
  })
  await test.step('Check the results', async () => {
    await test.step('Wait for them', async () => {
      await page.waitForTimeout(300)
      await call(request, 'l4', '1.0', 'l4-own-1')
    })
    await call(request, 'l4', '1', 'l4-own-2')
  })
})

// Not late: no step awaits the search, but its own step (1.0) outlasts it.
test('l5 a search its own step outlasts', async ({ page, request }) => {
  await test.step('Open the page', async () => {
    await open(page, 'l5', '0', 'search=1.0')
  })
  await test.step('Search', async () => {
    await test.step('Type and wait', async () => {
      await page.fill('#q', 'kronikol')
      await page.waitForTimeout(400)
    })
    await call(request, 'l5', '1', 'l5-own')
  })
})

// The search is set off in a nested step (1.0) and lands in its next nested sibling (1.1).
test('l6 a late search lands in the next nested step', async ({ page, request }) => {
  await test.step('Open the page', async () => {
    await open(page, 'l6', '0', 'search=1.0')
  })
  await test.step('Search', async () => {
    await test.step('Type', async () => {
      await page.fill('#q', 'kronikol')
    })
    await test.step('Wait, then call', async () => {
      await page.waitForTimeout(400)
      await call(request, 'l6', '1.1', 'l6-own')
    })
  })
})

// No late call: an awaited call made after a page action in the same step, then the next step's own call.
test('l7 an awaited call after a page action', async ({ page, request }) => {
  await test.step('Open the page, then call', async () => {
    await open(page, 'l7', '0', '')
    await call(request, 'l7', '0', 'l7-own-0')
  })
  await test.step('Call again', async () => {
    await page.waitForTimeout(100)
    await call(request, 'l7', '1', 'l7-own-1')
  })
})
