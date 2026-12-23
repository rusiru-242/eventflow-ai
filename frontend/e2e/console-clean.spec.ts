import { expect, test, type Page } from '@playwright/test'
import { mockApi } from './mock-api.ts'

/** Every console error and page error, whatever its text: a clean first load must have none (a 401 from a silent refresh counts). */
function collectConsoleErrors(page: Page) {
  const errors: string[] = []
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push(`console: ${message.text()}`)
  })
  page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`))
  page.on('response', (response) => {
    if (response.status() >= 400)
      errors.push(`http ${String(response.status())}: ${response.request().method()} ${response.url()}`)
  })
  return errors
}

test.describe('no console errors on first load', () => {
  test('the public site, for an anonymous visitor, makes no refresh request and logs nothing', async ({ page }) => {
    const errors = collectConsoleErrors(page)
    const refreshCalls: string[] = []
    page.on('request', (request) => {
      if (request.url().includes('/auth/refresh')) refreshCalls.push(request.url())
    })
    await mockApi(page, { role: 'Attendee' })

    for (const path of ['/', '/events', '/about', '/login']) {
      await page.goto(path)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    }

    expect(refreshCalls).toEqual([])
    expect(errors).toEqual([])
  })

  test('a signed-in organizer portal loads without errors (the hint lets the silent refresh restore the session)', async ({
    page,
  }) => {
    const errors = collectConsoleErrors(page)
    await mockApi(page, { role: 'EventOrganizer', signedIn: true })

    await page.goto('/organizer/events')
    await expect(page.getByRole('heading', { level: 1, name: 'My events' })).toBeVisible()

    expect(errors).toEqual([])
  })

  test('a stale session hint (cookie gone) costs one refresh, then the hint is cleared and the next load is silent', async ({
    page,
  }) => {
    await mockApi(page, { role: 'Attendee' })
    await page.addInitScript(() => {
      if (!sessionStorage.getItem('seeded')) {
        localStorage.setItem('eventflow.session-hint', '1')
        sessionStorage.setItem('seeded', '1')
      }
    })
    await page.goto('/')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect.poll(() => page.evaluate(() => localStorage.getItem('eventflow.session-hint'))).toBeNull()

    const refreshCalls: string[] = []
    page.on('request', (request) => {
      if (request.url().includes('/auth/refresh')) refreshCalls.push(request.url())
    })
    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    expect(refreshCalls).toEqual([])
  })
})
