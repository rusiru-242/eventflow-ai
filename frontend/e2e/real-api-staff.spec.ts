import { readFileSync } from 'node:fs'
import { expect, test, type Browser, type Page } from '@playwright/test'

/**
 * The complete manual path against the real API (playwright.real-api.config.ts), entirely through the UI: an
 * administrator adds a two-approver policy, the organizer creates and submits an event, two approvers approve, the
 * venue and resource managers confirm, the organizer schedules and publishes, an attendee registers and the
 * organizer sees them. Every role stays signed in and its notification bell is watched for live updates.
 */
const password = process.env.REAL_API_PASSWORD ?? ''

test.skip(!password, 'Set REAL_API_PASSWORD (the demo users of a throwaway database).')

const problems: string[] = []

async function signedIn(browser: Browser, user: string, landing: RegExp): Promise<Page> {
  const context = await browser.newContext()
  const page = await context.newPage()
  page.on('console', (message) => {
    if (message.type() === 'error' && /Content Security Policy|Refused to/i.test(message.text()))
      problems.push(`${user}: ${message.text()}`)
  })
  page.on('pageerror', (error) => problems.push(`${user}: ${error.message}`))
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(landing)
  return page
}

async function unread(page: Page): Promise<number> {
  const label = await page.getByRole('button', { name: /^Notifications/ }).getAttribute('aria-label')
  return Number(/(\d+) unread/.exec(label ?? '')?.[1] ?? 0)
}

/** The bell must rise without a reload: the hub pushed it. */
async function expectLive(page: Page, before: number, who: string) {
  await expect.poll(() => unread(page), { message: `${who} is notified live`, timeout: 45_000 }).toBeGreaterThan(before)
}

const nav = (page: Page, name: string) =>
  page.getByRole('navigation', { name: 'Admin navigation' }).getByRole('link', { name, exact: true })

