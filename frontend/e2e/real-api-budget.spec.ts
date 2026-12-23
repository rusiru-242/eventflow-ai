import { expect, test, type APIRequestContext, type Browser, type Page } from '@playwright/test'
import { apiUrl, password, signIn, token } from './real-api-helpers.js'

/**
 * Phase 17, across the real web app, API and AI service (playwright.real-api.config.ts). Nothing is mocked; the model is the
 * AI service's Fake one (no Google call). Needs a throwaway database with the demo seed.
 *
 *   main:     the guided path: planning -> accept -> venue and equipment side by side -> holds -> a failing budget rule ->
 *             budget check with AI -> Apply fix -> the rule passes -> submit -> the approvers see the AI panel and approve ->
 *             venue and resource managers confirm -> the organizer schedules and publishes -> the admin workflow view.
 *   quota:    the per-event daily cap: the next AI run is refused with "AI quota reached, try later".
 *   fallback: REAL_BUDGET_PART=fallback with the AI service stopped: the check, its fixes and Apply fix still work, a refused
 *             stage is reported on its own, and cancel-all touches no booking.
 */
const part = process.env.REAL_BUDGET_PART ?? 'main'
const shots = '../docs/screenshots/phase-17'

test.skip(!password, 'Set REAL_API_PASSWORD.')

const day = () => new Date(Date.now() + (240 + Math.floor(Math.random() * 100)) * 86_400_000).toISOString().slice(0, 10)
const sections = (page: Page) => page.getByRole('navigation', { name: 'Event sections' })
const tab = (page: Page, name: string) => sections(page).getByRole('link', { name, exact: true }).click()

