import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

/**
 * Phase 16, across the real web app, API and AI service (playwright.real-api.config.ts). Nothing is mocked; the model is
 * the AI service's Fake one (no Google call). Needs a throwaway database with the demo seed (it holds the demo events'
 * equipment demand) and the AI service running. REAL_API_PASSWORD is the demo users' password, REAL_API_URL the API.
 *
 *   main:     organizer saves a planning request -> Find equipment: rule-based list with shortages -> Improve with AI ->
 *             a second event takes the last units while the page is open -> Request all: some lines held, one short ->
 *             the resource manager confirms through the allocations screen -> the admin monitor shows both kinds.
 *   fallback: REAL_RESOURCE_PART=fallback with the AI service stopped: a venue run and a resource run are active at the
 *             same time, the resource run fails and the rule-based list stays.
 */
const password = process.env.REAL_API_PASSWORD ?? ''
const apiUrl = process.env.REAL_API_URL ?? 'http://localhost:5090'
const part = process.env.REAL_RESOURCE_PART ?? 'main'
const shots = '../docs/screenshots/phase-16'

test.skip(!password, 'Set REAL_API_PASSWORD.')

async function signIn(page: Page, user: string, landing: RegExp) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(landing)
}

// Logins are rate-limited (a handful a minute), so each user signs in through the API once per process.
const tokens = new Map<string, string>()
async function token(request: APIRequestContext, user: string): Promise<string> {
  const known = tokens.get(user)
  if (known) return known
  const login = await request.post(`${apiUrl}/api/v1/auth/login`, {
    data: { email: `${user}@eventflow.test`, password },
  })
  const value = ((await login.json()) as { accessToken: string }).accessToken
  tokens.set(user, value)
  return value
}

/** The demo Music Evening is 14 days out, 10:00-15:00 Colombo: an event on that day sees its equipment in use. */
const demoDay = () => new Date(Date.now() + 14 * 86_400_000).toISOString().slice(0, 10)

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

async function addBudget(request: APIRequestContext, eventId: string) {
  const created = await request.post(`${apiUrl}/api/v1/events/${eventId}/budget`, {
    headers: { Authorization: `Bearer ${await token(request, 'organizer')}` },
    data: { totalLimit: '2000000.00' },
  })
  expect(created.status()).toBe(201)
}

async function savePlanningRequest(page: Page, objectives: string) {
  await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'AI planning' }).click()
  await page.getByLabel('Objectives').fill(objectives)
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('A planning run is queued.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Read the proposal' })).toBeVisible({ timeout: 90_000 })
}

async function openFindEquipment(page: Page) {
  await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'Find equipment' }).click()
}

