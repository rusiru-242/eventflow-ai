import { expect, test } from '@playwright/test'
import { ROLE_NAMES } from '../src/test/role-permissions.ts'
import { EXPECTED_LANDING } from './expected-nav.ts'
import { mockApi } from './mock-api.ts'

/**
 * Cross-browser smoke (Phase 18): the public pages and, for every role, each navigation entry render a main region without an
 * uncaught script error. Runs in Chromium (the `preview` project) and in Firefox and WebKit (the `firefox` / `webkit` projects).
 */
test('the sign-in page renders and validates', async ({ page }) => {
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  await mockApi(page, { role: 'Attendee' })
  await page.goto('/login')
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText(/Enter your e-mail address/).first()).toBeVisible()
  expect(errors).toEqual([])
})

for (const role of ROLE_NAMES) {
  test(`every ${role} navigation entry renders`, async ({ page }) => {
    test.setTimeout(180_000)
    const errors: string[] = []
    page.on('pageerror', (e) => errors.push(e.message))
    const expected = EXPECTED_LANDING[role]
    await mockApi(page, { role, signedIn: true })
    await page.goto(expected.path)
    const nav = page.getByRole('navigation', { name: expected.navLabel })
    await expect(nav.getByRole('link').first()).toBeVisible()
    const hrefs = [
      ...new Set(await nav.getByRole('link').evaluateAll((links) => links.map((l) => l.getAttribute('href') ?? ''))),
    ].filter((href) => href.startsWith('/'))
    for (const href of hrefs) {
      await page.goto(href)
      await expect(page.getByRole('main')).toBeVisible()
      await page.waitForLoadState('networkidle')
    }
    expect(errors).toEqual([])
  })
}
