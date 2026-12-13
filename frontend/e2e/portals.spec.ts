import { expect, test } from '@playwright/test'
import { ROLE_NAMES } from '../src/test/role-permissions.ts'
import { EXPECTED_LANDING } from './expected-nav.ts'
import { mockApi, signIn, watchProblems } from './mock-api.ts'

test.describe('portals per role', () => {
  for (const role of ROLE_NAMES) {
    test(`${role} signs in, lands in the home portal and sees exactly its navigation`, async ({ page }) => {
      const problems = watchProblems(page)
      const api = await mockApi(page, { role })
      const expected = EXPECTED_LANDING[role]

      await page.goto('/login')
      await signIn(page, role)

      await expect(page).toHaveURL(expected.path)
      const nav = page.getByRole('navigation', { name: expected.navLabel })
      await expect(nav.getByRole('link')).toHaveText(expected.nav)
      expect(problems).toEqual([])
      expect(api.unexpected).toEqual([])
    })
  }
})

test.describe('guards', () => {
  test('a signed-out visitor is sent to sign in and comes back afterwards', async ({ page }) => {
    await mockApi(page, { role: 'EventOrganizer' })

    await page.goto('/organizer/events')
    await expect(page).toHaveURL('/login?returnTo=%2Forganizer%2Fevents')
    await signIn(page, 'EventOrganizer')
    await expect(page).toHaveURL('/organizer/events')
    await expect(page.getByText('This page is built in Phase 10 — Organizer Portal')).toBeVisible()
  })

  test('a forbidden URL shows the 403 page', async ({ page }) => {
    const problems = watchProblems(page)
    await mockApi(page, { role: 'Attendee', signedIn: true })

    await page.goto('/admin/users')
    await expect(page.getByRole('heading', { name: "You don't have access to this page" })).toBeVisible()
    await expect(page).toHaveURL('/admin/users')
    expect(problems).toEqual([])
  })

  test('a staff member cannot open admin pages outside their permissions', async ({ page }) => {
    await mockApi(page, { role: 'VenueManager', signedIn: true })

    await page.goto('/admin/budgets')
    await expect(page.getByRole('heading', { name: "You don't have access to this page" })).toBeVisible()
  })

  test('unknown URLs show the 404 page', async ({ page }) => {
    await mockApi(page, { role: 'Attendee' })
    await page.goto('/no/such/page')
    await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible()
  })
})

test.describe('theme and security', () => {
  test('the dark theme can be chosen and is remembered after a reload', async ({ page }) => {
    await mockApi(page, { role: 'Attendee' })
    await page.goto('/login')
    const html = page.locator('html')
    await expect(html).not.toHaveClass(/dark/)

    await page.getByRole('button', { name: 'Theme' }).click()
    await page.getByRole('menuitemradio', { name: 'Dark' }).click()
    await expect(html).toHaveClass(/dark/)

    await page.reload()
    await expect(html).toHaveClass(/dark/)
  })

  test('the production build is served with a strict CSP and no violations', async ({ page }) => {
    const problems = watchProblems(page)
    await mockApi(page, { role: 'SystemAdministrator', signedIn: true })

    const response = await page.goto('/admin')
    const csp = response?.headers()['content-security-policy'] ?? ''
    expect(csp).toContain("script-src 'self'")
    expect(csp).toContain("frame-ancestors 'none'")
    expect(csp).not.toContain('unsafe-eval')
    expect(csp).not.toMatch(/script-src[^;]*unsafe-inline/)
    // The live notifications hub: the API's WebSocket origin is allowed, nothing else.
    expect(csp).toMatch(/connect-src 'self' http:\/\/localhost:5000 ws:\/\/localhost:5000;/)

    await expect(page.getByRole('navigation', { name: 'Admin navigation' })).toBeVisible()
    expect(problems).toEqual([])
  })

  test('robots.txt allows the public site and keeps crawlers out of portals and the API', async ({ request }) => {
    const response = await request.get('/robots.txt')
    expect(response.status()).toBe(200)
    expect(response.headers()['content-type']).toContain('text/plain')
    const body = await response.text()
    expect(body).toContain('Allow: /\n')
    for (const path of ['/app', '/organizer', '/admin', '/api']) {
      expect(body).toContain(`Disallow: ${path}\n`)
    }
  })
})