test.describe('equipment list', () => {
  test.use({ viewport: { width: 1280, height: 1000 } })

  test('rule-based, AI-assisted, per-line holds with a lost race, then the resource manager confirms', async ({
    page,
    request,
    browser,
  }) => {
    test.skip(part !== 'main')
    test.setTimeout(300_000)
    const date = demoDay()
    const stamp = String(Date.now()).slice(-6)
    const title = `Equipment hunt ${stamp}`
    await signIn(page, 'organizer', /\/organizer$/)
    const eventId = await createEvent(page, title, date)
    await addBudget(request, eventId)
    await savePlanningRequest(page, 'Host a conference with a stage, sound and projection for our partners.')

    await openFindEquipment(page)
    await page
      .getByLabel('Extra needs')
      .fill('Wireless microphone kit:2, Roll-up banner:2, Round table:5, Banquet chair:350')
    await page.getByRole('button', { name: 'Build list' }).click()
    await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Equipment lines' })).toBeVisible()
    await expect(page.getByText(/unit\(s\) short/)).toBeVisible()
    await page.screenshot({ path: `${shots}/find-equipment-rule-based.png`, fullPage: true })

    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText('AI-assisted — review before acting')).toBeVisible({ timeout: 90_000 })
    await page.screenshot({ path: `${shots}/find-equipment-ai-assisted.png`, fullPage: true })
    await expect(page.getByText(/unit\(s\) short/)).toBeVisible()
    await page.screenshot({ path: `${shots}/find-equipment-shortage.png` })

    // While this page is open, another event of the same organizer takes the last roll-up banners.
    const organizer = await token(request, 'organizer')
    const ev = (await (
      await request.get(`${apiUrl}/api/v1/events/${eventId}`, { headers: { Authorization: `Bearer ${organizer}` } })
    ).json()) as { startsAt: string; endsAt: string; category: { id: string } }
    const rival = await request.post(`${apiUrl}/api/v1/events`, {
      headers: { Authorization: `Bearer ${organizer}` },
      data: {
        title: `Equipment rival ${stamp}`,
        description: 'Race',
        categoryId: ev.category.id,
        timeZone: 'Asia/Colombo',
        expectedAttendance: 100,
        visibility: 'Public',
        startsAt: ev.startsAt,
        endsAt: ev.endsAt,
      },
    })
    expect(rival.status()).toBe(201)
    const rivalId = ((await rival.json()) as { id: string }).id
    const catalog = await request.get(`${apiUrl}/api/v1/equipment?pageSize=100`, {
      headers: { Authorization: `Bearer ${organizer}` },
    })
    const banner = ((await catalog.json()) as { items: { id: string; sku: string }[] }).items.find(
      (e) => e.sku === 'demo-sig-rollup-banner',
    )
    expect(banner).toBeTruthy()
    const taken = await request.post(`${apiUrl}/api/v1/events/${rivalId}/allocations`, {
      headers: { Authorization: `Bearer ${organizer}`, 'Idempotency-Key': crypto.randomUUID() },
      data: { items: [{ equipmentId: banner?.id, quantity: 2 }], from: ev.startsAt, to: ev.endsAt },
    })
    expect(taken.status()).toBe(201)

    await page.getByRole('button', { name: 'Request all', exact: true }).click()
    await page
      .getByRole('alertdialog')
      .getByRole('button', { name: 'Request all', exact: true })
      .click()
    await expect(page.getByText(/Held:/).first()).toBeVisible({ timeout: 30_000 })
    await expect(page.getByText(/Not held: not enough is free any more/).first()).toBeVisible()
    await page.screenshot({ path: `${shots}/find-equipment-line-outcomes.png`, fullPage: true })

    // The resource manager confirms one of the holds through the allocations screen.
    const manager = await browser.newPage({ viewport: { width: 1280, height: 900 } })
    await signIn(manager, 'resources', /\/admin\/resources$/)
    await manager.goto('/admin/resources/allocations')
    const row = manager.getByRole('listitem').filter({ hasText: title }).first()
    await expect(row).toBeVisible({ timeout: 30_000 })
    await manager.screenshot({ path: `${shots}/resource-manager-holds.png`, fullPage: true })
    await row.getByRole('button', { name: /^Confirm/ }).click()
    await expect(manager.getByText('Allocation confirmed')).toBeVisible()
    await manager.screenshot({ path: `${shots}/resource-manager-confirmed.png`, fullPage: true })
    await manager.close()

    // The admin monitor lists the planning and the equipment runs, each with its kind.
    const admin = await browser.newPage({ viewport: { width: 1280, height: 900 } })
    await signIn(admin, 'admin', /\/admin$/)
    await admin.goto('/admin/ai-workflows')
    await expect(admin.getByText(/Equipment search · /).first()).toBeVisible({ timeout: 30_000 })
    await admin.screenshot({ path: `${shots}/admin-monitor-kinds.png`, fullPage: true })
    await admin.close()
  })

  test('with the AI service down a venue run and a resource run are active together and the rule-based list stays', async ({
    page,
    request,
  }) => {
    test.skip(part !== 'fallback')
    test.setTimeout(300_000)
    const date = new Date(Date.now() + (330 + Math.floor(Math.random() * 30)) * 86_400_000).toISOString().slice(0, 10)
    const stamp = String(Date.now()).slice(-6)
    await signIn(page, 'organizer', /\/organizer$/)
    const eventId = await createEvent(page, `Equipment fallback ${stamp}`, date)
    const organizer = await token(request, 'organizer')
    const headers = { Authorization: `Bearer ${organizer}` }

    const venue = await request.post(`${apiUrl}/api/v1/events/${eventId}/venue-shortlist/runs`, { headers, data: {} })
    expect(venue.status()).toBe(202)
    const resource = await request.post(`${apiUrl}/api/v1/events/${eventId}/resource-proposal/runs`, {
      headers,
      data: { needs: [{ category: 'Banquet chair', quantity: 100 }] },
    })
    expect(resource.status()).toBe(202)
    const runs = (await (await request.get(`${apiUrl}/api/v1/ai/runs?eventId=${eventId}`, { headers })).json()) as {
      items: { kind: string; status: string }[]
    }
    const active = runs.items.filter((r) => r.status === 'Queued' || r.status === 'Running').map((r) => r.kind)
    expect(active.sort()).toEqual(['resource_search', 'venue_search'])
    const again = await request.post(`${apiUrl}/api/v1/events/${eventId}/resource-proposal/runs`, {
      headers,
      data: { needs: [{ category: 'Banquet chair', quantity: 100 }] },
    })
    expect(again.status()).toBe(409)

    await openFindEquipment(page)
    await expect(page.getByText(/The AI run did not finish/)).toBeVisible({ timeout: 250_000 })
    await page.getByLabel('Extra needs').fill('Banquet chair:350')
    await page.getByRole('button', { name: 'Build list' }).click()
    await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Equipment lines' }).getByRole('listitem').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/find-equipment-ai-failed.png`, fullPage: true })
  })
})
