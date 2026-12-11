import { expect, test } from '@playwright/test'
import { seriousViolations, startInTheme } from './axe.ts'
import { mockApi } from './mock-api.ts'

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
      await mockApi(page, { role: 'Attendee' })
      await page.goto('/')
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })
  })
}