async function createEvent(page: Page, title: string, date: string): Promise<string> {
  await page.getByRole('navigation', { name: 'Organizer navigation' }).getByRole('link', { name: 'New event' }).click()
  await page.getByLabel('Title').fill(title)
  await page.getByLabel('Category').selectOption({ index: 1 })
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Time zone').selectOption('Asia/Colombo')
  await page.getByLabel('Starts').fill(`${date}T10:00`)
  await page.getByLabel('Ends').fill(`${date}T14:00`)
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Expected attendance').fill('100')
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('button', { name: 'Create event' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  return /\/events\/([0-9a-f-]{36})/.exec(page.url())?.[1] ?? ''
}

async function auth(request: APIRequestContext, user = 'organizer') {
  return { Authorization: `Bearer ${await token(request, user)}` }
}

async function addBudget(request: APIRequestContext, eventId: string, limit = '2000000.00') {
  const created = await request.post(`${apiUrl}/api/v1/events/${eventId}/budget`, {
    headers: await auth(request),
    data: { totalLimit: limit },
  })
  expect(created.status()).toBe(201)
}

async function addTicketType(request: APIRequestContext, eventId: string) {
  const created = await request.post(`${apiUrl}/api/v1/events/${eventId}/ticket-types`, {
    headers: await auth(request),
    data: { name: 'General', price: '1500.00', currency: 'LKR', capacity: 100 },
  })
  expect(created.ok(), await created.text()).toBe(true)
}

/** Sets the budget's limit to `limit` (the API needs the budget's current ETag). */
async function setLimit(request: APIRequestContext, eventId: string, limit: string) {
  const headers = await auth(request)
  const current = await request.get(`${apiUrl}/api/v1/events/${eventId}/budget`, { headers })
  const etag = current.headers().etag
  const put = await request.put(`${apiUrl}/api/v1/events/${eventId}/budget`, {
    headers: { ...headers, 'If-Match': etag },
    data: { totalLimit: limit },
  })
  expect(put.ok(), await put.text()).toBe(true)
}

interface Check {
  rules: { ruleCode: string; passed: boolean }[]
  fixes: { fix: { id: string; effect: { totalAfter: string } } }[]
  total: string
  ai: { state: string }
}

async function ruleCheck(request: APIRequestContext, eventId: string): Promise<Check> {
  const response = await request.get(`${apiUrl}/api/v1/events/${eventId}/budget-check/?source=rules`, {
    headers: await auth(request),
  })
  expect(response.status()).toBe(200)
  return (await response.json()) as Check
}

/** Makes the budget fail its total rule by a margin the best candidate fix can close. */
async function makeFixable(request: APIRequestContext, eventId: string) {
  const first = await ruleCheck(request, eventId)
  // A line the organizer wrote (no booking behind it): big enough that trimming it is a meaningful fix.
  const added = await request.post(`${apiUrl}/api/v1/events/${eventId}/budget/items`, {
    headers: await auth(request),
    data: { category: 'Marketing', description: 'Launch banners', quantity: 20, unitCost: '10000.00' },
  })
  expect(added.status()).toBe(201)
  const withLine = await ruleCheck(request, eventId)
  await setLimit(request, eventId, (Number(withLine.total) - 1000).toFixed(2))
  const check = await ruleCheck(request, eventId)
  const fix = check.fixes.find((f) => f.fix.id.startsWith('reduce_quantity:'))
  expect(fix, 'a candidate fix exists').toBeTruthy()
  await setLimit(request, eventId, Number(fix?.fix.effect.totalAfter).toFixed(2))
  const failing = await ruleCheck(request, eventId)
  expect(failing.rules.find((r) => r.ruleCode === 'TOTAL_WITHIN_LIMIT')?.passed).toBe(false)
  expect(first.rules.length).toBeGreaterThan(0)
}

/**
 * Waits (as strictly as a plain expect would) for the "AI-assisted" label. When it does not come, the failure says what the
 * server answers for the same list and what alerts the page shows: a run that is still queued, one that failed or was rejected
 * and one the page never refetched look the same in a bare timeout.
 */
async function expectAiAssisted(page: Page, request: APIRequestContext, eventId: string, path: string) {
  try {
    await expect(page.getByText('AI-assisted — review before acting')).toBeVisible({ timeout: 120_000 })
  } catch (error) {
    const headers = await auth(request)
    const server = await request
      .get(`${apiUrl}/api/v1/events/${eventId}/${path}`, { headers })
      .then(async (r) => {
        const body = (await r.json().catch(() => null)) as { provenance?: string; ai?: unknown } | null
        return JSON.stringify({ status: r.status(), provenance: body?.provenance, ai: body?.ai })
      })
      .catch((e: unknown) => `request failed: ${String(e)}`)
    const alerts = await page
      .getByRole('alert')
      .allInnerTexts()
      .catch(() => [])
    throw new Error(`No AI-assisted label. Server (${path}): ${server}. Page alerts: ${JSON.stringify(alerts)}`, {
      cause: error,
    })
  }
}

async function staff(browser: Browser, user: string, landing: RegExp) {
  const page = await browser.newPage({ viewport: { width: 1280, height: 900 } })
  await signIn(page, user, landing)
  return page
}

test.describe('guided AI setup and budget check', () => {
  test.use({ viewport: { width: 1280, height: 1000 } })

  test('the whole guided path, every human step done by a person', async ({ page, request, browser }) => {
    test.skip(part !== 'main')
    test.setTimeout(540_000)
    const stamp = Date.now().toString(36)
    const title = `Guided setup ${stamp}`
    await signIn(page, 'organizer', /\/organizer$/)
    const eventId = await createEvent(page, title, day())
    await addBudget(request, eventId)
    await addTicketType(request, eventId)

    await tab(page, 'AI setup')
    await expect(page.getByRole('heading', { level: 2, name: 'AI-assisted setup' })).toBeVisible()
    await expect(page.getByRole('list', { name: 'AI stages' }).getByRole('listitem')).toHaveCount(4)
    await expect(page.getByText(/Suggested next step/)).toBeVisible()
    await page.screenshot({ path: `${shots}/guided-setup-start.png`, fullPage: true })

    // 1. planning, accepted by the person
    await page.getByRole('link', { name: '1. Ask for a plan' }).click()
    await page.getByLabel('Objectives').fill('Bring our partners together to launch the new product line.')
    await page.getByRole('button', { name: 'Save planning request' }).click()
    await expect(page.getByRole('link', { name: 'Read the proposal' })).toBeVisible({ timeout: 90_000 })
    await page.getByRole('link', { name: 'Read the proposal' }).click()
    await page.getByRole('button', { name: 'Accept suggestion' }).click()
    await page.getByRole('button', { name: 'Accept', exact: true }).click()
    await expect(page.getByText(/Accepted\. Applied: budget outline/)).toBeVisible()

    // 2. venue shortlist and equipment list, side by side
    await tab(page, 'AI setup')
    await page.getByRole('button', { name: /Find venue and equipment together/ }).click()
    const stages = page.getByRole('list', { name: 'AI stages' })
    // The plan lists no equipment, so the equipment stage is refused on its own; the venue stage runs.
    await expect(page.getByText(/Equipment list was not started/)).toBeVisible({ timeout: 30_000 })
    await expect(stages.getByRole('listitem').nth(1)).toContainText(/Waiting to start|Running|Ready to review/)
    await expect(stages.getByRole('listitem').nth(2)).toContainText('Not started')
    await page.screenshot({ path: `${shots}/guided-setup-partial-refusal.png`, fullPage: true })
    await expect(stages.getByRole('listitem').nth(1)).toContainText('Ready to review', { timeout: 120_000 })
    await expect(stages.getByRole('listitem').nth(1)).toContainText('AI-assisted')
    await page.screenshot({ path: `${shots}/guided-setup-timeline.png`, fullPage: true })

    // 3. the person holds the venue and requests the equipment
    await tab(page, 'Find venue')
    await expect(page.getByText('AI-assisted — review before acting')).toBeVisible({ timeout: 30_000 })
    const first = page.getByRole('list', { name: 'Venue shortlist' }).getByRole('listitem').first()
    const venueName = (await first.locator('span.font-medium').first().innerText()).replace(/^\d+\.\s*/, '')
    await first.getByRole('button', { name: 'Place hold' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Place hold' }).click()
    await expect(page.getByText(`${venueName} is held for this event.`)).toBeVisible()

    await tab(page, 'Find equipment')
    await page.getByLabel('Extra needs').fill('Wireless microphone kit:2, Round table:5')
    await page.getByRole('button', { name: 'Build list' }).click()
    await expect(page.getByRole('list', { name: 'Equipment lines' })).toBeVisible()
    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expectAiAssisted(page, request, eventId, 'resource-proposal/?source=latest')
    await tab(page, 'AI setup')
    await page.screenshot({ path: `${shots}/guided-setup-after-equipment.png`, fullPage: true })
    await tab(page, 'Find equipment')
    await page.getByRole('button', { name: 'Request all', exact: true }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Request all', exact: true }).click()
    await expect(page.getByText(/Held:/).first()).toBeVisible({ timeout: 30_000 })

    // 4. a failing budget rule, then the budget check
    await makeFixable(request, eventId)
    await tab(page, 'Budget check')
    await expect(page.getByText('Not met — blocks submission')).toBeVisible()
    await expect(page.getByText('Standard explanation').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/budget-check-rule-based.png`, fullPage: true })
    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText('AI-assisted — review before acting')).toBeVisible({ timeout: 120_000 })
    await expect(page.getByText('AI explanation').first()).toBeVisible()
    await expect(page.getByText('Ordered by AI').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/budget-check-ai-assisted.png`, fullPage: true })

    const fix = page.getByRole('list', { name: 'Suggested fixes' }).getByRole('listitem').first()
    await fix.getByRole('button', { name: 'Apply fix' }).click()
    await expect(page.getByRole('alertdialog').getByText(/total goes from/)).toBeVisible()
    await page.screenshot({ path: `${shots}/budget-check-apply-confirm.png` })
    await page.getByRole('alertdialog').getByRole('button', { name: 'Apply fix' }).click()
    await expect(page.getByText('Fix applied')).toBeVisible()
    await expect(page.getByText('Not met — blocks submission')).toHaveCount(0)
    await page.screenshot({ path: `${shots}/budget-check-after-fix.png`, fullPage: true })
    const after = await ruleCheck(request, eventId)
    expect(after.rules.find((r) => r.ruleCode === 'TOTAL_WITHIN_LIMIT')?.passed, 'the engine says it passes').toBe(true)

    // 5. submit; the approvers see the AI panel; the managers confirm; the organizer schedules and publishes
    await tab(page, 'Overview')
    await page.getByRole('button', { name: 'Submit for approval' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Submit for approval' }).click()
    await expect(page.getByText('Submitted for approval.')).toBeVisible()

    const approve = async (user: string) => {
      const approver = await staff(browser, user, /\/admin\/approvals$/)
      await approver
        .getByRole('list', { name: 'Approval requests' })
        .getByRole('link', { name: new RegExp(title) })
        .click()
      await expect(approver.getByRole('heading', { level: 2, name: 'AI assistance' })).toBeVisible()
      const runs = approver.getByRole('list', { name: 'AI runs' })
      await expect(runs).toContainText('Budget check')
      await expect(approver.getByText(/The organizer applied a budget fix/)).toBeVisible()
      await expect(approver.getByText(/only compliance verdict/)).toBeVisible()
      return approver
    }
    const approver = await approve('approver')
    await approver.screenshot({ path: `${shots}/approver-ai-assistance.png`, fullPage: true })
    await approver.getByRole('button', { name: 'Approve', exact: true }).click()
    await approver.getByRole('dialog').getByRole('button', { name: 'Approve' }).click()
    const done = approver.getByText('Request approved')
    if (
      !(await done
        .waitFor({ timeout: 8_000 })
        .then(() => true)
        .catch(() => false))
    ) {
      const second = await approve('approver2')
      await second.getByRole('button', { name: 'Approve', exact: true }).click()
      await second.getByRole('dialog').getByRole('button', { name: 'Approve' }).click()
      await expect(second.getByText('Request approved')).toBeVisible()
    }

    const venues = await staff(browser, 'venues', /\/admin\/venues$/)
    await venues.goto('/admin/venues/reservations')
    await venues.getByRole('button', { name: `Confirm ${title}` }).click()
    await expect(venues.getByText('Reservation confirmed')).toBeVisible()
    const resources = await staff(browser, 'resources', /\/admin\/resources$/)
    await resources.goto('/admin/resources/allocations')
    await resources.getByLabel('Status').selectOption('Held')
    const confirmButtons = resources.getByRole('button', { name: new RegExp(`^Confirm .* for ${title}$`) })
    await expect(confirmButtons.first()).toBeVisible({ timeout: 30_000 })
    const holds = await confirmButtons.count()
    for (let left = holds; left > 0; left--) {
      await confirmButtons.first().click({ timeout: 15_000 })
      await expect(confirmButtons).toHaveCount(left - 1, { timeout: 15_000 })
    }

    await page.reload()
    await page.getByRole('button', { name: 'Schedule' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Schedule' }).click()
    await expect(page.getByText('Event scheduled.')).toBeVisible()
    await page.getByRole('button', { name: 'Publish' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Publish' }).click()
    await expect(page.getByText('Event published.')).toBeVisible()

    // 6. the administrator's monitor shows the event's runs side by side
    const admin = await staff(browser, 'admin', /\/admin$/)
    await admin.goto(`/admin/ai-workflows`)
    await admin
      .getByRole('link', { name: new RegExp(title) })
      .first()
      .click()
    await expect(admin.getByRole('heading', { level: 2, name: 'Workflow of this event' })).toBeVisible()
    await expect(admin.getByRole('list', { name: 'Workflow runs' })).toContainText('Budget check')
    await admin.screenshot({ path: `${shots}/admin-workflow-view.png`, fullPage: true })
  })

  test('the per-event AI cap refuses the next run with a plain message', async ({ page, request }) => {
    test.skip(part !== 'main')
    test.setTimeout(240_000)
    await signIn(page, 'organizer', /\/organizer$/)
    const eventId = await createEvent(page, `Quota ${Date.now().toString(36)}`, day())
    await addBudget(request, eventId)
    await makeFixable(request, eventId)
    const headers = await auth(request)
    for (let i = 0; i < 12; i++) {
      const queued = await request.post(`${apiUrl}/api/v1/events/${eventId}/budget-check/runs`, { headers, data: {} })
      expect(queued.status(), await queued.text()).toBe(202)
      const { runId } = (await queued.json()) as { runId: string }
      const cancelled = await request.post(`${apiUrl}/api/v1/ai/runs/${runId}/cancel`, { headers, data: {} })
      expect(cancelled.ok()).toBe(true)
    }
    await tab(page, 'AI setup')
    await expect(page.getByTestId('ai-quota')).toContainText('12 of 12')
    await expect(page.getByTestId('ai-quota')).toContainText('AI quota reached, try later.')
    await tab(page, 'Budget check')
    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText('AI quota reached, try later.').first()).toBeVisible()
    await expect(page.getByText('Not met — blocks submission')).toBeVisible()
    await page.screenshot({ path: `${shots}/ai-quota-reached.png`, fullPage: true })
  })

  test('without the AI service the check and its fixes still work and a failed stage stays on its own', async ({
    page,
    request,
  }) => {
    test.skip(part !== 'fallback')
    test.setTimeout(240_000)
    await signIn(page, 'organizer', /\/organizer$/)
    const eventId = await createEvent(page, `Fallback ${Date.now().toString(36)}`, day())
    await addBudget(request, eventId)
    await addTicketType(request, eventId)
    await tab(page, 'AI setup')
    await page.getByRole('button', { name: /Find venue and equipment together/ }).click()
    const stages = page.getByRole('list', { name: 'AI stages' })
    await expect(stages.getByRole('listitem').nth(1)).toContainText(/Waiting to start|Running|Did not finish/)
    await page.screenshot({ path: `${shots}/guided-setup-partial-failure.png`, fullPage: true })
    await expect(page.getByRole('button', { name: 'Cancel all AI runs' })).toBeVisible()
    await page.getByRole('button', { name: 'Cancel all AI runs' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Cancel AI runs' }).click()
    await expect(page.getByText(/AI run\(s\) cancelled\. Nothing you held or changed was touched\./)).toBeVisible()
    await page.screenshot({ path: `${shots}/guided-setup-cancelled.png`, fullPage: true })

    await makeFixable(request, eventId)

    await tab(page, 'Budget check')
    await expect(page.getByText('Rule-based', { exact: true }).first()).toBeVisible()
    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText(/The AI run did not finish/)).toBeVisible({ timeout: 150_000 })
    await expect(page.getByText('Standard explanation').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/budget-check-ai-failed-fallback.png`, fullPage: true })

    // The manual path still works: apply the fix and the rule passes.
    await tab(page, 'Budget check')
    await page
      .getByRole('list', { name: 'Suggested fixes' })
      .getByRole('listitem')
      .first()
      .getByRole('button', { name: 'Apply fix' })
      .click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Apply fix' }).click()
    await expect(page.getByText('Fix applied')).toBeVisible()
    expect((await ruleCheck(request, eventId)).rules.find((r) => r.ruleCode === 'TOTAL_WITHIN_LIMIT')?.passed).toBe(
      true,
    )
  })
})
