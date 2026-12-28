import { expect, test } from './fixtures'

/** The quick branch of a Promise.all fails in a sub-step that only checks, while the other branch makes its call. */
for (let i = 0; i < 30; i++) {
  test(`g${i} a quick branch fails beside a call`, async ({ request }) => {
    await test.step('When both run', async () => {
      await Promise.allSettled([
        test.step('the checking branch', async () => {
          await test.step('the stock is known', async () => {
            throw new Error('the stock is unknown')
          })
        }),
        test.step('the calling branch', async () => {
          await request.get(`/t/g${i}/0.1/call`)
        }),
      ]).then((r) => {
        for (const x of r) if (x.status === 'rejected') throw x.reason
      })
    })
  })
}
