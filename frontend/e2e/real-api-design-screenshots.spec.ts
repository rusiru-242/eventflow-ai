import { test, type Page } from '@playwright/test'
import { startInTheme } from './axe.ts'
import { password } from './real-api-helpers.js'

/**
 * Screenshots for docs/screenshots/phase-20c-web: every redesigned page, light and dark, desktop (1440) and phone (390)
 * widths, against the real API on a throwaway demo database. Not a test: it runs with SCREENSHOTS=1 (REAL_API_SCREENSHOTS=1
 * in scripts/ci/real-api-run.sh, which runs it after the behaviour specs so the demo data has history).
 */
const OUT = '../docs/screenshots/phase-20c-web'
test.skip(!process.env.SCREENSHOTS || !password, 'Set SCREENSHOTS=1 and REAL_API_PASSWORD to refresh them.')
test.setTimeout(600_000)

const THEMES = ['light', 'dark'] as const
const SIZES = { desktop: { width: 1440, height: 900 }, mobile: { width: 390, height: 844 } } as const

async function shot(page: Page, theme: string, size: string, name: string) {
  await page.waitForLoadState('networkidle')
  // Web fonts and lazy chunks settled; the page starts at the top.
  await page.evaluate(() => document.fonts.ready)
  await page.evaluate(() => {
    window.scrollTo(0, 0)
  })
  await page.screenshot({ path: `${OUT}/${theme}/${size}/${name}.png`, fullPage: true })
}

async function signIn(page: Page, user: string) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await page.waitForURL((url) => !url.pathname.startsWith('/login'), { timeout: 20_000 })
}

const PUBLIC_PAGES = [
  ['home', '/'],
  ['events', '/events'],
  ['event-detail', '/events/demo-published-music-evening'],
  ['sign-in', '/login'],
  ['register', '/register'],
  ['forgot-password', '/forgot-password'],
] as const

const STAFF: { user: string; pages: readonly (readonly [string, string])[] }[] = [
  {
    user: 'attendee',
    pages: [
      ['attendee-dashboard', '/app'],
      ['attendee-tickets', '/app/tickets'],
      ['attendee-notifications', '/app/notifications'],
      ['attendee-profile', '/app/profile'],
    ],
  },
  {
    user: 'organizer',
    pages: [
      ['organizer-dashboard', '/organizer'],
      ['organizer-events', '/organizer/events'],
    ],
  },
  { user: 'approver', pages: [['approval-center', '/admin/approvals']] },
  { user: 'venues', pages: [['venue-manager', '/admin/venues']] },
  { user: 'resources', pages: [['resource-manager', '/admin/resources']] },
  {
    user: 'admin',
    pages: [
      ['admin-overview', '/admin'],
      ['admin-users', '/admin/users'],
    ],
  },
]

for (const theme of THEMES) {
  for (const [sizeName, viewport] of Object.entries(SIZES)) {
    test(`${theme} ${sizeName}`, async ({ browser }) => {
      const context = await browser.newContext({ viewport })
      const page = await context.newPage()
      await startInTheme(page, theme)
      for (const [name, path] of PUBLIC_PAGES) {
        await page.goto(path)
        await shot(page, theme, sizeName, name)
      }
      for (const { user, pages } of STAFF) {
        const staffContext = await browser.newContext({ viewport })
        const staffPage = await staffContext.newPage()
        await startInTheme(staffPage, theme)
        await signIn(staffPage, user)
        for (const [name, path] of pages) {
          await staffPage.goto(path)
          await shot(staffPage, theme, sizeName, name)
        }
        await staffContext.close()
      }
      await context.close()
    })
  }
}
