import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

/**
 * Phase 15, across the real web app, API and AI service (playwright.real-api.config.ts). Nothing is mocked; the model
 * is the AI service's Fake one (no Google call). Needs a throwaway database with the demo seed and the AI service
 * running. REAL_API_PASSWORD is the demo users' password, REAL_API_URL the API (default http://localhost:5090).
 *
 *   main:     organizer finds venues (rule-based) -> Improve with AI (AI-assisted) -> Place hold -> the venue manager sees
 *             the hold and confirms it; a second event racing for the same venue gets a clean conflict.
 *   fallback: REAL_VENUE_PART=fallback with the AI service stopped: the run fails and the rule-based list stays.
 */
const password = process.env.REAL_API_PASSWORD ?? ''
const apiUrl = process.env.REAL_API_URL ?? 'http://localhost:5090'
const part = process.env.REAL_VENUE_PART ?? 'main'
const shots = '../docs/screenshots/phase-15'

test.skip(!password, 'Set REAL_API_PASSWORD.')

async function signIn(page: Page, user: string, landing: RegExp) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(landing)
}

async function token(request: APIRequestContext, user: string): Promise<string> {
  const login = await request.post(`${apiUrl}/api/v1/auth/login`, {
    data: { email: `${user}@eventflow.test`, password },
  })
  return ((await login.json()) as { accessToken: string }).accessToken
}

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

const dayFromNow = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10)

