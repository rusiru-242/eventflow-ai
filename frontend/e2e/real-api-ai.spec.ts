import { expect, test, type Browser, type Page } from '@playwright/test'

/**
 * The AI planning path across the real web app, API and AI service (playwright.real-api.config.ts). Nothing is
 * mocked; the model is the service's Fake one. The three tests run one at a time, because the person running them
 * stops and starts the AI service in between:
 *
 *   1. AI service stopped:  --grep "service is down"   the run is retried, then fails
 *   2. AI service running:  --grep "retry"             Retry finishes it; organizer and approver are told live
 *   3. AI service stopped:  --grep "cancel"            a queued run is cancelled
 *
 * REAL_API_PASSWORD is the demo users' password of a throwaway database; REAL_AI_STAMP names the event and must be
 * the same for all three.
 */
const password = process.env.REAL_API_PASSWORD ?? ''
const stamp = process.env.REAL_AI_STAMP ?? ''
const title = `AI flow ${stamp}`
const shots = '../docs/screenshots/phase-13'

test.skip(!password || !stamp, 'Set REAL_API_PASSWORD and REAL_AI_STAMP.')

async function signedIn(browser: Browser, user: string, landing: RegExp): Promise<Page> {
  const context = await browser.newContext()
  const page = await context.newPage()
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

/** Opens the planning tab of the test's event, the way an organizer finds it. */
async function openPlanning(page: Page) {
  await page.getByRole('navigation', { name: 'Organizer navigation' }).getByRole('link', { name: 'My events' }).click()
  await page.getByRole('link', { name: title }).first().click()
  await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'AI planning' }).click()
}

async function savePlanningRequest(page: Page, objectives: string) {
  await page.getByLabel('Objectives').fill(objectives)
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('A planning run is queued.')).toBeVisible()
}

test('a run fails with a reason while the AI service is down', async ({ browser }) => {
  test.setTimeout(400_000)
  const organizer = await signedIn(browser, 'organizer', /\/organizer$/)
  const date = new Date(Date.now() + (100 + Math.floor(Math.random() * 200)) * 86_400_000).toISOString().slice(0, 10)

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

  await organizer.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'AI planning' }).click()
  await savePlanningRequest(organizer, 'Bring our partners together to launch the new product line.')
  await expect(organizer.getByRole('button', { name: 'Cancel run' })).toBeVisible()

  // The API tries five times with a growing delay before it gives up.
  await expect(organizer.getByRole('button', { name: 'Retry' })).toBeVisible({ timeout: 300_000 })
  await expect(organizer.getByRole('alert')).toBeVisible()
  await organizer.screenshot({ path: `${shots}/organizer-run-failed.png`, fullPage: true })
})

test('retry finishes the run, and the organizer and approver are notified live', async ({ browser }) => {
  test.setTimeout(180_000)
  const organizer = await signedIn(browser, 'organizer', /\/organizer$/)
  const approver = await signedIn(browser, 'approver', /\/admin\/approvals$/)
  await openPlanning(organizer)
  const before = { organizer: await unread(organizer), approver: await unread(approver) }

  await organizer.getByRole('button', { name: 'Retry' }).click()
  await expect(organizer.getByRole('link', { name: 'Read the demo proposal' })).toBeVisible({ timeout: 60_000 })
  await expect(organizer.getByText('Demo output: no real AI model is used yet')).toBeVisible()
  for (const [page, was] of [
    [organizer, before.organizer],
    [approver, before.approver],
  ] as const) {
    await expect.poll(() => unread(page), { timeout: 45_000 }).toBeGreaterThan(was)
  }
  // The live toast's own button follows the notification's link.
  await approver.getByRole('button', { name: 'Open', exact: true }).click()
  await expect(approver).toHaveURL(/\/admin\/ai-workflows\/[0-9a-f-]+$/)
  await expect(approver.getByRole('heading', { name: 'Proposal, version 1 (demo)' })).toBeVisible()
  await approver.screenshot({ path: `${shots}/approver-proposal.png`, fullPage: true })

  await organizer.screenshot({ path: `${shots}/organizer-run-finished.png`, fullPage: true })

  await organizer.getByRole('link', { name: 'Read the demo proposal' }).click()
  await expect(organizer.getByRole('heading', { name: 'Proposal, version 1 (demo)' })).toBeVisible()
  await expect(organizer.getByRole('button', { name: /approve|execute/i })).toHaveCount(0)
  await organizer.screenshot({ path: `${shots}/organizer-proposal.png`, fullPage: true })

  const admin = await signedIn(browser, 'admin', /\/admin$/)
  await admin
    .getByRole('navigation', { name: 'Admin navigation' })
    .getByRole('link', { name: 'AI workflows', exact: true })
    .click()
  await expect(admin.getByRole('link', { name: title })).toBeVisible()
  await admin.screenshot({ path: `${shots}/admin-ai-workflows.png`, fullPage: true })
  await admin.getByRole('link', { name: title }).click()
  await expect(admin.getByRole('heading', { name: 'Planning run' })).toBeVisible()
  await admin.screenshot({ path: `${shots}/admin-ai-run.png`, fullPage: true })
})

test('a queued run can be cancelled', async ({ browser }) => {
  test.setTimeout(120_000)
  const organizer = await signedIn(browser, 'organizer', /\/organizer$/)
  await openPlanning(organizer)
  await savePlanningRequest(organizer, 'The same event, with a longer networking break after the launch.')

  await organizer.getByRole('button', { name: 'Cancel run' }).click()
  await expect(organizer.getByText('Run cancelled.')).toBeVisible()
  await expect(organizer.getByText('Cancelled', { exact: true })).toBeVisible()
  await expect(organizer.getByRole('button', { name: 'Cancel run' })).toHaveCount(0)
  await organizer.screenshot({ path: `${shots}/organizer-run-cancelled.png`, fullPage: true })
})
