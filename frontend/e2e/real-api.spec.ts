import { expect, test } from '@playwright/test'

/**
 * Against the real API (see playwright.real-api.config.ts): a demo user registers for the seeded published event,
 * opens the ticket's QR code, cancels, and the dispatcher's in-app notification arrives live on the bell.
 */
const email = process.env.REAL_API_EMAIL ?? ''
const password = process.env.REAL_API_PASSWORD ?? ''

test.skip(!email || !password, 'Set REAL_API_EMAIL and REAL_API_PASSWORD (a demo user of a throwaway database).')

test('register for a seeded event, see the ticket, get a notification after cancelling', async ({ page }) => {
  const problems: string[] = []
  page.on('console', (message) => {
    if (message.type() === 'error' && /Content Security Policy|Refused to/i.test(message.text()))
      problems.push(message.text())
  })
  page.on('pageerror', (error) => problems.push(error.message))

  await page.goto('/events')
  await page.getByRole('link', { name: 'Music Evening (demo)' }).click()
  await page
    .getByRole('listitem')
    .filter({ hasText: 'Standard' })
    .getByRole('link', { name: 'Sign in to register' })
    .click()
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/events\/demo-published-music-evening$/)

  await page.getByRole('listitem').filter({ hasText: 'Standard' }).getByRole('button', { name: 'Register' }).click()
  await expect(page.getByText('You are registered (Standard).')).toBeVisible()
  await page.getByRole('link', { name: 'Go to my tickets' }).click()
  await page.getByRole('link', { name: 'Show QR code' }).first().click()
  await expect(page.getByRole('img', { name: /QR code for your Standard ticket/ })).toBeVisible()

  await page.goto('/app/notifications')
  const bell = page.getByRole('button', { name: /^Notifications/ })
  await expect(bell).toBeVisible()
  const unreadMatch = /(\d+) unread/.exec((await bell.getAttribute('aria-label')) ?? '')
  const before = unreadMatch ? Number(unreadMatch[1]) : 0

  await page.goto('/app/registrations')
  await page
    .getByRole('listitem')
    .filter({ hasText: 'Music Evening (demo)' })
    .getByRole('button', { name: 'Cancel registration' })
    .click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Cancel registration' }).click()
  await expect(page.getByText('Registration cancelled.', { exact: true })).toBeVisible()

  // The outbox kick wakes the dispatcher; the notification is pushed over the hub without a reload.
  await expect(page.getByRole('button', { name: `Notifications, ${String(before + 1)} unread` })).toBeVisible({
    timeout: 15_000,
  })
  await page.getByRole('link', { name: 'Notifications' }).first().click()
  await expect(
    page.getByRole('article', { name: /^Registration cancelled: Music Evening \(demo\) \(unread\)$/ }),
  ).toBeVisible()
  expect(problems).toEqual([])
})
