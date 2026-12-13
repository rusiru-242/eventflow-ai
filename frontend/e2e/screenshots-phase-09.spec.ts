import { expect, test, type Page } from '@playwright/test'
import { startInTheme } from './axe.ts'
import { e2eEvents, mockApi } from './mock-api.ts'

/**
 * Screenshots for docs/screenshots/phase-09. Not a test: run with SCREENSHOTS=1 npx playwright test screenshots-phase-09.
 * The pages run against the mocked API of e2e/mock-api.ts (its e2e test events), never a real server.
 */
const OUT = '../docs/screenshots/phase-09'

test.skip(!process.env.SCREENSHOTS, 'Set SCREENSHOTS=1 to refresh the documentation screenshots.')
test.use({ viewport: { width: 1440, height: 900 } })

async function registered(page: Page) {
  const api = await mockApi(page, { role: 'Attendee', signedIn: true, events: e2eEvents() })
  await page.goto('/events/harbour-jazz-night')
  await page.getByRole('listitem').filter({ hasText: 'General' }).getByRole('button', { name: 'Register' }).click()
  await expect(page.getByText('You are registered (General).')).toBeVisible()
  return api
}

test('home', async ({ page }) => {
  await startInTheme(page, 'light')
  await mockApi(page, { role: 'Attendee', events: e2eEvents() })
  await page.goto('/')
  await expect(page.getByRole('link', { name: 'Harbour Jazz Night' })).toBeVisible()
  await page.screenshot({ path: `${OUT}/home.png`, fullPage: true })
})

test('events', async ({ page }) => {
  await startInTheme(page, 'light')
  await mockApi(page, { role: 'Attendee', events: e2eEvents() })
  await page.goto('/events')
  await expect(page.getByRole('link', { name: 'Winter Gala' })).toBeVisible()
  await page.screenshot({ path: `${OUT}/events.png`, fullPage: true })
})

test('event details', async ({ page }) => {
  await startInTheme(page, 'light')
  await mockApi(page, { role: 'Attendee', events: e2eEvents() })
  await page.goto('/events/harbour-jazz-night')
  await expect(page.getByRole('list', { name: 'Tickets' })).toBeVisible()
  await page.screenshot({ path: `${OUT}/event-details.png`, fullPage: true })
})

test('register flow', async ({ page }) => {
  await startInTheme(page, 'light')
  await registered(page)
  await page.screenshot({ path: `${OUT}/register-flow.png`, fullPage: true })
})

test('ticket with QR', async ({ page }) => {
  await startInTheme(page, 'light')
  await registered(page)
  await page.getByRole('link', { name: 'Go to my tickets' }).click()
  await page.getByRole('link', { name: 'Show QR code' }).click()
  await expect(page.getByRole('img', { name: /QR code/ })).toBeVisible()
  await page.screenshot({ path: `${OUT}/ticket-qr.png`, fullPage: true })
})

test('notifications', async ({ page }) => {
  await startInTheme(page, 'dark')
  const api = await registered(page)
  await page.goto('/app/registrations')
  await page.getByRole('button', { name: 'Cancel registration' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Cancel registration' }).click()
  await expect.poll(() => api.liveConnections()).toBe(1)
  api.notify({
    type: 'registration.promoted',
    title: 'You have a seat: Winter Gala',
    body: 'A seat opened up for Winter Gala. Your waitlist place is now a registration and your ticket is ready.',
    link: '/app/tickets',
  })
  await page.goto('/app/notifications')
  await expect(page.getByRole('article').first()).toBeVisible()
  await page.getByRole('button', { name: /Notifications, \d+ unread/ }).click()
  await expect(page.getByRole('dialog')).toBeVisible()
  await page.screenshot({ path: `${OUT}/notifications.png`, fullPage: true })
})

test.describe('mobile', () => {
  test.use({ viewport: { width: 375, height: 812 }, isMobile: true, hasTouch: true })

  test('mobile view', async ({ page }) => {
    await startInTheme(page, 'light')
    await mockApi(page, { role: 'Attendee', events: e2eEvents() })
    await page.goto('/events/harbour-jazz-night')
    await expect(page.getByRole('list', { name: 'Tickets' })).toBeVisible()
    await page.screenshot({ path: `${OUT}/mobile-event-details.png`, fullPage: true })
  })
})
