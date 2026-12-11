import { expect, test } from '@playwright/test'
import { seriousViolations, startInTheme } from './axe.ts'
import { mockApi } from './mock-api.ts'

// Runs against the dev server: /dev/ui is not part of production builds.
for (const theme of ['light', 'dark'] as const) {
  test(`/dev/ui has no serious accessibility violations (${theme})`, async ({ page }) => {
    await startInTheme(page, theme)
    await mockApi(page, { role: 'Attendee' })
    await page.goto('/dev/ui')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    expect(await seriousViolations(page)).toEqual([])
  })
}

test('/dev/ui screenshot', async ({ page }) => {
  test.skip(!process.env.SCREENSHOTS, 'Set SCREENSHOTS=1 to refresh the documentation screenshots.')
  await page.setViewportSize({ width: 1440, height: 900 })
  await startInTheme(page, 'light')
  await mockApi(page, { role: 'Attendee' })
  await page.goto('/dev/ui')
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await page.screenshot({ path: '../docs/screenshots/phase-04/dev-ui.png', fullPage: true })
})
