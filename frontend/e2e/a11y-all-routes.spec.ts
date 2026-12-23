import { expect, test } from '@playwright/test'
import { ROLE_NAMES } from '../src/test/role-permissions.ts'
import { seriousViolations, startInTheme } from './axe.ts'
import { EXPECTED_LANDING } from './expected-nav.ts'
import { mockApi } from './mock-api.ts'

/**
 * Axe (WCAG 2.0 / 2.1 / 2.2 A and AA, serious and critical) over every navigation entry of every role, signed in, on the
 * mock API. Phase 18: "axe over every route for all roles in CI". The destinations come from what each role's own navigation
 * shows, so a new page in a portal is covered the day it is added. Phase 20A: the same sweep in the dark theme (contrast tokens differ).
 */
for (const theme of ['light', 'dark'] as const) {
  for (const role of ROLE_NAMES) {
    test(`every ${role} navigation entry passes axe (${theme} theme)`, async ({ page }) => {
      test.setTimeout(180_000)
      await startInTheme(page, theme)
      const expected = EXPECTED_LANDING[role]
      await mockApi(page, { role, signedIn: true })
      await page.goto(expected.path)
      if (theme === 'dark') await expect(page.locator('html')).toHaveClass(/dark/) // the sweep really runs in the dark theme
      const nav = page.getByRole('navigation', { name: expected.navLabel })
      await expect(nav.getByRole('link').first()).toBeVisible()
      const hrefs = [
        ...new Set(await nav.getByRole('link').evaluateAll((links) => links.map((l) => l.getAttribute('href') ?? ''))),
      ].filter((href) => href.startsWith('/'))
      expect(hrefs.length).toBeGreaterThan(1)

      const failures: Record<string, unknown> = {}
      for (const href of hrefs) {
        await page.goto(href)
        await expect(page.getByRole('main')).toBeVisible()
        await page.waitForLoadState('networkidle')
        const violations = await seriousViolations(page)
        if (violations.length > 0) failures[href] = violations
      }
      expect(failures).toEqual({})
    })
  }
}
