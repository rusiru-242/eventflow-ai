import { expect, test } from '@playwright/test'
import { ROLE_NAMES, type RoleName } from '../../src/test/role-permissions.ts'
import { EXPECTED_LANDING } from '../expected-nav.ts'
import { account, loadCredentials, type QaSlot } from './qa-config.ts'

const SLOT_OF: Partial<Record<RoleName, QaSlot>> = {
  Attendee: 'attendee',
  EventOrganizer: 'organizer',
  EventApprover: 'approver1',
  VenueManager: 'venue',
  ResourceManager: 'resource',
  SystemAdministrator: 'admin',
}

/** Pause between roles so the whole walk stays under the per-IP rate limit (1000 requests a minute) of a shared test address. */
const PAUSE_MS = 20_000

/** Each role signs in through the real UI and visits every entry of its own navigation. Signing in writes audit rows only; no business data changes. */
for (const role of ROLE_NAMES) {
  const slot = SLOT_OF[role]
  if (!slot) continue
  test(`${role}: signs in, lands in its portal, sees its navigation and every entry renders`, async ({
    page,
  }, testInfo) => {
    test.setTimeout(180_000)
    await page.waitForTimeout(testInfo.retry > 0 || role === ROLE_NAMES[0] ? 65_000 : PAUSE_MS)
    test.skip(!loadCredentials().accounts.some((a) => a.slot === slot), `no ${slot} account`)
    const who = account(slot)
    const expected = EXPECTED_LANDING[role]
    const problems: string[] = []
    page.on('console', (m) => {
      if (m.type() === 'error') problems.push(`console: ${m.text()}`)
    })
    page.on('pageerror', (e) => problems.push(`pageerror: ${e.message}`))
    page.on('response', (r) => {
      if (r.status() >= 500) problems.push(`http ${String(r.status())} ${r.url()}`)
    })

    await page.goto('/login')
    await page.getByLabel('E-mail').fill(who.email)
    await page.getByLabel('Password').fill(who.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page).toHaveURL(new RegExp(`${expected.path}$`))

    const nav = page.getByRole('navigation', { name: expected.navLabel })
    await expect(nav.getByRole('link')).toHaveText(expected.nav)
    await test
      .info()
      .attach(`${role}-landing`, { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

    const hrefs = [
      ...new Set(await nav.getByRole('link').evaluateAll((links) => links.map((l) => l.getAttribute('href') ?? ''))),
    ].filter((h) => h.startsWith('/'))
    for (const href of hrefs) {
      await page.goto(href)
      await expect(page.getByRole('main')).toBeVisible()
      await page.waitForLoadState('networkidle')
      await expect(page.getByRole('heading', { level: 1 }).first()).toBeVisible()
      expect(
        await page.getByText(/something went wrong|unexpected error/i).count(),
        `${href} shows an error state`,
      ).toBe(0)
    }
    expect(problems).toEqual([])
  })
}
