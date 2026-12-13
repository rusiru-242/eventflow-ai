import { expect, test } from '@playwright/test'
import { seriousViolations, startInTheme } from './axe.ts'
import { e2eEvents, mockApi } from './mock-api.ts'

for (const theme of ['light', 'dark'] as const) {
  test.describe(`accessibility (${theme})`, () => {
    test('sign-in page', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee' })
      await page.goto('/login')
      await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('admin dashboard', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'SystemAdministrator', signedIn: true })
      await page.goto('/admin')
      await expect(page.getByRole('navigation', { name: 'Admin navigation' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('attendee dashboard', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', signedIn: true })
      await page.goto('/app')
      await expect(page.getByRole('navigation', { name: 'Attendee navigation' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('home page', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', events: e2eEvents() })
      await page.goto('/')
      await expect(page.getByRole('link', { name: 'Harbour Jazz Night' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('events page', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', events: e2eEvents() })
      await page.goto('/events')
      await expect(page.getByRole('link', { name: 'Winter Gala' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('event details', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', events: e2eEvents() })
      await page.goto('/events/harbour-jazz-night')
      await expect(page.getByRole('list', { name: 'Tickets' })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })

    test('ticket page', async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', signedIn: true, events: e2eEvents() })
      await page.goto('/events/harbour-jazz-night')
      await page.getByRole('listitem').filter({ hasText: 'General' }).getByRole('button', { name: 'Register' }).click()
      await page.getByRole('link', { name: 'Go to my tickets' }).click()
      await page.getByRole('link', { name: 'Show QR code' }).click()
      await expect(page.getByRole('img', { name: /QR code/ })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })
  })
}
