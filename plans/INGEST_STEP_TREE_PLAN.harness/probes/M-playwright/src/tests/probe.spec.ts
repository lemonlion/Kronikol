import type { APIRequestContext } from '@playwright/test'
import { expect, test } from './fixtures'

/**
 * #240 probe (INGEST_STEP_TREE_PLAN.harness/probes/M-playwright). Every call goes to the local tap as
 * GET /t/<test>/<true step path>/<label>: the path is the step the call is made in, numbered as a report that read the
 * tree right would number it ('none': no step; 'hook', 'hook.0': inside beforeEach, which the reporter never writes).
 * The path is checked mechanically against Playwright's own tree afterwards (dump-reporter.ts).
 */
const sleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms))

async function call(request: APIRequestContext, t: string, at: string, label: string) {
  return request.get(`/t/${t}/${at}/${label}`)
}

test('a 240 shape', async ({ request }) => {
  await test.step('Given the parent', async () => {
    await call(request, 'a', '0', 'a-parent-before')
    await test.step('The first child', async () => {
      await call(request, 'a', '0.0', 'a-child1')
      await test.step('The grandchild', async () => {
        await call(request, 'a', '0.0.0', 'a-grandchild')
      })
      await call(request, 'a', '0.0', 'a-child1-after-grandchild')
    })
    await test.step('The second child', async () => {
      await call(request, 'a', '0.1', 'a-child2')
    })
    await call(request, 'a', '0', 'a-parent-after')
  })
  await test.step('When the next', async () => {
    await call(request, 'a', '1', 'a-next')
  })
})

test('b Promise.all under a parent', async ({ request }) => {
  await test.step('Run both branches', async () => {
    await call(request, 'b', '0', 'b-parent-before')
    await Promise.all([
      test.step('Branch A', async () => {
        await call(request, 'b', '0.0', 'b-a-first')
        await sleep(40)
        await test.step('Branch A child', async () => {
          await call(request, 'b', '0.0.0', 'b-a-child')
        })
        await call(request, 'b', '0.0', 'b-a-last')
      }),
      test.step('Branch B', async () => {
        await call(request, 'b', '0.1', 'b-b-first')
        await test.step('Branch B child', async () => {
          await call(request, 'b', '0.1.0', 'b-b-child')
        })
        await sleep(60)
        await call(request, 'b', '0.1', 'b-b-last')
      }),
      (async () => {
        await sleep(20)
        await call(request, 'b', '0', 'b-parent-during')
      })(),
    ])
    await call(request, 'b', '0', 'b-parent-after')
  })
})

test('b2 Promise.all at the top level', async ({ request }) => {
  await call(request, 'b2', 'none', 'b2-before-any-step')
  await Promise.all([
    test.step('Top A', async () => {
      await call(request, 'b2', '0', 'b2-a-first')
      await sleep(30)
      await test.step('Top A child', async () => {
        await call(request, 'b2', '0.0', 'b2-a-child')
      })
    }),
    test.step('Top B', async () => {
      await call(request, 'b2', '1', 'b2-b-first')
      await test.step('Top B child', async () => {
        await call(request, 'b2', '1.0', 'b2-b-child')
      })
      await sleep(50)
      await call(request, 'b2', '1', 'b2-b-last')
    }),
  ])
  await test.step('Top C', async () => {
    await call(request, 'b2', '2', 'b2-c')
  })
})

test('c expect inside a child', async ({ request }) => {
  await test.step('Outer step', async () => {
    await call(request, 'c', '0', 'c-outer-before')
    await test.step('Inner step with expects', async () => {
      const res = await call(request, 'c', '0.0', 'c-inner-before')
      expect(res.status()).toBe(200)
      await expect(res).toBeOK()
      await call(request, 'c', '0.0', 'c-inner-after')
    })
    await call(request, 'c', '0', 'c-outer-after')
  })
  await test.step('Second step', async () => {
    await call(request, 'c', '1', 'c-second')
  })
})

test.describe('d', () => {
  test.beforeEach(async ({ request }) => {
    await call(request, 'd', 'hook', 'd-hook-own')
    await test.step('Step inside beforeEach', async () => {
      await call(request, 'd', 'hook.0', 'd-hook-step')
    })
  })

  test('d beforeEach makes a call and holds a step', async ({ request }) => {
    await call(request, 'd', 'none', 'd-body-before-any-step')
    await test.step('Body step', async () => {
      await call(request, 'd', '0', 'd-body-step')
    })
  })
})

test('e a boxed step', async ({ request }) => {
  await test.step(
    'Boxed step',
    async () => {
      await call(request, 'e', '0', 'e-box-own')
      await test.step('Inside the box', async () => {
        await call(request, 'e', '0.0', 'e-box-inner')
      })
      await call(request, 'e', '0', 'e-box-after-inner')
    },
    { box: true },
  )
  await test.step('After the box', async () => {
    await call(request, 'e', '1', 'e-after-box')
  })
})

test('f a failing grandchild', async ({ request }) => {
  await test.step('Top step', async () => {
    await call(request, 'f', '0', 'f-top')
    await test.step('Child step', async () => {
      await call(request, 'f', '0.0', 'f-child')
      await test.step('Failing grandchild', async () => {
        await call(request, 'f', '0.0.0', 'f-grandchild')
        expect(1, 'the grandchild fails on purpose').toBe(2)
      })
    })
  })
})

test('g calls at a step start', async ({ request }) => {
  await test.step('Step one', async () => {
    await call(request, 'g', '0', 'g-s1')
  })
  await test.step('Step two', async () => {
    await call(request, 'g', '1', 'g-s2')
  })
  await test.step('Step three', async () => {
    await call(request, 'g', '2', 'g-s3')
  })
  await test.step('Step four', async () => {
    await test.step('Step four child one', async () => {
      await call(request, 'g', '3.0', 'g-s4-child1')
    })
    await test.step('Step four child two', async () => {
      await call(request, 'g', '3.1', 'g-s4-child2')
    })
  })
  await test.step('Step five', async () => {
    await call(request, 'g', '4', 'g-s5')
  })
  await test.step('Step six', async () => {
    await call(request, 'g', '5', 'g-s6')
  })
})