test('the complete manual path, entirely through the UI', async ({ browser }) => {
  test.setTimeout(300_000)
  const stamp = Date.now().toString(36)
  const title = `Staff flow ${stamp}`
  const date = new Date(Date.now() + (90 + Math.floor(Math.random() * 200)) * 86_400_000).toISOString().slice(0, 10)

  const admin = await signedIn(browser, 'admin', /\/admin$/)
  const organizer = await signedIn(browser, 'organizer', /\/organizer$/)
  const approver = await signedIn(browser, 'approver', /\/admin\/approvals$/)
  const approver2 = await signedIn(browser, 'approver2', /\/admin\/approvals$/)
  const venues = await signedIn(browser, 'venues', /\/admin\/venues$/)
  const resources = await signedIn(browser, 'resources', /\/admin\/resources$/)
  const attendee = await signedIn(browser, 'attendee', /\/app$/)

  await test.step('the administrator requires two approvals for expensive events', async () => {
    await admin.goto('/admin/approvals/policies')
    // A second run finds the policy of the first.
    await expect(admin.getByRole('button', { name: 'Edit' }).first()).toBeVisible()
    if ((await admin.getByText('High value manual events').count()) === 0) {
      await admin.getByRole('button', { name: 'New policy' }).click()
      const dialog = admin.getByRole('dialog')
      await dialog.getByLabel('Name').fill('High value manual events')
      await dialog.getByLabel('Approvals needed').fill('2')
      await dialog.getByLabel('Sort order').fill('10')
      await dialog.getByRole('button', { name: 'Add condition' }).click()
      await dialog.getByLabel('Value 1').fill('1000000')
      await dialog.getByRole('button', { name: 'Save policy' }).click()
      await expect(admin.getByText('Policy saved')).toBeVisible()
    }
  })

  const before = {
    venues: await unread(venues),
    resources: await unread(resources),
    approver: await unread(approver),
    organizer: await unread(organizer),
  }
  const tab = (name: string) =>
    organizer.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name, exact: true }).click()
  const confirmDialog = (name: string) => organizer.getByRole('alertdialog').getByRole('button', { name }).click()
  let eventPath = ''

  await test.step('the organizer creates, books, budgets and submits', async () => {
    await organizer
      .getByRole('navigation', { name: 'Organizer navigation' })
      .getByRole('link', { name: 'New event' })
      .click()
    await organizer.getByLabel('Title').fill(title)
    await organizer.getByLabel('Category').selectOption({ index: 1 })
    await organizer.getByRole('button', { name: 'Next' }).click()
    await organizer.getByLabel('Time zone').selectOption('Asia/Colombo')
    await organizer.getByLabel('Starts').fill(`${date}T10:00`)
    await organizer.getByLabel('Ends').fill(`${date}T14:00`)
    await organizer.getByRole('button', { name: 'Next' }).click()
    await organizer.getByLabel('Expected attendance').fill('100')
    await organizer.getByRole('button', { name: 'Next' }).click()
    await organizer.getByRole('button', { name: 'Create event' }).click()
    await expect(organizer.getByRole('heading', { level: 1, name: title })).toBeVisible()
    eventPath = new URL(organizer.url()).pathname

    await tab('Tickets')
    await organizer.getByLabel('Name').fill('General')
    await organizer.getByLabel('Price').fill('1500')
    await organizer.getByRole('button', { name: 'Add ticket type' }).click()
    await expect(organizer.getByRole('cell', { name: 'General', exact: true })).toBeVisible()

    await tab('Venue')
    await organizer
      .getByRole('listitem')
      .filter({ hasText: 'Negombo Beach Terrace' })
      .getByRole('button', { name: 'Hold venue' })
      .click()
    await confirmDialog('Hold venue')
    await expect(organizer.getByText(/is held for this event/)).toBeVisible()

    await tab('Resources')
    await organizer.getByLabel('Quantity of Wireless microphone kit').fill('1')
    await organizer.getByRole('button', { name: 'Hold selected equipment' }).click()
    await expect(organizer.getByText(/Equipment held/)).toBeVisible()

    await tab('Budget')
    await organizer.getByLabel('Total limit').fill('3000000')
    await organizer.getByRole('button', { name: 'Create budget' }).click()
    await expect(organizer.getByRole('heading', { name: 'Suggested lines' })).toBeVisible()
    for (const box of await organizer.getByRole('checkbox').all()) await box.check()
    await organizer.getByRole('button', { name: 'Accept selected' }).click()
    await expect(organizer.getByText('Suggested lines added.')).toBeVisible()
    await organizer.getByLabel('Category').selectOption('Catering')
    await organizer.getByLabel('Description').fill('Gala dinner')
    await organizer.getByLabel('Unit cost').fill('1200000')
    await organizer.getByRole('button', { name: 'Add line' }).click()
    await expect(organizer.getByRole('cell', { name: 'Gala dinner', exact: true })).toBeVisible()

    await tab('Overview')
    await organizer.getByRole('button', { name: 'Submit for approval' }).click()
    await confirmDialog('Submit for approval')
    await expect(organizer.getByText('Submitted for approval.')).toBeVisible()
  })

  await test.step('venue manager, resource manager and approver are notified live', async () => {
    await expectLive(venues, before.venues, 'the venue manager')
    await expectLive(resources, before.resources, 'the resource manager')
    await expectLive(approver, before.approver, 'the approver')
  })

  const approve = async (page: Page, quorum: string) => {
    await nav(page, 'Overview').click()
    await nav(page, 'Approvals').click()
    await page
      .getByRole('list', { name: 'Approval requests' })
      .getByRole('link', { name: new RegExp(title) })
      .click()
    await page.getByRole('button', { name: 'Approve', exact: true }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Approve' }).click()
    await expect(page.getByText(quorum)).toBeVisible()
  }
  await test.step('two approvers reach the quorum', async () => {
    await approve(approver, '1 of 2 approvals from Event approver')
    await approve(approver2, '2 of 2 approvals from Event approver')
    await expect(approver2.getByText('Request approved')).toBeVisible()
  })

  await test.step('the venue manager confirms the hold', async () => {
    await venues
      .getByRole('navigation', { name: 'Venue screens' })
      .getByRole('link', { name: /calendar/ })
      .click()
    await venues.getByRole('button', { name: `Confirm ${title}` }).click()
    await expect(venues.getByText('Reservation confirmed')).toBeVisible()
  })

  await test.step('the resource manager confirms the allocation and records check-out and return', async () => {
    await resources
      .getByRole('navigation', { name: 'Resource screens' })
      .getByRole('link', { name: 'Allocations' })
      .click()
    await resources.getByLabel('Status').selectOption('Held')
    await resources.getByRole('button', { name: new RegExp(`^Confirm .* for ${title}$`) }).click()
    await expect(resources.getByText('Allocation confirmed')).toBeVisible()
    await resources.getByLabel('Status').selectOption('Confirmed')
    await resources.getByRole('button', { name: new RegExp(`^Movements of .* for ${title}$`) }).click()
    const dialog = resources.getByRole('dialog')
    const history = dialog.getByRole('list', { name: 'Movement history' })
    await dialog.getByLabel('Unit').selectOption({ index: 1 })
    await dialog.getByRole('button', { name: 'Record movement' }).click()
    await expect(history).toContainText('Check out × 1')
    await dialog.getByLabel('Movement', { exact: true }).selectOption('Return')
    await dialog.getByLabel('Unit').selectOption({ index: 1 })
    await dialog.getByRole('button', { name: 'Record movement' }).click()
    await expect(history).toContainText('Return × 1')
    await resources.keyboard.press('Escape')
  })

  await test.step('the organizer is notified, then schedules and publishes', async () => {
    await expectLive(organizer, before.organizer, 'the organizer')
    await organizer.reload()
    await organizer.getByRole('button', { name: 'Schedule' }).click()
    await confirmDialog('Schedule')
    await expect(organizer.getByText('Event scheduled.')).toBeVisible()
    await organizer.getByRole('button', { name: 'Publish' }).click()
    await confirmDialog('Publish')
    await expect(organizer.getByText('Event published.')).toBeVisible()
  })

  await test.step('an attendee registers and the organizer sees them', async () => {
    await attendee.goto(`/events/staff-flow-${stamp}`)
    await attendee
      .getByRole('listitem')
      .filter({ hasText: 'General' })
      .getByRole('button', { name: 'Register' })
      .click()
    await expect(attendee.getByRole('link', { name: 'Go to my tickets' })).toBeVisible()
    await organizer.goto(`${eventPath}/attendees`)
    await expect(organizer.getByRole('cell', { name: /Amaya/ })).toBeVisible()
  })

  await test.step('the administrator cancels and the attendee is notified live', async () => {
    await attendee.goto('/app')
    await expect(attendee.getByRole('button', { name: /^Notifications/ })).toBeVisible()
    const count = await unread(attendee)
    await admin.goto(eventPath.replace('/organizer/', '/admin/'))
    await admin.getByRole('button', { name: 'Cancel event' }).click()
    await admin.getByRole('dialog').getByLabel('Reason (optional)').fill('End of the real-API check')
    await admin.getByRole('dialog').getByRole('button', { name: 'Cancel event' }).click()
    await expect(admin.getByText(/Event cancelled/)).toBeVisible()
    await expectLive(attendee, count, 'the attendee')
  })

  expect(problems).toEqual([])
})