test.describe('venue shortlist', () => {
  test.use({ viewport: { width: 1280, height: 900 } })

  test('rule-based, then AI-assisted, then a hold the venue manager confirms in the UI', async ({ page, request }) => {
    test.skip(part !== 'main')
    test.setTimeout(180_000)
    const date = dayFromNow(150 + Math.floor(Math.random() * 150))
    await signIn(page, 'organizer', /\/organizer/)
    const eventId = await createEvent(page, `Venue hunt ${date}`, date)

    await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'Find venue' }).click()
    await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Venue shortlist' }).getByRole('listitem').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/find-venue-rule-based.png`, fullPage: true })

    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText('AI-assisted — review before acting')).toBeVisible({ timeout: 90_000 })
    await expect(page.getByText(/Demo score from the Fake model/).first()).toBeVisible()
    await page.screenshot({ path: `${shots}/find-venue-ai-assisted.png`, fullPage: true })

    const first = page.getByRole('list', { name: 'Venue shortlist' }).getByRole('listitem').first()
    const venueName = (await first.locator('span.font-medium').first().innerText()).replace(/^\d+\.\s*/, '')
    await first.getByRole('button', { name: 'Place hold' }).click()
    const dialog = page.getByRole('alertdialog')
    await expect(dialog.getByText(/72 hours/)).toBeVisible()
    await page.screenshot({ path: `${shots}/find-venue-confirm-hold.png` })
    await dialog.getByRole('button', { name: 'Place hold' }).click()
    await expect(page.getByText(`${venueName} is held for this event.`)).toBeVisible()
    await page.screenshot({ path: `${shots}/find-venue-held.png`, fullPage: true })

    // The venue manager signs in and confirms the hold in the reservation calendar (the UI, not the API).
    const managerPage = await page.context().browser()!.newPage({ viewport: { width: 1280, height: 900 } })
    await signIn(managerPage, 'venues', /\/admin\/venues$/)
    await managerPage.goto('/admin/venues/reservations')
    const eventTitle = `Venue hunt ${date}`
    const holdRow = managerPage.getByRole('listitem').filter({ hasText: eventTitle }).first()
    await expect(holdRow).toBeVisible({ timeout: 30_000 })
    await expect(holdRow.getByText('Held', { exact: true })).toBeVisible()
    await holdRow.getByRole('button', { name: `Confirm ${eventTitle}` }).click()
    await expect(managerPage.getByText('Reservation confirmed')).toBeVisible()
    await expect(
      managerPage.getByRole('listitem').filter({ hasText: eventTitle }).first().getByText('Confirmed', { exact: true }),
    ).toBeVisible()
    await managerPage.screenshot({ path: `../docs/screenshots/phase-16/venue-manager-confirmed.png`, fullPage: true })
    await managerPage.close()
    const manager = await token(request, 'venues')

    // The race: a second event for the same time asks for the same venue at once.
    const organizer = await token(request, 'organizer')
    const ev = (await (
      await request.get(`${apiUrl}/api/v1/events/${eventId}`, { headers: { Authorization: `Bearer ${organizer}` } })
    ).json()) as {
      startsAt: string
      endsAt: string
      category: { id: string }
    }
    const reservation = (await (
      await request.get(`${apiUrl}/api/v1/events/${eventId}/reservations`, {
        headers: { Authorization: `Bearer ${organizer}` },
      })
    ).json()) as { venueId: string; from: string; to: string }[]
    const heldVenue = reservation[0]?.venueId ?? ''
    const shortlist = (await (
      await request.get(`${apiUrl}/api/v1/events/${eventId}/venue-shortlist/?source=rules`, {
        headers: { Authorization: `Bearer ${organizer}` },
      })
    ).json()) as { entries: { venueId: string }[] }
    const venueId = shortlist.entries.find((e) => e.venueId !== heldVenue)?.venueId ?? ''
    expect(venueId).not.toBe('')
    const make = async (title: string) => {
      const created = await request.post(`${apiUrl}/api/v1/events`, {
        headers: { Authorization: `Bearer ${organizer}` },
        data: {
          title,
          description: 'Race',
          categoryId: ev.category.id,
          timeZone: 'Asia/Colombo',
          expectedAttendance: 100,
          visibility: 'Public',
          startsAt: ev.startsAt,
          endsAt: ev.endsAt,
        },
      })
      expect(created.status()).toBe(201)
      return ((await created.json()) as { id: string }).id
    }
    const [a, b] = [await make(`Race A ${date}`), await make(`Race B ${date}`)]
    const hold = (id: string) =>
      request.post(`${apiUrl}/api/v1/events/${id}/reservations`, {
        headers: { Authorization: `Bearer ${organizer}`, 'Idempotency-Key': crypto.randomUUID() },
        data: { venueId, from: ev.startsAt, to: ev.endsAt },
      })
    const results = await Promise.all([hold(a), hold(b)])
    // Exactly one of the two holds wins; the other gets a clean conflict (no partial state, no 500).
    expect(results.map((r) => r.status()).sort()).toEqual([201, 409])
    const loser = results.find((r) => r.status() === 409)
    expect(((await loser?.json()) as { type: string }).type).toContain('urn:eventflow:problems:')
    const bookedFor = await request.get(
      `${apiUrl}/api/v1/venues/${venueId}/availability?from=${ev.startsAt}&to=${ev.endsAt}`,
      { headers: { Authorization: `Bearer ${manager}` } },
    )
    expect(bookedFor.status()).toBe(200)

    // The shortlist of the race event no longer offers the venue (it is booked).
    await page.goto(`/organizer/events/${a}/find-venue`)
    await expect(page.getByRole('list', { name: 'Venue shortlist' })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Venue shortlist' }).getByText(venueName)).toHaveCount(0)
    await expect(page.getByText(/Rule-based/).first()).toBeVisible()
  })

  test('with the AI service down the run fails and the rule-based list stays', async ({ page }) => {
    test.skip(part !== 'fallback')
    test.setTimeout(240_000)
    const date = dayFromNow(320 + Math.floor(Math.random() * 30))
    await signIn(page, 'organizer', /\/organizer/)
    await createEvent(page, `Venue fallback ${date}`, date)
    await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'Find venue' }).click()
    await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Improve with AI' }).click()
    await expect(page.getByText(/The AI run did not finish/)).toBeVisible({ timeout: 200_000 })
    await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Venue shortlist' }).getByRole('listitem').first()).toBeVisible()
    await page.screenshot({ path: `${shots}/find-venue-ai-failed.png`, fullPage: true })
  })
})
