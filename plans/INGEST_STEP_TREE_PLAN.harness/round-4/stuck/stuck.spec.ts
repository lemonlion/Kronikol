import type { APIRequestContext, Page } from '@playwright/test'
import { expect, test } from './fixtures'

/**
 * #240 round 4: steps that do not end as steps should. Every step's title is unique in its test. An awaited call goes to
 * /t/<test>/<title of the step that makes it, as a slug>/<label>; a call the page sends late to /late/<test>/<slug>/<label>.
 * read_stuck.py checks each against Playwright's own tree and against what the report lists at the call's stepPath.
 */
const sleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms))
const call = (request: APIRequestContext, t: string, at: string, label: string) => request.get(`/t/${t}/${at}/${label}`)
const open = (page: Page, t: string, at: string, causes: string) => page.goto(`/page/${t}/${at}/${t}-page#${causes}`)

test('t1 the test times out on an action in a nested step', async ({ page, request }) => {
  test.setTimeout(1500)
  await test.step('Given the page', async () => {
    await open(page, 't1', 'given-the-page', '')
  })
  await test.step('When the parent runs', async () => {
    await call(request, 't1', 'when-the-parent-runs', 't1-parent')
    await test.step('The quick child', async () => {
      await call(request, 't1', 'the-quick-child', 't1-quick')
    })
    await test.step('The stuck child', async () => {
      await call(request, 't1', 'the-stuck-child', 't1-stuck')
      await page.click('#missing')
    })
  })
})

test('t2 the test times out on a promise in a nested step', async ({ request }) => {
  test.setTimeout(1500)
  await test.step('Given a first step', async () => {
    await call(request, 't2', 'given-a-first-step', 't2-first')
  })
  await test.step('When the parent runs', async () => {
    await call(request, 't2', 'when-the-parent-runs', 't2-parent')
    await test.step('The quick child', async () => {
      await call(request, 't2', 'the-quick-child', 't2-quick')
    })
    await test.step('The stuck child', async () => {
      await call(request, 't2', 'the-stuck-child', 't2-stuck-1')
      await sleep(200)
      await call(request, 't2', 'the-stuck-child', 't2-stuck-2')
      await new Promise(() => {})
    })
  })
})

test('t3 a step with its own timeout', async ({ request }) => {
  await test.step('When the parent runs', async () => {
    await test
      .step(
        'The step that times out',
        async () => {
          await call(request, 't3', 'the-step-that-times-out', 't3-in')
          await sleep(500)
          await call(request, 't3', 'the-step-that-times-out', 't3-after-its-timeout')
        },
        { timeout: 200 },
      )
      .catch(() => {})
    await call(request, 't3', 'when-the-parent-runs', 't3-parent-after')
    await sleep(500)
  })
})

test('t4 a toPass loop with a step in it', async ({ request }) => {
  await test.step('Then it settles', async () => {
    let n = 0
    await expect(async () => {
      n += 1
      const at = n
      await test.step(`Attempt ${at}`, async () => {
        await call(request, 't4', `attempt-${at}`, `t4-${at}`)
      })
      expect(at).toBe(3)
    }).toPass({ intervals: [50] })
    await call(request, 't4', 'then-it-settles', 't4-parent-after')
  })
})

test('t5 a step nobody awaits', async ({ request }) => {
  const floating = test.step('The floating step', async () => {
    await call(request, 't5', 'the-floating-step', 't5-floating-1')
    await sleep(350)
    await call(request, 't5', 'the-floating-step', 't5-floating-2')
  })
  await test.step('The next step', async () => {
    await sleep(100)
    await call(request, 't5', 'the-next-step', 't5-next')
  })
  await test.step('The step after', async () => {
    await sleep(100)
    await call(request, 't5', 'the-step-after', 't5-after')
  })
  await floating
  await test.step('The last step', async () => {
    await call(request, 't5', 'the-last-step', 't5-last')
  })
})

test('t6 a skipped step', async ({ request }) => {
  await test.step('Before the skip', async () => {
    await call(request, 't6', 'before-the-skip', 't6-before')
  })
  await test.step.skip('The skipped step', async () => {
    await call(request, 't6', 'the-skipped-step', 't6-never')
  })
  await test.step('After the skip', async () => {
    await call(request, 't6', 'after-the-skip', 't6-after')
  })
})

test.describe('retried', () => {
  test.describe.configure({ retries: 1 })
  test('t7 a retried test', async ({ request }, testInfo) => {
    await test.step('Do it', async () => {
      await call(request, 't7', 'do-it', `t7-own-${testInfo.retry}`)
      await test.step('The inner step', async () => {
        await call(request, 't7', 'the-inner-step', `t7-inner-${testInfo.retry}`)
        if (testInfo.retry === 0) throw new Error('the first attempt fails')
      })
    })
  })
})

test('t8 a failing Then waits while the page calls', async ({ page }) => {
  await test.step('Given the open page', async () => {
    await open(page, 't8', 'given-the-open-page', 'search=when-I-type')
  })
  await test.step('When I type', async () => {
    await page.fill('#q', 'kronikol')
  })
  await test.step('Then I see the results', async () => {
    await expect(page.locator('#results')).toBeVisible({ timeout: 600 })
  })
})

test('t9 one branch fails while the other runs', async ({ request }) => {
  await test.step('Run both', async () => {
    await Promise.all([
      test.step('The branch that fails', async () => {
        await call(request, 't9', 'the-branch-that-fails', 't9-fails')
        await sleep(60)
        throw new Error('this branch fails')
      }),
      test.step('The branch that goes on', async () => {
        await sleep(20)
        await call(request, 't9', 'the-branch-that-goes-on', 't9-goes-on')
        await sleep(3000)
      }),
    ])
  })
})

test('t10 the test times out in a child of a child', async ({ request }) => {
  test.setTimeout(1200)
  await test.step('Level zero', async () => {
    await test.step('Level one', async () => {
      await test.step('Level two', async () => {
        await call(request, 't10', 'level-two', 't10-two')
        await new Promise(() => {})
      })
    })
  })
})