/**
 * A staff account is created without a password; the person confirms the e-mail and then chooses one with "Forgot
 * password". Development "sends" the links by logging them, so this reads them from the API's log.
 */
const apiLog = process.env.REAL_API_LOG ?? ''

test('a new staff user can set a password and sign in', async ({ browser, page }) => {
  test.skip(!apiLog, 'Set REAL_API_LOG to the file the development API logs to.')
  const email = `staff-${Date.now().toString(36)}@eventflow.test`
  const chosen = `Chosen-${Date.now().toString(36)}-Pass-7`
  const linkFor = async (kind: string) => {
    let link = ''
    await expect
      .poll(() => {
        const line = readFileSync(apiLog, 'utf8')
          .split('\n')
          .findLast((l) => l.includes(`(${kind}) to`) && l.includes(email))
        link = /https?:\/\/\S+/.exec(line?.slice(line.indexOf(email) + email.length) ?? '')?.[0] ?? ''
        return link
      })
      .not.toBe('')
    return link.replace(/["\s]+$/, '')
  }

  const admin = await signedIn(browser, 'admin', /\/admin$/)
  await admin.goto('/admin/users')
  await admin.getByRole('button', { name: 'Create staff user' }).click()
  const dialog = admin.getByRole('dialog')
  await dialog.getByLabel('First name').fill('Kamala')
  await dialog.getByLabel('Last name').fill('Silva')
  await dialog.getByLabel('E-mail').fill(email)
  await dialog.getByLabel('Venue manager').check()
  await dialog.getByRole('button', { name: 'Create and send e-mail' }).click()
  await expect(admin.getByText(`Invitation sent to ${email}`)).toBeVisible()

  await page.goto(await linkFor('e-mail confirmation'))
  await expect(page.getByText('Your e-mail address is confirmed.')).toBeVisible()
  await page.getByRole('link', { name: 'Forgot password' }).click()
  await page.getByLabel('E-mail').fill(email)
  await page.getByRole('button', { name: /reset link/i }).click()

  await page.goto(await linkFor('password reset'))
  await page.getByLabel('New password', { exact: true }).fill(chosen)
  await page.getByLabel(/Confirm/).fill(chosen)
  await page.getByRole('button', { name: /password/i }).click()
  await expect(page.getByRole('link', { name: /sign in/i })).toBeVisible()

  await page.goto('/login')
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Password').fill(chosen)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/admin\/venues$/)
})
