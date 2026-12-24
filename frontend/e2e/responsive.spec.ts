import { expect, test, type Page } from '@playwright/test'
import { startInTheme } from './axe.ts'
import { e2eEvents, mockApi } from './mock-api.ts'

/**
 * Phase 20C: no horizontal scroll from a 320 px phone (also what a 1280 px window shows at 200% zoom: 640 px, and a 640 px
 * phone at 200%: 320 px) up to 1920 px, in both themes. The huge editorial headings and the mono labels must wrap, not push the
 * page wider than the viewport.
 */
const WIDTHS = [320, 360, 768, 1920] as const

async function expectNoHorizontalScroll(page: Page, where: string) {
  await page.waitForLoadState('networkidle')
  const overflow = await page.evaluate(() => {
    const root = document.documentElement
    const wide = [...document.querySelectorAll<HTMLElement>('body *')]
      .filter(
        (el) => el.getBoundingClientRect().right > root.clientWidth + 1 && getComputedStyle(el).position !== 'fixed',
      )
      .slice(0, 3)
      .map((el) => `${el.tagName.toLowerCase()}.${(el.getAttribute('class') ?? '').slice(0, 60)}`)
    return { scroll: root.scrollWidth, client: root.clientWidth, wide }
  })
  expect(
    overflow.scroll,
    `${where}: scrollWidth ${String(overflow.scroll)} > ${String(overflow.client)}; wide: ${overflow.wide.join(' | ')}`,
  ).toBeLessThanOrEqual(overflow.client)
}

for (const theme of ['light', 'dark'] as const) {
  for (const width of WIDTHS) {
    test(`public pages do not scroll sideways at ${String(width)} px (${theme})`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 })
      await startInTheme(page, theme)
      await mockApi(page, { role: 'Attendee', events: e2eEvents() })
      const slug = 'harbour-jazz-night'
      for (const path of ['/', '/events', `/events/${slug}`, '/login', '/register', '/forgot-password', '/about']) {
        await page.goto(path)
        await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
        await expectNoHorizontalScroll(page, `${path} at ${String(width)} px`)
      }
    })

    test(`portals do not scroll sideways at ${String(width)} px (${theme})`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 })
      await startInTheme(page, theme)
      for (const [role, paths] of [
        ['Attendee', ['/app', '/app/tickets', '/app/notifications', '/app/profile']],
        ['EventOrganizer', ['/organizer', '/organizer/events']],
        ['EventApprover', ['/admin/approvals']],
        ['SystemAdministrator', ['/admin', '/admin/users']],
      ] as const) {
        await mockApi(page, { role, signedIn: true })
        for (const path of paths) {
          await page.goto(path)
          await expect(page.getByRole('main')).toBeVisible()
          await expectNoHorizontalScroll(page, `${role} ${path} at ${String(width)} px`)
        }
      }
    })
  }
}
