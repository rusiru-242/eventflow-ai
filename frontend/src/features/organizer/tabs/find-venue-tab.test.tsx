import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { useAuthStore } from '@/stores/auth-store'
import { venueShortlistFixture } from '@/test/ai-fixtures'
import { eventFixture, pageOf, reservationFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function open(shortlist = venueShortlistFixture(), reservations: unknown[] = []) {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('EventOrganizer'),
    http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 0 })),
    http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([]))),
    http.get(`${API}/api/v1/events/e1`, () => HttpResponse.json(eventFixture())),
    http.get(`${API}/api/v1/events/e1/readiness`, () =>
      HttpResponse.json({
        eventId: 'e1',
        status: 'Draft',
        actions: [],
        items: [],
        warnings: [],
        evaluatedAt: '',
        timeZone: 'Asia/Colombo',
        version: '1',
      }),
    ),
    http.get(`${API}/api/v1/events/e1/reservations`, () => HttpResponse.json(reservations)),
    http.get(`${API}/api/v1/events/e1/venue-shortlist/`, () => HttpResponse.json(shortlist)),
  )
  renderApp('/organizer/events/e1/find-venue')
}

async function cardOf(title: string): Promise<HTMLElement> {
  const card = (await screen.findByText(title)).closest('li')
  if (!card) throw new Error('No card')
  return card
}

describe('Find venue', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('shows rule-based cards with their fit and a provenance badge, and reserves nothing by itself', async () => {
    let posted = 0
    server.use(http.post(`${API}/api/v1/events/e1/reservations`, () => (posted++, HttpResponse.json({}))))
    open()

    expect(await screen.findByText('1. Lotus Hall')).toBeInTheDocument()
    expect(screen.getByText('Rule-based')).toBeInTheDocument()
    expect(screen.getAllByText('Available').length).toBeGreaterThan(0)
    expect(screen.getByText(/Missing: wifi/)).toBeInTheDocument()
    expect(screen.queryByText(/AI-assisted/)).not.toBeInTheDocument()
    expect(posted).toBe(0)
  })

  it('labels an AI shortlist, shows reasons and caveats, and says who stays in charge', async () => {
    const base = venueShortlistFixture()
    open(
      venueShortlistFixture({
        provenance: 'ai_assisted',
        ai: { state: 'ready' },
        note: 'Both fit.',
        entries: [
          {
            ...(base.entries[0] as (typeof base.entries)[number]),
            reason: 'Great for a dinner.',
            caveats: ['Check the stage size.'],
            modelSoftFit: 4.5,
          },
        ],
      }),
    )
    expect(await screen.findByText('AI-assisted — review before acting')).toBeInTheDocument()
    expect(screen.getByText('Great for a dinner.')).toBeInTheDocument()
    expect(screen.getByText('Check the stage size.')).toBeInTheDocument()
    expect(screen.getByText('Both fit.')).toBeInTheDocument()
  })

  it('places a hold only after the confirmation, through the reservation endpoint, with the shortlist window', async () => {
    let body: unknown
    let key: string | null = null
    server.use(
      http.post(`${API}/api/v1/events/e1/reservations`, async ({ request }) => {
        body = await request.json()
        key = request.headers.get('Idempotency-Key')
        return HttpResponse.json(reservationFixture({ venueName: 'Lotus Hall' }), { status: 201 })
      }),
    )
    open()
    const card = await cardOf('1. Lotus Hall')
    await userEvent.click(within(card).getByRole('button', { name: 'Place hold' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).getByText(/72 hours/)).toBeInTheDocument()
    expect(body).toBeUndefined()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Place hold' }))

    await waitFor(() => {
      expect(body).toBeDefined()
    })
    expect(body).toEqual({ venueId: 'v1', from: '2027-03-01T13:30:00Z', to: '2027-03-01T17:30:00Z' })
    expect(key).toBeTruthy()
  })

  it('dismisses a venue in this browser and can show it again', async () => {
    open()
    const card = await cardOf('1. Lotus Hall')
    await userEvent.click(within(card).getByRole('button', { name: 'Dismiss' }))
    expect(screen.queryByText('1. Lotus Hall')).not.toBeInTheDocument()
    expect(JSON.parse(localStorage.getItem('eventflow.dismissed-venues.e1') ?? '[]')).toEqual(['v1'])
    await userEvent.click(screen.getByRole('button', { name: 'Show 1 dismissed' }))
    expect(await screen.findByText('1. Lotus Hall')).toBeInTheDocument()
  })

  it('says why nothing matched', async () => {
    open(venueShortlistFixture({ entries: [] }))
    expect(await screen.findByText('No venue matches')).toBeInTheDocument()
    expect(screen.getByText(/3 are booked or blocked/)).toBeInTheDocument()
    expect(screen.getByText(/2 cost more than the budget share/)).toBeInTheDocument()
  })

  it.each([
    ['failed', 'AI quota reached, try later', /AI quota reached, try later/],
    ['rejected', 'The venue is not in the list.', /rejected by validation/],
    ['not_enabled', null, /AI service is not connected/],
  ])('keeps the rule-based list and explains an AI run that is %s', async (state, message, text) => {
    open(venueShortlistFixture({ ai: { state, message } }))
    expect(await screen.findByText('1. Lotus Hall')).toBeInTheDocument()
    expect(screen.getByText(text)).toBeInTheDocument()
    expect(screen.getByText('Rule-based')).toBeInTheDocument()
  })

  it('warns that a stale shortlist is out of date and offers no hold', async () => {
    open(venueShortlistFixture({ stale: true }))
    expect(await screen.findByText(/out of date/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Place hold' })).not.toBeInTheDocument()
  })

  it('starts an AI run with the filters and explains a refusal', async () => {
    let sent: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/venue-shortlist/runs`, async ({ request }) => {
        sent = await request.json()
        return HttpResponse.json(
          { type: 'urn:eventflow:problems:ai-not-enabled', title: 'AI is not enabled', status: 501 },
          { status: 501, headers: { 'Content-Type': 'application/problem+json' } },
        )
      }),
    )
    open()
    await screen.findByText('1. Lotus Hall')
    await userEvent.type(screen.getByLabelText('Required features'), 'stage, wifi')
    await userEvent.click(screen.getByRole('button', { name: 'Improve with AI' }))
    expect(await screen.findByText(/AI service is not connected/)).toBeInTheDocument()
    expect(sent).toMatchObject({ requiredFeatures: ['stage', 'wifi'] })
  })

  it('offers no hold while the event already has one', async () => {
    open(venueShortlistFixture(), [reservationFixture({ status: 'Held', venueName: 'Lotus Hall' })])
    expect(await screen.findByText('1. Lotus Hall')).toBeInTheDocument()
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Place hold' })).not.toBeInTheDocument()
    })
  })
})
